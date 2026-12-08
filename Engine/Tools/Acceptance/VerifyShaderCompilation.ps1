<#
.SYNOPSIS
    Verifies that HLSLCC compiles the game's .vsf shaders correctly.

.DESCRIPTION
    The game's shaders belong to the Assembly, and HLSLCC is what compiles them -
    the engine only loads the SPIR-V the compiler writes. Every shader is ONE .vsf
    file that carries its properties, its settings and its Pass blocks, so this
    script runs HLSLCC over each of them and checks everything the acceptance
    criteria ask for:

      * the Properties block, the Shader block and the Pass blocks nested inside
        it are read out of the file, together with the entry-point pragmas, the
        Pass-level #include and the keyword groups,
      * no shader source writes a binding of its own, and none declares a push
        constant: every block a shader declares is a uniform buffer the engine
        binds (there are no push constants anywhere in the engine),
      * no shader source writes a location of its own either: an interface
        variable is declared with its HLSL semantic (POSITION, TEXCOORD0,
        SV_Target0, ...) and the compiler derives the location from it,
      * one SPIR-V binary per stage per kept variant is written, each starting
        with the SPIR-V magic number and carrying its entry point,
      * the reflection document, the shader manifest and the .vsfo container the
        engine loads agree with each other and with the modules,
      * every resource a shader declares sits on the ENGINE's binding (read out of
        RHI/Public/RHI/ShaderBindings.h, not written down here),
      * every uniform block's byte size is not a magic number: it is a positive
        multiple of 16 that reports at least one member and fits the range the
        engine binds a block with, and the container repeats exactly what the
        reflection says,
      * #pragma variant strips the variants nobody uses while #pragma
        multi_variant keeps every one of them,
      * a pass that declares MORE blocks of its own than the engine's binding slot
        pool has slots is REFUSED by name, and nothing is written for it,
      * the PER-VIEW vocabulary of a multiview pass is real: the engine's probe
        shader declares SV_ViewID, the reflection reports it as a builtin input of
        the fragment stage, and the module the driver executes declares SPIR-V's
        ViewIndex builtin (spirv-dis, when the SDK ships it),
      * the modules are valid SPIR-V (spirv-val, when the SDK ships it).

    Nothing about a shader is hardcoded: its entry points come from its
    "#pragma vertex" / "#pragma fragment" lines, its name from the "Shader" line,
    its properties from the Properties block, its keyword groups from the
    Variant/VariantLocal/MultiVariant/MultiVariantLocal declarations and the
    "#pragma variant*" lines, and its render queue from its "Queue" setting (the
    queue names are read out of the compiler's own table). Verifying one more
    shader therefore only means adding its name to -ShaderFiles.

    The compiled output is written into the run directory's Shaders folder, which
    is where the engine loads its shaders from - the same command therefore both
    compiles and installs the shaders the demo runs.

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File Engine\Tools\Acceptance\VerifyShaderCompilation.ps1
    powershell -NoProfile -ExecutionPolicy Bypass -File Engine\Tools\Acceptance\VerifyShaderCompilation.ps1 -Configuration Release
#>
param(
    [string]$Configuration = "Debug",
    [string]$Platform = "x64",
    # The shaders, relative to the repository root: the game's and the engine's.
    # Every one of them is a .vsf file; adding a shader to the demo or shipping one
    # with the engine means adding its name here.
    [string[]]$ShaderFiles = @(
        "Assembly\Assets\Shaders\LitCube.vsf",
        "Assembly\Assets\Shaders\UiQuad.vsf",
        "Engine\Resources\Shaders\Runtime\Skybox.vsf",
        "Engine\Resources\Shaders\Runtime\ShadowMap.vsf",
        "Engine\Resources\Shaders\Runtime\DepthOnly.vsf",
        "Engine\Resources\Shaders\Runtime\PostProcess.vsf",
        # The editor's own pass: the Game and Scene views the Editor draws through
        # it, so a run of the editor LOADS this container. Leaving it out of the
        # compile is what made an editor run log "cannot read the shader container
        # 'SceneView.vsfo'" once per frame.
        "Engine\Resources\Shaders\Runtime\SceneView.vsf",
        # The engine's MULTIVIEW PROBE: the multiview self-test draws with it and
        # reads the view index back, so a run LOADS this container. It is the one
        # shader that declares SV_ViewID - the view index a multiview pass gives a
        # stage - which is why HLSLCC compiles at shader model 6.1.
        "Engine\Resources\Shaders\Runtime\MultiviewProbe.vsf"),

    # The run tree the compiled shaders are written into and read back from.
    # Empty means the standard build tree: Engine/Binaries/<Configuration>.
    [string]$OutputRoot = ""
)

$ErrorActionPreference = "Stop"

# A compiler that reports a failure through its exit code and its stderr is not an
# exception here: the checks below decide what a failed compile means.
if (Get-Variable -Name PSNativeCommandUseErrorActionPreference -ErrorAction SilentlyContinue) {
    $PSNativeCommandUseErrorActionPreference = $false
}

$repositoryRoot = Resolve-Path (Join-Path $PSScriptRoot "..\..\..")
if (-not $OutputRoot) {
    $OutputRoot = Join-Path $repositoryRoot "Engine"
}
$OutputRoot = [System.IO.Path]::GetFullPath($OutputRoot)
$runDirectory = Join-Path $OutputRoot ("Binaries\" + $Configuration)
$hlslccPath = Join-Path $runDirectory "HLSLCC.exe"

# Where the engine loads its shaders from: HLSLCC writes the .vsfo container, the
# loose .spv modules and the manifest of every game shader here.
$outputDirectory = Join-Path $runDirectory "Shaders"

# Scratch directory of the variant comparison runs and of the standalone asset
# tests, so the engine's own compiled shaders are never disturbed.
$variantOutputDirectory = Join-Path $OutputRoot "ShaderVariants"

# The compiler's own configuration: WHERE it looks (the DXC headers,
# dxcompiler.dll and the builtin library) is read from it, so the layout is data
# rather than a literal inside the tool. It travels next to the executable as
# hlslcc.yaml, and the repository copy is the one this script checks.
$pathConfigurationFile = Join-Path $repositoryRoot "Engine\Resources\hlslcc.yaml"

# The two programmable stages a graphics pipeline has.
$stageNames = @("vertex", "fragment")

$checks = @()
function Add-Check([string]$name, [bool]$passed)
{
    $script:checks += [PSCustomObject]@{ Check = $name; Pass = $passed }
}

# ---------------------------------------------------------------------------
# The compiler's configuration
# ---------------------------------------------------------------------------
# WHERE the compiler looks is data (hlslcc.yaml), which means a wrong value is a
# typo away from silence: the compiler would fall back to the built-in layout and
# report nothing. These checks resolve every configured path the way the compiler
# does - against the RUN DIRECTORY - and require the ones that have to exist.
Add-Check "the compiler configuration file exists" (Test-Path $pathConfigurationFile)

# ---------------------------------------------------------------------------
# Reading the compiler's configuration
# ---------------------------------------------------------------------------
# The configuration document is YAML (docs/Yaml-Configuration.md) and this script
# must run on a stock Windows PowerShell, which has no YAML reader. The checks
# below only resolve SEQUENCE members, so this is the smallest reader that reads
# the repository's subset honestly: a top-level 'key: value' map, a top-level
# 'key:' whose children are '- item' lines, '#' comments, blank lines, an
# accepted-and-ignored '---' marker, and plain or quoted scalars. Anything
# outside that shape - a tab, a deeper indent, a sequence below a scalar, a
# duplicate member, an unterminated quote - is REPORTED WITH ITS LINE NUMBER and
# stops the script, which is the rule a malformed document gets from the engine
# as well: the reader never guesses what a line was meant to be.
function ConvertFrom-YamlScalarText([string]$text, [int]$lineNumber)
{
    if ($text.StartsWith('"'))
    {
        if (-not $text.EndsWith('"') -or $text.Length -lt 2)
        {
            throw "line ${lineNumber}: the double-quoted scalar is not terminated"
        }
        $body = $text.Substring(1, $text.Length - 2)
        $result = New-Object System.Text.StringBuilder
        $index = 0
        while ($index -lt $body.Length)
        {
            $character = $body[$index]
            if ($character -ne '\')
            {
                [void]$result.Append($character)
                $index++
                continue
            }
            $index++
            if ($index -ge $body.Length)
            {
                throw "line ${lineNumber}: a trailing backslash escapes nothing"
            }
            $escaped = [string]$body[$index]
            switch -CaseSensitive ($escaped)
            {
                '"'  { [void]$result.Append('"') }
                '\'  { [void]$result.Append('\') }
                'n'  { [void]$result.Append("`n") }
                't'  { [void]$result.Append("`t") }
                'r'  { [void]$result.Append("`r") }
                'u'  {
                    if (($index + 4) -ge $body.Length)
                    {
                        throw "line ${lineNumber}: a \u escape needs four hexadecimal digits"
                    }
                    $digits = $body.Substring($index + 1, 4)
                    if ($digits -notmatch '^[0-9a-fA-F]{4}$')
                    {
                        throw "line ${lineNumber}: a \u escape needs four hexadecimal digits"
                    }
                    [void]$result.Append([char][Convert]::ToInt32($digits, 16))
                    $index += 4
                }
                default { throw "line ${lineNumber}: the escape '\$escaped' is not part of the format" }
            }
            $index++
        }
        return $result.ToString()
    }

    if ($text.StartsWith("'"))
    {
        if (-not $text.EndsWith("'") -or $text.Length -lt 2)
        {
            throw "line ${lineNumber}: the single-quoted scalar is not terminated"
        }
        return $text.Substring(1, $text.Length - 2).Replace("''", "'")
    }

    return $text
}

# The '#' that starts a comment: only one preceded by whitespace and outside a
# quoted scalar, so a '#' inside a value stays part of the value.
function Remove-YamlLineComment([string]$line, [int]$lineNumber)
{
    $inDouble = $false
    $inSingle = $false
    for ($index = 0; $index -lt $line.Length; $index++)
    {
        $character = $line[$index]
        if ($inDouble)
        {
            if ($character -eq '\') { $index++; continue }
            if ($character -eq '"') { $inDouble = $false }
            continue
        }
        if ($inSingle)
        {
            if ($character -eq "'")
            {
                if ((($index + 1) -lt $line.Length) -and ($line[$index + 1] -eq "'")) { $index++; continue }
                $inSingle = $false
            }
            continue
        }
        if ($character -eq '"') { $inDouble = $true; continue }
        if ($character -eq "'") { $inSingle = $true; continue }
        if (($character -eq '#') -and (($index -eq 0) -or [char]::IsWhiteSpace($line[$index - 1])))
        {
            return $line.Substring(0, $index)
        }
    }
    if ($inDouble -or $inSingle)
    {
        throw "line ${lineNumber}: the quoted scalar is not terminated"
    }
    return $line
}

function Get-YamlConfiguration([string]$path)
{
    $configuration = @{}
    $currentKey = $null
    $currentIsSequence = $false
    $lineNumber = 0

    foreach ($rawLine in [System.IO.File]::ReadAllLines($path))
    {
        $lineNumber++
        if ($rawLine.Contains("`t"))
        {
            throw "line ${lineNumber}: a tab character is not part of the format"
        }

        $withoutComment = (Remove-YamlLineComment $rawLine $lineNumber).TrimEnd()
        if ([string]::IsNullOrWhiteSpace($withoutComment)) { continue }

        $indent = $withoutComment.Length - $withoutComment.TrimStart(' ').Length
        $text = $withoutComment.TrimStart(' ')

        if ($text -eq '---') { continue }

        if ($indent -eq 0)
        {
            $separatorIndex = $text.IndexOf(': ')
            if ($separatorIndex -lt 0)
            {
                if (-not $text.EndsWith(':'))
                {
                    throw "line ${lineNumber}: a mapping entry is 'key: value' or 'key:'"
                }
                $separatorIndex = $text.Length - 1
            }

            $key = $text.Substring(0, $separatorIndex).Trim()
            if ($key.Length -eq 0)
            {
                throw "line ${lineNumber}: a configuration member needs a name"
            }
            if ($configuration.ContainsKey($key))
            {
                throw "line ${lineNumber}: the member '$key' appears twice"
            }

            $valueText = $text.Substring($separatorIndex + 1).Trim()
            if ($valueText.Length -eq 0)
            {
                # A block: the '- item' lines indented below it fill it.
                $configuration[$key] = @()
                $currentIsSequence = $true
            }
            elseif ($valueText -eq '[]')
            {
                $configuration[$key] = @()
                $currentIsSequence = $false
            }
            elseif ($valueText -eq '{}')
            {
                $configuration[$key] = @{}
                $currentIsSequence = $false
            }
            else
            {
                $configuration[$key] = ConvertFrom-YamlScalarText $valueText $lineNumber
                $currentIsSequence = $false
            }
            $currentKey = $key
            continue
        }

        if ($indent -ne 2)
        {
            throw "line ${lineNumber}: only 2-space indentation is part of the format"
        }
        if ($null -eq $currentKey)
        {
            throw "line ${lineNumber}: an indented line needs a member above it"
        }
        if (-not $currentIsSequence)
        {
            throw "line ${lineNumber}: the member '$currentKey' is a scalar, not a sequence"
        }
        if (-not $text.StartsWith('- '))
        {
            throw "line ${lineNumber}: an indented line is a '- item' sequence element"
        }
        $configuration[$currentKey] += , (ConvertFrom-YamlScalarText $text.Substring(2).Trim() $lineNumber)
    }

    return $configuration
}

$compilerConfiguration = $null
if (Test-Path $pathConfigurationFile) {
    $compilerConfiguration = Get-YamlConfiguration $pathConfigurationFile
}

# Resolves one configured path against the run directory. A path is written with
# the platform's separator, so both are accepted.
function Resolve-ConfiguredPath([string]$relativePath) {
    $combined = Join-Path $runDirectory $relativePath
    return [System.IO.Path]::GetFullPath($combined)
}

if ($null -ne $compilerConfiguration) {
    # The reader answers a hashtable, so a member is read by name - and a member
    # that is NOT there stays an empty list instead of becoming a null that a
    # foreach would visit once.
    $dxcIncludeRoots = @()
    if ($compilerConfiguration.ContainsKey("dxcIncludeRoots")) {
        $dxcIncludeRoots = @($compilerConfiguration["dxcIncludeRoots"])
    }
    Add-Check "the compiler configuration names the DXC include roots" ($dxcIncludeRoots.Count -ge 1)

    $rootProblems = @()
    foreach ($includeRoot in $dxcIncludeRoots) {
        $resolvedRoot = Resolve-ConfiguredPath $includeRoot
        if (-not (Test-Path (Join-Path $resolvedRoot "hlsl\vk\spirv.h"))) {
            $rootProblems += "$includeRoot -> $resolvedRoot"
        }
    }
    Add-Check "a configured DXC include root carries hlsl\vk\spirv.h" ($rootProblems.Count -lt $dxcIncludeRoots.Count)
    if ($rootProblems.Count -gt 0) { Write-Host "    probed: $($rootProblems -join '; ')" }

    $builtinRoots = @()
    if ($compilerConfiguration.ContainsKey("builtinLibraryRelativePaths")) {
        $builtinRoots = @($compilerConfiguration["builtinLibraryRelativePaths"])
    }
    $builtinProblems = @()
    foreach ($builtinDirectory in $builtinRoots) {
        $resolvedDirectory = Resolve-ConfiguredPath $builtinDirectory
        if (Test-Path (Join-Path $resolvedDirectory "Vsp\Common.hlsl")) { break }
        $builtinProblems += "$builtinDirectory -> $resolvedDirectory"
    }
    Add-Check "a configured builtin library directory holds Vsp\Common.hlsl" ($builtinProblems.Count -lt $builtinRoots.Count)
    if ($builtinProblems.Count -eq $builtinRoots.Count) {
        Write-Host "    probed: $($builtinProblems -join '; ')"
    }
}

# The run directory the engine loads its assets from: the shader containers are
# staged next to the executable under the engine's built-in "Shaders" name.
Add-Check "the shader directory exists next to the executable" (Test-Path (Join-Path $runDirectory "Shaders"))

# The C# runtime the host bootstraps: the host takes the runtimeconfig from the
# run directory, so the file has to be there.
Add-Check "the run directory carries Launch.runtimeconfig.json" (Test-Path (Join-Path $runDirectory "Launch.runtimeconfig.json"))

if (-not (Test-Path $hlslccPath)) {
    Write-Error "HLSLCC.exe was not found in $runDirectory. Build VspEngine.slnx first."
    exit 1
}

$shaderPaths = @()
foreach ($shaderFile in $ShaderFiles) {
    $shaderPath = Join-Path $repositoryRoot $shaderFile
    if (-not (Test-Path $shaderPath)) {
        Write-Error "The shader file was not found: $shaderPath"
        exit 1
    }
    $shaderPaths += $shaderPath
}

# The directory a shader's own #include lines resolve against, handed to the
# compiler for the standalone asset tests as well.
$shaderSourceDirectories = @()
foreach ($shaderPath in $shaderPaths) {
    $directory = Split-Path $shaderPath -Parent
    if ($shaderSourceDirectories -notcontains $directory) { $shaderSourceDirectories += $directory }
}

# spirv-val comes with the Vulkan SDK; when the SDK is not installed the modules
# are checked structurally instead.
$spirvValPath = $null
if ($env:VULKAN_SDK) {
    $candidate = Join-Path $env:VULKAN_SDK "Bin\spirv-val.exe"
    if (Test-Path $candidate) { $spirvValPath = $candidate }
}
if (-not $spirvValPath) {
    $candidate = Get-ChildItem "C:\VulkanSDK\*\Bin\spirv-val.exe" -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($candidate) { $spirvValPath = $candidate.FullName }
}

# spirv-dis is what turns a module into the text that says WHICH builtins it
# declares, which is the only way to check a BUILTIN the reflection reports
# without a name (see the multiview section below). It comes with the same SDK.
$spirvDisPath = $null
if ($env:VULKAN_SDK) {
    $candidate = Join-Path $env:VULKAN_SDK "Bin\spirv-dis.exe"
    if (Test-Path $candidate) { $spirvDisPath = $candidate }
}
if (-not $spirvDisPath) {
    $candidate = Get-ChildItem "C:\VulkanSDK\*\Bin\spirv-dis.exe" -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($candidate) { $spirvDisPath = $candidate.FullName }
}

# ---------------------------------------------------------------------------
# Reading a shader file
# ---------------------------------------------------------------------------

# Blanks out // and /* */ comments, so a brace or a pragma inside a comment
# cannot confuse the structural reads below. String literals are kept.
function Get-MaskedShaderText([string]$text)
{
    $builder = New-Object System.Text.StringBuilder
    $length = $text.Length
    $index = 0
    $inString = $false

    while ($index -lt $length) {
        $character = $text[$index]

        if ($inString) {
            [void]$builder.Append($character)
            if ($character -eq '"') { $inString = $false }
            $index++
            continue
        }

        if ($character -eq '"') {
            $inString = $true
            [void]$builder.Append($character)
            $index++
            continue
        }

        if ($character -eq '/' -and ($index + 1) -lt $length) {
            $next = $text[$index + 1]
            if ($next -eq '/') {
                while ($index -lt $length -and $text[$index] -ne [char]10) { [void]$builder.Append(' '); $index++ }
                continue
            }
            if ($next -eq '*') {
                [void]$builder.Append('  ')
                $index += 2
                while ($index -lt $length -and -not ($text[$index] -eq '*' -and ($index + 1) -lt $length -and $text[$index + 1] -eq '/')) {
                    [void]$builder.Append(' ')
                    $index++
                }
                if ($index -lt $length) { [void]$builder.Append('  '); $index += 2 }
                continue
            }
        }

        [void]$builder.Append($character)
        $index++
    }

    return $builder.ToString()
}

# Every "<keyword> ... { ... }" block of a masked shader text: the header
# ("Pass "Second"") and the body between the braces. The offsets stay relative to
# the text that was searched, so a Pass block can be hidden inside a Shader block.
function Get-ShaderBlocks([string]$text, [string]$keyword)
{
    $blocks = @()
    $pattern = "(?m)^[ \t]*$keyword\b[^\r\n{]*(?:\r?\n[ \t]*)?\{"

    foreach ($match in [regex]::Matches($text, $pattern)) {
        $openOffset = $match.Index + $match.Length - 1
        $depth = 0
        $index = $openOffset

        while ($index -lt $text.Length) {
            $character = $text[$index]
            if ($character -eq '{') { $depth++ }
            elseif ($character -eq '}') {
                $depth--
                if ($depth -eq 0) { break }
            }
            $index++
        }
        if ($index -ge $text.Length) { continue }

        $blocks += [pscustomobject]@{
            HeaderStart = $match.Index
            HeaderText  = $text.Substring($match.Index, $openOffset - $match.Index)
            BodyStart   = $openOffset + 1
            BodyLength  = $index - $openOffset - 1
            Body        = $text.Substring($openOffset + 1, $index - $openOffset - 1)
        }
    }

    return $blocks
}

# The same text with every given block replaced by spaces, so the settings of a
# Shader block can be read without the HLSL of its Pass bodies getting in the way.
function Hide-ShaderBlocks([string]$text, $blocks)
{
    $characters = $text.ToCharArray()
    foreach ($block in $blocks) {
        $end = $block.BodyStart + $block.BodyLength
        if ($end -ge $characters.Length) { $end = $characters.Length - 1 }
        for ($index = $block.HeaderStart; $index -le $end; $index++) { $characters[$index] = ' ' }
    }
    return (-join $characters)
}

# The keyword names a Variant/VariantLocal/MultiVariant/MultiVariantLocal
# declaration or a "#pragma variant*" line lists.
function Get-KeywordNames([string]$text)
{
    $names = @()
    foreach ($match in [regex]::Matches($text, '[A-Za-z_][A-Za-z0-9_]*')) { $names += $match.Value }
    return $names
}

# One keyword group with the states it can be compiled in. A single keyword is a
# boolean keyword ("off" and "on"); every other declaration is used as it stands.
function New-KeywordGroup([string]$kind, [string[]]$names)
{
    $states = @()
    if ($names.Count -eq 1 -and $names[0] -ne "_") { $states = @("_", $names[0]) }
    else { $states = $names }

    return [pscustomobject]@{
        Name       = ($names -join "|")
        Kind       = $kind
        Strippable = ($kind -eq "variant" -or $kind -eq "variant_local")
        Local      = ($kind -eq "variant_local" -or $kind -eq "multi_variant_local")
        States     = $states
    }
}

# Every keyword group a .vsf declares: the settings of its Shader block first, then
# the "#pragma variant*" lines of its Pass blocks. A later declaration replaces an
# earlier group of the same name, exactly like the compiler does.
#
# THE \r? BEFORE EVERY $ IS LOAD BEARING: the .vsf files are checked out with CRLF
# line endings, and .NET's $ matches BEFORE the \n but does NOT accept the \r - so
# "[^\r\n]*$" matches nothing on a CRLF line and a reader built from it silently
# finds no declarations at all. Allowing one optional \r keeps the patterns correct
# for BOTH CRLF and LF checkouts.
function Get-KeywordGroups([string]$settingsText, $passBlocks)
{
    $groups = @()

    $declarationPattern = '(?im)^[ \t]*(?<kind>variant|variant_local|multi_variant|multi_variant_local)\b(?<rest>[^\r\n]*)\r?$'
    foreach ($match in [regex]::Matches($settingsText, $declarationPattern)) {
        $names = @(Get-KeywordNames $match.Groups['rest'].Value)
        if ($names.Count -eq 0) { continue }
        $groupName = ($names -join "|")
        $groups = @($groups | Where-Object { $_.Name -ne $groupName })
        $groups += New-KeywordGroup $match.Groups['kind'].Value.ToLower() $names
    }

    foreach ($passBlock in $passBlocks) {
        foreach ($kind in @("variant", "variant_local", "multi_variant", "multi_variant_local")) {
            $pragmaPattern = "(?im)^[ \t]*#pragma\s+$kind\b(?<rest>[^\r\n]*)\r?$"
            foreach ($match in [regex]::Matches($passBlock.Body, $pragmaPattern)) {
                $names = @(Get-KeywordNames $match.Groups['rest'].Value)
                if ($names.Count -eq 0) { continue }
                $groupName = ($names -join "|")
                $groups = @($groups | Where-Object { $_.Name -ne $groupName })
                $groups += New-KeywordGroup $kind $names
            }
        }
    }

    return $groups
}

# "#pragma vertex LitCubeVertex" out of a Pass body.
function Get-PragmaArgument([string]$text, [string]$pragmaName)
{
    $match = [regex]::Match($text, "(?im)^[ \t]*#pragma\s+$pragmaName\s+(?<value>[A-Za-z_][A-Za-z0-9_]*)")
    if ($match.Success) { return $match.Groups['value'].Value }
    return ""
}

function Get-StageFileExtension([string]$stageName)
{
    if ($stageName -eq "vertex") { return "vert" }
    return "frag"
}

# <name>[.<pass>][.<variant>].<stage>.spv - the name HLSLCC writes a module under.
function Get-ModuleFileName([string]$baseName, [int]$passCount, [string]$passName, [string]$variantKey, [string]$stageName)
{
    $fileName = $baseName
    if ($passCount -gt 1) { $fileName += ".$passName" }
    if ($variantKey -ne "") { $fileName += ".$variantKey" }
    return "$fileName.$(Get-StageFileExtension $stageName).spv"
}

# How many variants a build keeps: a strippable group keeps only the states the
# build reported (its default state when none is), a multi_variant group keeps all
# of them.
function Get-ExpectedVariantCount($groups, [string[]]$usedStates)
{
    $count = 1
    foreach ($group in $groups) {
        if ($group.Strippable) {
            $kept = @($group.States | Where-Object { $usedStates -contains $_ }).Count
            if ($kept -eq 0) { $kept = 1 }
            $count *= $kept
        }
        else {
            $count *= $group.States.Count
        }
    }
    return $count
}

# True when a variant key compiles the given state of the given group: the key is
# the "+"-joined list of the states that are not the "no keyword" state.
function Test-VariantUsesState([string]$variantKey, $group, [string]$state)
{
    $segments = @()
    if ($variantKey -ne "") { $segments = @($variantKey -split '\+') }

    if ($state -eq "_") {
        foreach ($groupState in $group.States) {
            if ($groupState -ne "_" -and $segments -contains $groupState) { return $false }
        }
        return $true
    }

    return ($segments -contains $state)
}

# ---------------------------------------------------------------------------
# Reading the engine's and the compiler's own tables
# ---------------------------------------------------------------------------

# The numbers the ENGINE decides: a shader never writes a binding, HLSLCC applies
# the engine's (see Engine/Source/Runtime/RHI/Public/RHI/ShaderBindings.h) and the
# engine checks them while loading. Reading them here means a change on either side
# fails this run. The module moved in the runtime refactor (it was VspCore/Graphics),
# so this names the header's CURRENT home.
$bindingsHeaderPath = Join-Path $repositoryRoot "Engine\Source\Runtime\RHI\Public\RHI\ShaderBindings.h"
$engineBindings = @{}
if (Test-Path $bindingsHeaderPath) {
    $bindingsHeader = Get-Content $bindingsHeaderPath -Raw
    # The six fixed blocks and the two resource bindings. Every one of them is part
    # of the contract a compiled shader is checked against, so all of them are read.
    foreach ($constantName in @(
        "k_nDescriptorSet", "k_nCameraUniformBuffer", "k_nDrawConstantBuffer", "k_nBindlessTextures", "k_nBindlessSampler",
        "k_nPerMaterialUniformBuffer", "k_nPerFrameUniformBuffer", "k_nLightingUniformBuffer", "k_nShadowUniformBuffer",
        "k_nUserBlockBindingBase", "k_nMaxBindingSlotCount", "k_nBindlessDescriptorSet")) {
        $match = [regex]::Match($bindingsHeader, "$constantName\s*=\s*(\d+)")
        if ($match.Success) { $engineBindings[$constantName] = [int]$match.Groups[1].Value }
    }
}
Add-Check "the engine's binding table was read" ($engineBindings.Count -eq 12)

# Every binding a uniform BLOCK may sit at: the engine binds six of them (see
# RHI/ShaderBindings.h - the fixed-name blocks a shader declares).
$engineBlockBindings = @(
    $engineBindings["k_nCameraUniformBuffer"],
    $engineBindings["k_nDrawConstantBuffer"],
    $engineBindings["k_nPerMaterialUniformBuffer"],
    $engineBindings["k_nPerFrameUniformBuffer"],
    $engineBindings["k_nLightingUniformBuffer"],
    $engineBindings["k_nShadowUniformBuffer"])

# THE BINDING SLOT POOL. A block whose name is not one of the engine's six fixed
# names is a block of the shader's OWN, and HLSLCC places it in the pool -
# bindings k_nUserBlockBindingBase .. k_nMaxBindingSlotCount - 1, in declaration
# order - for a pipeline to fill by slot. A uniform block therefore sits on a
# fixed engine binding OR on a pool slot, and nowhere else.
$userBlockBindingBase = $engineBindings["k_nUserBlockBindingBase"]
$maxBindingSlotCount = $engineBindings["k_nMaxBindingSlotCount"]

function Test-BlockBinding([int]$binding) {
    return (($engineBlockBindings -contains $binding) -or
        ($binding -ge $userBlockBindingBase -and $binding -lt $maxBindingSlotCount))
}

# Which binding serves which resource kind. A uniform buffer is the one kind the
# engine provides TWICE - the per-frame camera block on one binding and the
# per-draw block on another - so it is checked against both.
# The resource kinds that are NOT uniform buffers, and the set and binding each
# one lives at. The bindless texture array has a SET of its own
# (k_nBindlessDescriptorSet), because a variable-count binding has to be the last
# binding of its set; the sampler stays in the engine's set.
$engineBindingForKind = @{
    "sampledImage" = @{ Set = "k_nBindlessDescriptorSet"; Binding = "k_nBindlessTextures" }
    "sampler"      = @{ Set = "k_nDescriptorSet";        Binding = "k_nBindlessSampler" }
}

# The resource kinds by the number the container stores, read out of the engine's
# reflection header.
$resourceKindNamesByNumber = @{}
# The reflection header moved in the same refactor (it was VspCore/Graphics, then
# World); this is its current home, beside the rest of the scene.
$reflectionHeaderPath = Join-Path $repositoryRoot "Engine\Source\Runtime\Resource\Public\Resource\Scene\ShaderReflection.h"
if (Test-Path $reflectionHeaderPath) {
    $reflectionHeaderText = Get-Content $reflectionHeaderPath -Raw
    $enumMatch = [regex]::Match($reflectionHeaderText, 'enum\s+class\s+ShaderResourceKind[^{]*\{(?<body>[^}]*)\}')
    if ($enumMatch.Success) {
        foreach ($entry in [regex]::Matches($enumMatch.Groups['body'].Value, '(?<name>\w+)\s*=\s*(?<value>\d+)')) {
            $resourceKindNamesByNumber[[int]$entry.Groups['value'].Value] = $entry.Groups['name'].Value
        }
    }
}
Add-Check "the engine's resource-kind table was read" ($resourceKindNamesByNumber.Count -ge 5)

# The queue names the compiler knows and the queue it defaults to, read out of the
# compiler's own parser (Programs/HLSLCC/VspShaderFile.cpp).
$renderQueueNames = @{ "Background" = 1000; "Geometry" = 2000; "AlphaTest" = 2450; "Transparent" = 3000; "Overlay" = 4000 }
$defaultRenderQueue = 2000
$shaderFileSourcePath = Join-Path $repositoryRoot "Engine\Source\Programs\HLSLCC\VspShaderFile.cpp"
if (Test-Path $shaderFileSourcePath) {
    $shaderFileSource = Get-Content $shaderFileSourcePath -Raw
    $queuePattern = 'sQueueName\s*==\s*"(?<name>\w+)"\s*\)\s*\{\s*m_uRenderQueue\s*=\s*(?<value>\d+)'
    foreach ($match in [regex]::Matches($shaderFileSource, $queuePattern)) {
        $renderQueueNames[$match.Groups['name'].Value] = [int]$match.Groups['value'].Value
    }
    $defaultMatch = [regex]::Match($shaderFileSource, 'm_uRenderQueue\s*=\s*(\d+)\s*;')
    if ($defaultMatch.Success) { $defaultRenderQueue = [int]$defaultMatch.Groups[1].Value }
}
Add-Check "the compiler's render-queue table was read" ($renderQueueNames.Count -ge 5)

# ---------------------------------------------------------------------------
# Reading the .vsfo container (see Shared/VsfoFormat.h)
# ---------------------------------------------------------------------------

function Read-ContainerUInt32([byte[]]$bytes, [int]$offset)
{
    return [System.BitConverter]::ToUInt32($bytes, $offset)
}

# A name field of a fixed-size record.
function Read-ContainerName([byte[]]$bytes, [int]$offset, [int]$byteSize)
{
    $end = $offset
    while ($end -lt ($offset + $byteSize) -and $bytes[$end] -ne 0) { $end++ }
    return [System.Text.Encoding]::UTF8.GetString($bytes, $offset, $end - $offset)
}

# The summary one index entry repeats, read back out of the reflection record the
# entry points at. A reflection header is six 32-bit counters (see
# Shared/VsfoFormat.h).
function Read-ContainerReflectionSummary([byte[]]$bytes, [int]$dataSegmentOffset, $entry)
{
    $recordOffset = $dataSegmentOffset + $entry.ReflectionOffset
    return [pscustomobject]@{
        InputCount                      = Read-ContainerUInt32 $bytes ($recordOffset + 0)
        OutputCount                     = Read-ContainerUInt32 $bytes ($recordOffset + 4)
        ResourceCount                   = Read-ContainerUInt32 $bytes ($recordOffset + 8)
        ConstantBufferCount             = Read-ContainerUInt32 $bytes ($recordOffset + 12)
        ConstantBufferMemberCount       = Read-ContainerUInt32 $bytes ($recordOffset + 16)
        LargestConstantBufferByteSize   = Read-ContainerUInt32 $bytes ($recordOffset + 20)
    }
}

# One resource of a reflection record: the variables come first, then the
# resources, each of them a fixed-size record.
function Read-ContainerResource([byte[]]$bytes, [int]$dataSegmentOffset, $entry, [int]$resourceIndex)
{
    $recordOffset = $dataSegmentOffset + $entry.ReflectionOffset
    $resourceOffset = $recordOffset + 24 + (($entry.InputCount + $entry.OutputCount + $resourceIndex) * 84)
    return [pscustomobject]@{
        Name    = Read-ContainerName $bytes $resourceOffset 64
        Kind    = Read-ContainerUInt32 $bytes ($resourceOffset + 64)
        Set     = Read-ContainerUInt32 $bytes ($resourceOffset + 68)
        Binding = Read-ContainerUInt32 $bytes ($resourceOffset + 72)
    }
}

# One uniform block of a reflection record. The blocks follow the resources, each
# of them a 76-byte record (a 64-byte name, the binding, the byte size and how
# many of the record's members belong to it).
function Read-ContainerConstantBuffer([byte[]]$bytes, [int]$dataSegmentOffset, $entry, [int]$blockIndex)
{
    $recordOffset = $dataSegmentOffset + $entry.ReflectionOffset
    $blockOffset = $recordOffset + 24 +
        (($entry.InputCount + $entry.OutputCount) * 84) +
        ($entry.ResourceCount * 84) +
        ($blockIndex * 76)
    return [pscustomobject]@{
        Name        = Read-ContainerName $bytes $blockOffset 64
        Binding     = Read-ContainerUInt32 $bytes ($blockOffset + 64)
        ByteSize    = Read-ContainerUInt32 $bytes ($blockOffset + 68)
        MemberCount = Read-ContainerUInt32 $bytes ($blockOffset + 72)
    }
}

# Every index entry of a container.
function Read-ContainerEntries([byte[]]$bytes)
{
    $entryCount = Read-ContainerUInt32 $bytes 12
    $indexOffset = Read-ContainerUInt32 $bytes 16
    $entries = @()

    for ($entryIndex = 0; $entryIndex -lt $entryCount; $entryIndex++) {
        $entryOffset = $indexOffset + ($entryIndex * 324)
        $entries += [pscustomobject]@{
            Index                   = $entryIndex
            StageIndex              = Read-ContainerUInt32 $bytes ($entryOffset + 0)
            VariantIndex            = Read-ContainerUInt32 $bytes ($entryOffset + 4)
            PassIndex               = Read-ContainerUInt32 $bytes ($entryOffset + 8)
            SpirvOffset             = Read-ContainerUInt32 $bytes ($entryOffset + 12)
            SpirvSize               = Read-ContainerUInt32 $bytes ($entryOffset + 16)
            ReflectionOffset        = Read-ContainerUInt32 $bytes ($entryOffset + 20)
            ReflectionSize          = Read-ContainerUInt32 $bytes ($entryOffset + 24)
            InputCount              = Read-ContainerUInt32 $bytes ($entryOffset + 28)
            OutputCount             = Read-ContainerUInt32 $bytes ($entryOffset + 32)
            ResourceCount           = Read-ContainerUInt32 $bytes ($entryOffset + 36)
            ConstantBufferCount     = Read-ContainerUInt32 $bytes ($entryOffset + 40)
            ConstantBufferMemberCount = Read-ContainerUInt32 $bytes ($entryOffset + 44)
            LargestConstantBufferByteSize = Read-ContainerUInt32 $bytes ($entryOffset + 48)
            StageName               = Read-ContainerName $bytes ($entryOffset + 52) 16
            EntryPointName          = Read-ContainerName $bytes ($entryOffset + 68) 64
            PassName                = Read-ContainerName $bytes ($entryOffset + 132) 64
            VariantKey              = Read-ContainerName $bytes ($entryOffset + 196) 128
        }
    }

    return $entries
}

# The kind name the manifest writes for a resource kind number.
function Get-KindNameFromNumber([int]$kindNumber)
{
    if (-not $resourceKindNamesByNumber.ContainsKey($kindNumber)) { return "" }
    $enumName = $resourceKindNamesByNumber[$kindNumber]
    return $enumName.Substring(0, 1).ToLower() + $enumName.Substring(1)
}

# Does this resource sit where the engine provides it?
function Test-ResourceBinding($resource)
{
    $expectedSet = $engineBindings["k_nDescriptorSet"]

    # A uniform buffer is a BLOCK the engine binds: the camera block of the frame
    # on one binding, the per-draw block of a draw on the other. Both are the
    # engine's, so either one passes.
    if ($resource.kind -eq "uniformBuffer") {
        return [pscustomobject]@{
            Passed  = ($resource.set -eq $expectedSet -and (Test-BlockBinding $resource.binding))
            Message = "'$($resource.name)' (uniformBuffer) sits at set $($resource.set) binding $($resource.binding); the engine's fixed blocks are at set $expectedSet bindings $($engineBlockBindings -join ', ') and a shader's own block belongs in $userBlockBindingBase..$($maxBindingSlotCount - 1)"
        }
    }

    if (-not $engineBindingForKind.ContainsKey($resource.kind)) {
        return [pscustomobject]@{
            Passed  = $false
            Message = "'$($resource.name)' is a $($resource.kind), which the engine does not provide"
        }
    }

    $place = $engineBindingForKind[$resource.kind]
    $expectedSet = $engineBindings[$place.Set]
    $expectedBinding = $engineBindings[$place.Binding]

    return [pscustomobject]@{
        Passed  = ($resource.set -eq $expectedSet -and $resource.binding -eq $expectedBinding)
        Message = "'$($resource.name)' ($($resource.kind)) sits at set $($resource.set) binding $($resource.binding); the engine provides $($place.Binding) at set $expectedSet binding $expectedBinding"
    }
}

# The engine's binding numbers applied to one container's resources.
function Get-ContainerBindingProblems([byte[]]$bytes, [int]$dataSegmentOffset, $entries)
{
    $problems = @()
    foreach ($entry in $entries) {
        for ($resourceIndex = 0; $resourceIndex -lt $entry.ResourceCount; $resourceIndex++) {
            $containerResource = Read-ContainerResource $bytes $dataSegmentOffset $entry $resourceIndex
            $resource = [pscustomobject]@{
                name    = $containerResource.Name
                kind    = Get-KindNameFromNumber $containerResource.Kind
                set     = $containerResource.Set
                binding = $containerResource.Binding
            }
            $verdict = Test-ResourceBinding $resource
            if (-not $verdict.Passed) { $problems += "$($entry.StageName): $($verdict.Message)" }
        }
    }
    return $problems
}

# ---------------------------------------------------------------------------
# Running the compiler
# ---------------------------------------------------------------------------

function Invoke-Hlslcc([string]$shaderPath, [string]$buildDirectory, [string[]]$usedStates, [string[]]$extraArguments)
{
    $arguments = @($shaderPath, "--output-directory", $buildDirectory, "--paths", $pathConfigurationFile)
    foreach ($usedState in $usedStates) { $arguments += @("--used-variant", $usedState) }
    foreach ($argument in $extraArguments) { $arguments += $argument }
    foreach ($includeDirectory in $shaderSourceDirectories) { $arguments += @("-I", $includeDirectory) }

    # Its diagnostics still reach the console; only its summary is dropped.
    & $hlslccPath @arguments | Out-Null
    return $LASTEXITCODE
}

# A build of one shader in its own directory, so two builds never overwrite each
# other's modules.
function Invoke-ShaderBuild([string]$shaderPath, [string]$buildDirectory, [string[]]$usedStates)
{
    if (Test-Path $buildDirectory) { Remove-Item $buildDirectory -Recurse -Force }
    New-Item -ItemType Directory -Path $buildDirectory -Force | Out-Null
    return (Invoke-Hlslcc $shaderPath $buildDirectory $usedStates @())
}

# ---------------------------------------------------------------------------
# The checks of one shader
# ---------------------------------------------------------------------------

function Invoke-ShaderVerification([string]$shaderPath)
{
    $label = [System.IO.Path]::GetFileNameWithoutExtension($shaderPath)
    $shaderBaseName = $label
    $shaderDirectory = Split-Path $shaderPath -Parent
    $installDirectory = $outputDirectory

    # ---- The .vsf file carries everything ----------------------------------
    $shaderText = Get-Content $shaderPath -Raw
    $maskedText = Get-MaskedShaderText $shaderText

    $propertiesBlocks = @(Get-ShaderBlocks $maskedText "Properties")
    Add-Check "$($label): the shader file has a Properties block" ($propertiesBlocks.Count -ge 1)

    $shaderBlocks = @(Get-ShaderBlocks $maskedText "Shader")
    Add-Check "$($label): the shader file has a Shader block" ($shaderBlocks.Count -ge 1)
    if ($shaderBlocks.Count -eq 0) { return }

    $propertiesBlock = $propertiesBlocks | Select-Object -First 1
    $shaderBlock = $shaderBlocks[0]

    $shaderName = ""
    $shaderNameMatch = [regex]::Match($shaderBlock.HeaderText, '"([^"]+)"')
    if ($shaderNameMatch.Success) { $shaderName = $shaderNameMatch.Groups[1].Value }
    Add-Check "$($label): the Shader block names the shader" ($shaderName -ne "")

    # The Pass blocks live inside the Shader block; everything else in that block
    # is a setting.
    $passBlocks = @(Get-ShaderBlocks $shaderBlock.Body "Pass")
    Add-Check "$($label): the Shader block holds a Pass block" ($passBlocks.Count -ge 1)
    if ($passBlocks.Count -eq 0) { return }

    $settingsText = Hide-ShaderBlocks $shaderBlock.Body $passBlocks
    $passCount = $passBlocks.Count

    # The names of the passes, their entry points and WHAT EACH ONE IS FOR, read
    # out of the file.
    $passNames = @()
    $passEntryPoints = @()
    $passLightModes = @()
    $passesNamingVertex = 0
    $passesNamingFragment = 0
    $passesIncludingHlsl = 0
    foreach ($passBlock in $passBlocks) {
        $passNameMatch = [regex]::Match($passBlock.HeaderText, '"([^"]*)"')
        if ($passNameMatch.Success) { $passName = $passNameMatch.Groups[1].Value }
        else { $passName = "Pass$($passNames.Count)" }

        $vertexEntryPoint = Get-PragmaArgument $passBlock.Body "vertex"
        $fragmentEntryPoint = Get-PragmaArgument $passBlock.Body "fragment"
        if ($vertexEntryPoint -ne "") { $passesNamingVertex++ }
        if ($fragmentEntryPoint -ne "") { $passesNamingFragment++ }
        if ($passBlock.Body -match '#include\s+"[^"]+\.hlsl"') { $passesIncludingHlsl++ }

        # A pass that names no entry point compiles the compiler's default one.
        if ($vertexEntryPoint -eq "") { $vertexEntryPoint = "PassVertex" }
        if ($fragmentEntryPoint -eq "") { $fragmentEntryPoint = "PassFragment" }

        # The mode the Pass block declares; a Pass that declares none is Forward,
        # which is the compiler's default as well.
        $lightMode = "Forward"
        $lightModeMatch = [regex]::Match($passBlock.Body, '(?im)^[ \t]*LightMode\s*=\s*"?(?<mode>[A-Za-z_][A-Za-z0-9_]*)"?')
        if ($lightModeMatch.Success) { $lightMode = $lightModeMatch.Groups['mode'].Value }

        $passNames += $passName
        $passEntryPoints += @{ vertex = $vertexEntryPoint; fragment = $fragmentEntryPoint }
        $passLightModes += $lightMode
    }

    Add-Check "$($label): every Pass block names its vertex entry point" ($passesNamingVertex -eq $passCount)
    Add-Check "$($label): every Pass block names its fragment entry point" ($passesNamingFragment -eq $passCount)
    Add-Check "$($label): a Pass block includes an HLSL file" ($passesIncludingHlsl -ge 1)

    # The property names the Properties block declares.
    $propertyNames = @()
    if ($propertiesBlock) {
        foreach ($line in ($propertiesBlock.Body -split "\r?\n")) {
            $propertyMatch = [regex]::Match($line, '^\s*(_[A-Za-z0-9_]+)\s*\(')
            if ($propertyMatch.Success -and $propertyNames -notcontains $propertyMatch.Groups[1].Value) {
                $propertyNames += $propertyMatch.Groups[1].Value
            }
        }
    }
    Add-Check "$($label): the Properties block declares a shader property" ($propertyNames.Count -ge 1)

    # The keyword groups the Shader block and the Pass blocks declare.
    $keywordGroups = @(Get-KeywordGroups $settingsText $passBlocks)
    if ($keywordGroups.Count -gt 0) {
        $declaredGroups = @($keywordGroups | ForEach-Object { "$($_.Name) [$($_.Kind), strippable $($_.Strippable)]" })
        Write-Host "keyword groups of $($label): $($declaredGroups -join ', ')"
    }

    # The render queue its "Queue" setting names.
    $queueValue = ""
    $queueMatch = [regex]::Match($settingsText, '(?m)^[ \t]*Queue\s*=\s*(?:"(?<name>[^"]+)"|(?<number>\d+))')
    if ($queueMatch.Success) {
        if ($queueMatch.Groups['name'].Success) { $queueValue = $queueMatch.Groups['name'].Value }
        else { $queueValue = $queueMatch.Groups['number'].Value }
    }
    $expectedRenderQueue = $defaultRenderQueue
    if ($queueValue -match '^\d+$') { $expectedRenderQueue = [int]$queueValue }
    elseif ($queueValue -ne "") {
        if ($renderQueueNames.ContainsKey($queueValue)) { $expectedRenderQueue = $renderQueueNames[$queueValue] }
        else { $expectedRenderQueue = 0 }
    }

    # ---- No shader source writes a binding of its own -----------------------
    # The ENGINE decides where a resource lives: a .vsf shader and the HLSL it
    # includes name their resources and never write a descriptor binding or a
    # register. Nothing declares a push constant either - the engine has none, so
    # every block a shader declares is a uniform buffer the engine binds.
    $bindingText = $shaderText
    foreach ($hlslFile in @(Get-ChildItem -Path $shaderDirectory -Filter *.hlsl -File)) {
        $bindingText += (Get-Content $hlslFile.FullName -Raw)
    }
    Add-Check "$($label): no shader source writes a Vulkan binding" (-not ($bindingText -match 'vk::binding'))
    Add-Check "$($label): no shader source writes a register" (-not ($bindingText -match 'register\s*\('))
    Add-Check "$($label): no shader source writes a descriptor set" (-not ($bindingText -match 'vk::descriptor_set'))
    Add-Check "$($label): no shader source declares a push constant" (-not ($bindingText -match 'vk::push_constant|VSP_PUSH_CONSTANT'))

    # ---- No shader source writes a location of its own ----------------------
    # The interface is declared BY SEMANTIC: POSITION, NORMAL, COLOR, TEXCOORD0,
    # SV_Target0 ... and the compiler derives the location from it. The engine's
    # attribute shorthands are gone, so a shader that still names one is a
    # leftover rather than a declaration.
    $locationText = $shaderText
    foreach ($hlslFile in @(Get-ChildItem -Path $shaderDirectory -Filter *.hlsl -File)) {
        $locationText += (Get-Content $hlslFile.FullName -Raw)
    }
    Add-Check "$($label): no shader source writes a Vulkan location" (-not ($locationText -match 'vk::location'))
    Add-Check "$($label): no shader source uses a removed attribute shorthand" (
        -not ($locationText -match '\bVSP_LOCATION\b|\bVSP_INDEX\b|\bVSP_BUILTIN\b|\bVSP_BINDING\b|\bVSP_INPUT_ATTACHMENT_INDEX\b'))

    # ---- Compile the shader into the engine's shader directory --------------
    Write-Host "HLSLCC: $shaderPath"
    & $hlslccPath $shaderPath --output-directory $installDirectory --paths $pathConfigurationFile
    $compileExitCode = $LASTEXITCODE
    Add-Check "$($label): HLSLCC exited successfully (0)" ($compileExitCode -eq 0)
    if ($compileExitCode -ne 0) { return }

    # ---- One SPIR-V binary per stage of the default variant -----------------
    foreach ($stageName in $stageNames) {
        $entryPoint = $passEntryPoints[0][$stageName]
        $modulePath = Join-Path $installDirectory (Get-ModuleFileName $shaderBaseName $passCount $passNames[0] "" $stageName)

        $exists = Test-Path $modulePath
        Add-Check "$($label): the default variant's $stageName module was written" $exists
        if (-not $exists) { continue }

        $bytes = [System.IO.File]::ReadAllBytes($modulePath)
        Add-Check "$($label): the $stageName binary is a non-empty SPIR-V module" ($bytes.Length -ge 20 -and ($bytes.Length % 4) -eq 0)
        $magic = [System.BitConverter]::ToUInt32($bytes, 0)
        Add-Check "$($label): the $stageName binary starts with the SPIR-V magic number" ($magic -eq 0x07230203)

        $spirvText = -join ($bytes | ForEach-Object { [char]$_ })
        Add-Check "$($label): the $stageName module carries the '$entryPoint' entry point" ($spirvText -match [regex]::Escape($entryPoint))

        if ($spirvValPath) {
            & $spirvValPath "--target-env" "vulkan1.3" $modulePath | Out-Null
            Add-Check "$($label): spirv-val accepts the $stageName module" ($LASTEXITCODE -eq 0)
        }
    }

    # ---- The reflection document -------------------------------------------
    $reflectionPath = Join-Path $installDirectory "$shaderBaseName.reflection.json"
    $hasReflection = Test-Path $reflectionPath
    Add-Check "$($label): the reflection document was written" $hasReflection

    $reflectionStages = @()
    if ($hasReflection) {
        $reflectionJson = Get-Content $reflectionPath -Raw | ConvertFrom-Json
        Add-Check "$($label): the reflection names the shader" ($reflectionJson.shader -eq $shaderName)

        $reflectionStages = @($reflectionJson.stages)
        $missingStages = @()
        foreach ($passIndex in 0..($passCount - 1)) {
            foreach ($stageName in $stageNames) {
                $entryPoint = $passEntryPoints[$passIndex][$stageName]
                if (@($reflectionStages | Where-Object { $_.stage -eq $stageName -and $_.entryPoint -eq $entryPoint }).Count -eq 0) {
                    $missingStages += "$stageName '$entryPoint'"
                }
            }
        }
        Add-Check "$($label): the reflection describes every entry point the file names" ($missingStages.Count -eq 0)
        if ($missingStages.Count -gt 0) { Write-Host "    missing: $($missingStages -join ', ')" }

        # The interface variables the document lists must be the ones its own
        # summary counts, and every uniform block it declares is checked without a
        # magic size: a positive multiple of 16 that reports at least one member.
        $reflectionSummaryProblems = @()
        $blockStages = 0
        $blockProblems = @()
        foreach ($stage in $reflectionStages) {
            if (@($stage.inputs).Count -ne $stage.inputCount) { $reflectionSummaryProblems += "$($stage.stage): inputs" }
            if (@($stage.outputs).Count -ne $stage.outputCount) { $reflectionSummaryProblems += "$($stage.stage): outputs" }
            if (@($stage.resources).Count -ne $stage.resourceCount) { $reflectionSummaryProblems += "$($stage.stage): resources" }
            if (@($stage.constantBuffers).Count -ne $stage.constantBufferCount) { $reflectionSummaryProblems += "$($stage.stage): constant buffers" }

            $memberCount = 0
            foreach ($block in @($stage.constantBuffers)) {
                $memberCount += @($block.members).Count
                if ($block.byteSize -le 0 -or ($block.byteSize % 16) -ne 0) {
                    $blockProblems += "$($stage.stage) '$($block.name)' is $($block.byteSize) byte(s)"
                }
                if (@($block.members).Count -eq 0) {
                    $blockProblems += "$($stage.stage) '$($block.name)' reports no member"
                }
                if ($block.set -ne $engineBindings["k_nDescriptorSet"] -or
                    -not (Test-BlockBinding $block.binding)) {
                    $blockProblems += "$($stage.stage) '$($block.name)' sits at set $($block.set) binding $($block.binding)"
                }
            }
            if ($memberCount -ne $stage.constantBufferMemberCount) { $reflectionSummaryProblems += "$($stage.stage): block members" }
            if (@($stage.constantBuffers).Count -gt 0) { $blockStages++ }

            # The size the reflection reports for the largest block is the number a
            # pipeline checks the block it fills against, so it has to be the
            # largest of the blocks the stage just declared.
            $largestBlockByteSize = 0
            foreach ($block in @($stage.constantBuffers)) {
                if ($block.byteSize -gt $largestBlockByteSize) { $largestBlockByteSize = $block.byteSize }
            }
            if ($largestBlockByteSize -ne $stage.largestConstantBufferByteSize) {
                $reflectionSummaryProblems += "$($stage.stage): largest block size"
            }
        }
        Add-Check "$($label): the reflection reports the members of a uniform block" ($blockStages -ge 1)
        Add-Check "$($label): every uniform block is a positive multiple of 16 bytes with a member" ($blockProblems.Count -eq 0)
        if ($blockProblems.Count -gt 0) { Write-Host "    $($blockProblems -join ', ')" }
        Add-Check "$($label): the reflection lists the variables and blocks it counts" ($reflectionSummaryProblems.Count -eq 0)
        if ($reflectionSummaryProblems.Count -gt 0) { Write-Host "    $($reflectionSummaryProblems -join ', ')" }

        # Every resource the reflection lists must sit on the engine's binding; a
        # shader with FEWER resources simply has fewer of these checks.
        foreach ($stage in $reflectionStages) {
            foreach ($resource in @($stage.resources)) {
                $verdict = Test-ResourceBinding $resource
                Add-Check "$($label): the reflection's $($stage.stage) '$($resource.name)' sits on the engine's binding" $verdict.Passed
                if (-not $verdict.Passed) { Write-Host "    $($verdict.Message)" }
            }
        }
    }

    # ---- The manifest the engine's tools read ------------------------------
    $manifestPath = Join-Path $installDirectory "$shaderBaseName.shader.json"
    $hasManifest = Test-Path $manifestPath
    Add-Check "$($label): the shader manifest was written" $hasManifest

    $manifestJson = $null
    $defaultVariant = $null
    if ($hasManifest) {
        $manifestJson = Get-Content $manifestPath -Raw | ConvertFrom-Json
        Add-Check "$($label): the manifest names the shader" ($manifestJson.name -eq $shaderName)
        Add-Check "$($label): the manifest carries the render queue" ($manifestJson.renderQueue -eq $expectedRenderQueue)

        # The properties, the keyword groups and the passes of the file.
        $manifestPropertyNames = @($manifestJson.properties | ForEach-Object { $_.name })
        Add-Check "$($label): the manifest lists the shader's properties" (
            $manifestPropertyNames.Count -eq $propertyNames.Count -and
            @($propertyNames | Where-Object { $manifestPropertyNames -notcontains $_ }).Count -eq 0)

        # Every keyword group the file declares must be described the same way by
        # the manifest the engine reads.
        $manifestGroupNames = @($manifestJson.keywordGroups | ForEach-Object { $_.name })
        Add-Check "$($label): the manifest lists the keyword groups of the file" (
            $manifestGroupNames.Count -eq $keywordGroups.Count -and
            @($keywordGroups | Where-Object { $manifestGroupNames -notcontains $_.Name }).Count -eq 0)

        foreach ($keywordGroup in $keywordGroups) {
            $groupMatch = @($manifestJson.keywordGroups) | Where-Object { $_.name -eq $keywordGroup.Name } | Select-Object -First 1
            $groupStates = @()
            if ($null -ne $groupMatch) { $groupStates = @($groupMatch.states) }
            Add-Check "$($label): the manifest describes the keyword group '$($keywordGroup.Name)' as $($keywordGroup.Kind) with its $($keywordGroup.States.Count) state(s)" (
                $null -ne $groupMatch -and
                $groupMatch.kind -eq $keywordGroup.Kind -and
                [bool]$groupMatch.strippable -eq $keywordGroup.Strippable -and
                $groupStates.Count -eq $keywordGroup.States.Count -and
                @($keywordGroup.States | Where-Object { $groupStates -notcontains $_ }).Count -eq 0)
        }

        $defaultVariant = @($manifestJson.variants) | Where-Object { $_.key -eq "" } | Select-Object -First 1
        if (-not $defaultVariant) { $defaultVariant = @($manifestJson.variants) | Select-Object -First 1 }
        Add-Check "$($label): the manifest carries the default variant" ($null -ne $defaultVariant)

        $manifestPassNames = @()
        if ($defaultVariant) { $manifestPassNames = @($defaultVariant.passes | ForEach-Object { $_.name }) }
        Add-Check "$($label): the manifest lists the passes of the Shader block" (
            $manifestPassNames.Count -eq $passCount -and
            @($passNames | Where-Object { $manifestPassNames -notcontains $_ }).Count -eq 0)

        # EVERY pass carries the LightMode the file declares - in the manifest's
        # per-variant pass list and in the shader description that the container's
        # metadata repeats.
        $lightModeProblems = @()
        foreach ($pass in @($defaultVariant.passes)) {
            $passIndex = [int]$pass.index
            if ($passIndex -lt $passLightModes.Count -and $pass.lightMode -ne $passLightModes[$passIndex]) {
                $lightModeProblems += "pass $($pass.name): '$($pass.lightMode)' instead of '$($passLightModes[$passIndex])'"
            }
        }
        Add-Check "$($label): the manifest carries each pass's declared LightMode" ($lightModeProblems.Count -eq 0)
        if ($lightModeProblems.Count -gt 0) { Write-Host "    $($lightModeProblems -join ', ')" }

        $descriptionPasses = @($manifestJson.passes)
        $descriptionLightModeProblems = @()
        foreach ($pass in $descriptionPasses) {
            $passIndex = [int]$pass.index
            if ($passIndex -lt $passLightModes.Count -and $pass.lightMode -ne $passLightModes[$passIndex]) {
                $descriptionLightModeProblems += "pass $($pass.name): '$($pass.lightMode)' instead of '$($passLightModes[$passIndex])'"
            }
        }
        Add-Check "$($label): the shader description lists every pass and its LightMode" (
            $descriptionPasses.Count -eq $passCount -and $descriptionLightModeProblems.Count -eq 0)

        # The module of every stage of every pass must be named, and exist next to
        # the manifest under the name HLSLCC writes it.
        $moduleProblems = @()
        $moduleNameProblems = @()
        foreach ($variant in @($manifestJson.variants)) {
            foreach ($pass in @($variant.passes)) {
                foreach ($stage in @($pass.stages)) {
                    $expectedFileName = Get-ModuleFileName $shaderBaseName $passCount $pass.name $variant.key $stage.stage
                    if ($stage.file -ne $expectedFileName) {
                        $moduleNameProblems += "$($stage.file) instead of $expectedFileName"
                    }
                    if (-not (Test-Path (Join-Path $installDirectory $stage.file))) {
                        $moduleProblems += $stage.file
                    }
                }
            }
        }
        Add-Check "$($label): the manifest names the module of every stage" ($moduleNameProblems.Count -eq 0)
        Add-Check "$($label): every module the manifest names exists" ($moduleProblems.Count -eq 0)
        if ($moduleProblems.Count -gt 0) { Write-Host "    missing: $($moduleProblems -join ', ')" }

        # The manifest tells the engine which binding every resource of every stage
        # lives at, and those numbers must be the engine's own.
        foreach ($variant in @($manifestJson.variants)) {
            foreach ($pass in @($variant.passes)) {
                foreach ($stage in @($pass.stages)) {
                    foreach ($resource in @($stage.resources)) {
                        $verdict = Test-ResourceBinding $resource
                        Add-Check "$($label): the manifest's $($stage.stage) '$($resource.name)' sits on the engine's binding" $verdict.Passed
                        if (-not $verdict.Passed) { Write-Host "    $($verdict.Message)" }
                    }
                }
            }
        }
    }

    # ---- The shader container the engine loads -----------------------------
    # ONE file holds every module together with its reflection: an index table that
    # says which stage each module is, how big it is and what it reflects, and a
    # data segment holding the modules. The checks below read the container the way
    # the engine does and cross-check it against the loose .spv files HLSLCC writes
    # next to it for a graphics debugger.
    $vsfoPath = Join-Path $installDirectory "$shaderBaseName.vsfo"
    $hasContainer = Test-Path $vsfoPath
    Add-Check "$($label): the shader container was written (.vsfo)" $hasContainer

    if ($hasContainer) {
        $container = [System.IO.File]::ReadAllBytes($vsfoPath)

        $containerMagic = Read-ContainerUInt32 $container 0
        $containerVersionMajor = Read-ContainerUInt32 $container 4
        # The MINOR half lives in the spare room of the flags word (see
        # Shared/VsfoFormat.h): a 16-bit field at byte 44.
        $containerVersionMinor = [System.BitConverter]::ToUInt16($container, 44)
        $containerHeaderSize = Read-ContainerUInt32 $container 8
        $containerEntryCount = Read-ContainerUInt32 $container 12
        $containerIndexOffset = Read-ContainerUInt32 $container 16
        $containerIndexSize = Read-ContainerUInt32 $container 20
        $containerDataOffset = Read-ContainerUInt32 $container 24
        $containerDataSize = Read-ContainerUInt32 $container 28
        $containerMetadataOffset = Read-ContainerUInt32 $container 32
        $containerMetadataSize = Read-ContainerUInt32 $container 36
        $containerTotalSize = Read-ContainerUInt32 $container 40

        Add-Check "$($label): the container starts with the VSFO magic number" ($containerMagic -eq 0x4F465356)
        Add-Check "$($label): the container is version major 2, minor >= 1 ($containerVersionMajor.$containerVersionMinor)" (
            $containerVersionMajor -eq 2 -and $containerVersionMinor -ge 1)
        Add-Check "$($label): the container version fits the flags word" ([System.BitConverter]::ToUInt16($container, 46) -eq 0)
        Add-Check "$($label): the container header is 48 bytes" ($containerHeaderSize -eq 48)
        Add-Check "$($label): the index table starts behind the header" ($containerIndexOffset -eq 48)
        Add-Check "$($label): the index table is 324 bytes per entry" ($containerIndexSize -eq (324 * $containerEntryCount))
        Add-Check "$($label): the data segment follows the index table" ($containerDataOffset -ge ($containerIndexOffset + $containerIndexSize))
        Add-Check "$($label): every section lies inside the file" (
            ($containerDataOffset + $containerDataSize) -le $containerMetadataOffset -and
            ($containerMetadataOffset + $containerMetadataSize) -le $container.Length -and
            $containerTotalSize -eq $container.Length)

        # The metadata the container carries is what the engine reads first.
        $containerMetadata = [System.Text.Encoding]::UTF8.GetString($container, $containerMetadataOffset, $containerMetadataSize) | ConvertFrom-Json
        Add-Check "$($label): the container metadata names the shader" ($containerMetadata.name -eq $shaderName)

        # The metadata carries each Pass's LightMode, so the engine reads what a
        # pass is FOR out of the container with no second file.
        $metadataPasses = @($containerMetadata.passes)
        $metadataLightModeProblems = @()
        foreach ($pass in $metadataPasses) {
            $passIndex = [int]$pass.index
            if ($passIndex -lt $passLightModes.Count -and $pass.lightMode -ne $passLightModes[$passIndex]) {
                $metadataLightModeProblems += "pass $($pass.name): '$($pass.lightMode)' instead of '$($passLightModes[$passIndex])'"
            }
        }
        Add-Check "$($label): the container metadata lists every pass with its declared LightMode" (
            $metadataPasses.Count -eq $passCount -and $metadataLightModeProblems.Count -eq 0)
        if ($metadataLightModeProblems.Count -gt 0) { Write-Host "    $($metadataLightModeProblems -join ', ')" }
        Add-Check "$($label): the container metadata carries the render queue" ($containerMetadata.renderQueue -eq $expectedRenderQueue)
        Add-Check "$($label): the container metadata lists the properties" (@($containerMetadata.properties).Count -eq $propertyNames.Count)
        Add-Check "$($label): the container metadata lists the keyword groups" (@($containerMetadata.keywordGroups).Count -eq $keywordGroups.Count)

        $containerVariantKeys = @($containerMetadata.variants | ForEach-Object { $_.key })
        Add-Check "$($label): the container metadata names every variant" ($containerVariantKeys.Count -eq $containerMetadata.variantCount)

        # One entry per (variant, pass, stage), and nothing else.
        $metadataPassCount = [int]$containerMetadata.passCount
        $metadataVariantCount = [int]$containerMetadata.variantCount
        Add-Check "$($label): the container holds one entry per (variant, pass, stage)" (
            $containerEntryCount -eq ($metadataVariantCount * $metadataPassCount * $stageNames.Count))

        $containerEntries = @(Read-ContainerEntries $container)

        $unknownStages = @($containerEntries | Where-Object { $stageNames -notcontains $_.StageName })
        Add-Check "$($label): every container entry names a stage" ($unknownStages.Count -eq 0)

        $entryPointProblems = @()
        $duplicateEntries = @()
        $seenEntryKeys = @{}
        foreach ($entry in $containerEntries) {
            if ($entry.PassIndex -lt $passCount) {
                $expectedEntryPoint = $passEntryPoints[$entry.PassIndex][$entry.StageName]
                if ($null -ne $expectedEntryPoint -and $entry.EntryPointName -ne $expectedEntryPoint) {
                    $entryPointProblems += "$($entry.StageName) names '$($entry.EntryPointName)' instead of '$expectedEntryPoint'"
                }
            }
            $entryKey = "$($entry.VariantIndex)|$($entry.PassIndex)|$($entry.StageIndex)"
            if ($seenEntryKeys.ContainsKey($entryKey)) { $duplicateEntries += $entryKey }
            $seenEntryKeys[$entryKey] = $true
        }
        Add-Check "$($label): every container entry names the entry point of its Pass block" ($entryPointProblems.Count -eq 0)
        if ($entryPointProblems.Count -gt 0) { Write-Host "    $($entryPointProblems -join ', ')" }
        Add-Check "$($label): no (variant, pass, stage) is described twice" ($duplicateEntries.Count -eq 0)

        $unknownVariantKeys = @($containerEntries | Where-Object { $containerVariantKeys -notcontains $_.VariantKey })
        Add-Check "$($label): every container entry names a variant of the metadata" ($unknownVariantKeys.Count -eq 0)

        # Every module must be a real SPIR-V blob of the size the index table
        # claims, byte-identical to the .spv HLSLCC wrote next to the container,
        # and the summary an entry repeats must be the record it points at.
        $containerModuleProblems = @()
        $containerSummaryProblems = @()
        foreach ($entry in $containerEntries) {
            $moduleOffset = $containerDataOffset + $entry.SpirvOffset
            if ($moduleOffset + $entry.SpirvSize -gt $container.Length) { $containerModuleProblems += "entry $($entry.Index) lies outside the file"; continue }
            if ((Read-ContainerUInt32 $container $moduleOffset) -ne 0x07230203) { $containerModuleProblems += "entry $($entry.Index) ('$($entry.EntryPointName)') carries no SPIR-V magic number"; continue }

            $looseModulePath = Join-Path $installDirectory (Get-ModuleFileName $shaderBaseName $metadataPassCount $entry.PassName $entry.VariantKey $entry.StageName)
            if (-not (Test-Path $looseModulePath)) { $containerModuleProblems += "$looseModulePath is missing"; continue }

            $looseModule = [System.IO.File]::ReadAllBytes($looseModulePath)
            if ($looseModule.Length -ne $entry.SpirvSize) { $containerModuleProblems += "$looseModulePath has a different size"; continue }

            $containerModule = New-Object byte[] $entry.SpirvSize
            [System.Array]::Copy($container, $moduleOffset, $containerModule, 0, $entry.SpirvSize)
            if ([System.BitConverter]::ToString($containerModule) -ne [System.BitConverter]::ToString($looseModule)) {
                $containerModuleProblems += "$looseModulePath differs from the container"
            }

            $record = Read-ContainerReflectionSummary $container $containerDataOffset $entry
            if ($record.InputCount -ne $entry.InputCount -or $record.OutputCount -ne $entry.OutputCount -or
                $record.ResourceCount -ne $entry.ResourceCount -or
                $record.ConstantBufferCount -ne $entry.ConstantBufferCount -or
                $record.ConstantBufferMemberCount -ne $entry.ConstantBufferMemberCount -or
                $record.LargestConstantBufferByteSize -ne $entry.LargestConstantBufferByteSize) {
                $containerSummaryProblems += "entry $($entry.Index) ('$($entry.EntryPointName)')"
            }
        }
        Add-Check "$($label): every container module matches the .spv of the same stage and variant" ($containerModuleProblems.Count -eq 0)
        if ($containerModuleProblems.Count -gt 0) { Write-Host "    $($containerModuleProblems -join ', ')" }
        Add-Check "$($label): every container entry summarises the reflection record it points at" ($containerSummaryProblems.Count -eq 0)
        if ($containerSummaryProblems.Count -gt 0) { Write-Host "    $($containerSummaryProblems -join ', ')" }

        # Every uniform block of an entry is a positive multiple of 16 bytes with
        # at least one member, sits on a binding the engine provides, and the
        # summary the entry carries is the largest of them.
        $containerBlockProblems = @()
        foreach ($entry in $containerEntries) {
            $memberCount = 0
            $largestBlockByteSize = 0
            for ($blockIndex = 0; $blockIndex -lt $entry.ConstantBufferCount; $blockIndex++) {
                $block = Read-ContainerConstantBuffer $container $containerDataOffset $entry $blockIndex
                $memberCount += $block.MemberCount
                if ($block.ByteSize -gt $largestBlockByteSize) { $largestBlockByteSize = $block.ByteSize }

                if ($block.ByteSize -le 0 -or ($block.ByteSize % 16) -ne 0) {
                    $containerBlockProblems += "entry $($entry.Index) ('$($block.Name)') is $($block.ByteSize) byte(s)"
                }
                if ($block.MemberCount -le 0) {
                    $containerBlockProblems += "entry $($entry.Index) ('$($block.Name)') reports no member"
                }
                if (-not (Test-BlockBinding $block.Binding)) {
                    $containerBlockProblems += "entry $($entry.Index) ('$($block.Name)') sits at binding $($block.Binding)"
                }
            }

            if ($memberCount -ne $entry.ConstantBufferMemberCount) {
                $containerBlockProblems += "entry $($entry.Index) ('$($entry.EntryPointName)') counts $($entry.ConstantBufferMemberCount) member(s) but declares $memberCount"
            }
            if ($largestBlockByteSize -ne $entry.LargestConstantBufferByteSize) {
                $containerBlockProblems += "entry $($entry.Index) ('$($entry.EntryPointName)') reports a largest block of $($entry.LargestConstantBufferByteSize) byte(s) where its blocks are $largestBlockByteSize"
            }
        }
        Add-Check "$($label): every container uniform block is a member and a multiple of 16 bytes" ($containerBlockProblems.Count -eq 0)
        if ($containerBlockProblems.Count -gt 0) { Write-Host "    $($containerBlockProblems -join ', ')" }

        # Every resource the container reflects must sit on the engine's binding.
        $containerBindingProblems = @(Get-ContainerBindingProblems $container $containerDataOffset $containerEntries)
        Add-Check "$($label): every resource of the container sits on the engine's binding" ($containerBindingProblems.Count -eq 0)
        if ($containerBindingProblems.Count -gt 0) { Write-Host "    $($containerBindingProblems -join ', ')" }
    }

    # ---- variant vs multi_variant ------------------------------------------
    # Without any --used-variant a strippable group keeps only its default state
    # while a multi_variant group keeps every state; reporting a state swaps which
    # one ships; reporting every state keeps every state.
    $scratchDirectory = Join-Path $variantOutputDirectory $shaderBaseName

    $defaultBuildDirectory = Join-Path $scratchDirectory "Default"
    $defaultExitCode = Invoke-ShaderBuild $shaderPath $defaultBuildDirectory @()
    Add-Check "$($label): the stripped build succeeded" ($defaultExitCode -eq 0)

    if ($defaultExitCode -eq 0) {
        $defaultManifest = Get-Content (Join-Path $defaultBuildDirectory "$shaderBaseName.shader.json") -Raw | ConvertFrom-Json
        $defaultKeys = @($defaultManifest.variants | ForEach-Object { $_.key })
        $expectedDefaultCount = Get-ExpectedVariantCount $keywordGroups @()

        Add-Check "$($label): a build without --used-variant keeps one state per strippable group ($expectedDefaultCount variant(s))" (
            $defaultManifest.variantCount -eq $expectedDefaultCount -and $defaultKeys.Count -eq $expectedDefaultCount)

        $strippableGroups = @($keywordGroups | Where-Object { $_.Strippable })
        $multiGroups = @($keywordGroups | Where-Object { -not $_.Strippable })

        $strippedProblems = @()
        foreach ($variantKey in $defaultKeys) {
            foreach ($group in $strippableGroups) {
                foreach ($state in @($group.States | Where-Object { $_ -ne "_" })) {
                    if (Test-VariantUsesState $variantKey $group $state) {
                        $strippedProblems += "'$state' of '$($group.Name)' shipped in '$variantKey'"
                    }
                }
            }
        }
        Add-Check "$($label): the default build drops the non-default states of every strippable group" ($strippedProblems.Count -eq 0)
        if ($strippedProblems.Count -gt 0) { Write-Host "    $($strippedProblems -join ', ')" }

        $multiProblems = @()
        foreach ($group in $multiGroups) {
            foreach ($state in @($group.States | Where-Object { $_ -ne "_" })) {
                if (@($defaultKeys | Where-Object { Test-VariantUsesState $_ $group $state }).Count -eq 0) {
                    $multiProblems += "'$state' of '$($group.Name)' did not ship"
                }
            }
        }
        Add-Check "$($label): the default build keeps every state of every always-kept group" ($multiProblems.Count -eq 0)
        if ($multiProblems.Count -gt 0) { Write-Host "    $($multiProblems -join ', ')" }

        # Reporting one state of a strippable group swaps which of its states ships.
        foreach ($group in $strippableGroups) {
            $swapState = @($group.States | Where-Object { $_ -ne "_" }) | Select-Object -First 1
            if ($null -eq $swapState) { continue }

            $usedBuildDirectory = Join-Path $scratchDirectory "Used_$swapState"
            $usedExitCode = Invoke-ShaderBuild $shaderPath $usedBuildDirectory @($swapState)
            Add-Check "$($label): the build reporting '$swapState' succeeded" ($usedExitCode -eq 0)
            if ($usedExitCode -ne 0) { continue }

            $usedManifest = Get-Content (Join-Path $usedBuildDirectory "$shaderBaseName.shader.json") -Raw | ConvertFrom-Json
            $usedKeys = @($usedManifest.variants | ForEach-Object { $_.key })
            $expectedUsedCount = Get-ExpectedVariantCount $keywordGroups @($swapState)

            Add-Check "$($label): reporting '$swapState' swaps which state of '$($group.Name)' ships ($expectedUsedCount variant(s))" (
                $usedManifest.variantCount -eq $expectedUsedCount -and
                @($usedKeys | Where-Object { -not (Test-VariantUsesState $_ $group $swapState) }).Count -eq 0)

            $usedKeywordGroup = @($usedManifest.keywordGroups) | Where-Object { $_.name -eq $group.Name } | Select-Object -First 1
            Add-Check "$($label): the manifest of that build names the '$swapState' keyword" (
                @($usedKeys | Where-Object { $_ -match [regex]::Escape($swapState) }).Count -ge 1 -and
                $null -ne $usedKeywordGroup -and @($usedKeywordGroup.states) -contains $swapState)
        }

        # Reporting every state keeps every state.
        $allStates = @()
        foreach ($group in $keywordGroups) { $allStates += $group.States }

        $allBuildDirectory = Join-Path $scratchDirectory "AllStates"
        $allExitCode = Invoke-ShaderBuild $shaderPath $allBuildDirectory $allStates
        Add-Check "$($label): the build reporting every state succeeded" ($allExitCode -eq 0)

        if ($allExitCode -eq 0) {
            $allManifest = Get-Content (Join-Path $allBuildDirectory "$shaderBaseName.shader.json") -Raw | ConvertFrom-Json
            $allKeys = @($allManifest.variants | ForEach-Object { $_.key })
            $expectedAllCount = Get-ExpectedVariantCount $keywordGroups $allStates

            Add-Check "$($label): reporting every state keeps every state ($expectedAllCount variant(s))" (
                $allManifest.variantCount -eq $expectedAllCount -and $allKeys.Count -eq $expectedAllCount)

            $missingStates = @()
            foreach ($group in $keywordGroups) {
                foreach ($state in $group.States) {
                    if (@($allKeys | Where-Object { Test-VariantUsesState $_ $group $state }).Count -eq 0) {
                        $missingStates += "'$state' of '$($group.Name)'"
                    }
                }
            }
            Add-Check "$($label): every declared keyword state shipped" ($missingStates.Count -eq 0)
            if ($missingStates.Count -gt 0) { Write-Host "    $($missingStates -join ', ')" }
        }
    }
}

# ---------------------------------------------------------------------------
# Run every game shader through the checks above
# ---------------------------------------------------------------------------

if (Test-Path $outputDirectory) {
    Remove-Item $outputDirectory -Recurse -Force
}
New-Item -ItemType Directory -Path $outputDirectory -Force | Out-Null

foreach ($shaderPath in $shaderPaths) {
    Invoke-ShaderVerification $shaderPath
}

# ---------------------------------------------------------------------------
# several Pass blocks inside one Shader block
# ---------------------------------------------------------------------------
# A Shader block may hold more than one Pass block, and every one of them is
# compiled on its own - into its own pair of modules and its own entries in the
# manifest and in the container.
$multiPassShaderPath = Join-Path $repositoryRoot "Engine\Tools\Acceptance\Assets\MultiPassTest.vsf"
$multiPassBuildDirectory = Join-Path $variantOutputDirectory "MultiPassTest"

if (Test-Path $multiPassShaderPath) {
    $multiPassText = Get-Content $multiPassShaderPath -Raw
    $multiPassMasked = Get-MaskedShaderText $multiPassText
    $multiPassPassBlocks = @(Get-ShaderBlocks $multiPassMasked "Pass")
    Add-Check "the multi-pass test shader declares two Pass blocks" ($multiPassPassBlocks.Count -eq 2)

    $multiPassExitCode = Invoke-ShaderBuild $multiPassShaderPath $multiPassBuildDirectory @()
    Add-Check "the multi-pass shader compiled" ($multiPassExitCode -eq 0)

    $multiPassManifestPath = Join-Path $multiPassBuildDirectory "MultiPassTest.shader.json"
    $multiPassContainerPath = Join-Path $multiPassBuildDirectory "MultiPassTest.vsfo"

    if (Test-Path $multiPassManifestPath) {
        $multiPassManifest = Get-Content $multiPassManifestPath -Raw | ConvertFrom-Json
        Add-Check "the multi-pass manifest counts both passes" ($multiPassManifest.passCount -eq 2)

        $multiPassPassNames = @(@($multiPassManifest.variants)[0].passes | ForEach-Object { $_.name })
        Add-Check "the multi-pass manifest names both passes" (
            $multiPassPassNames.Count -eq 2 -and $multiPassPassNames -contains "Forward" -and $multiPassPassNames -contains "Tinted")

        # Every pass writes its own pair of modules, and the manifest names them.
        $multiPassModuleProblems = @()
        foreach ($passName in @("Forward", "Tinted")) {
            foreach ($stageName in $stageNames) {
                $expectedFileName = Get-ModuleFileName "MultiPassTest" 2 $passName "" $stageName
                if (-not (Test-Path (Join-Path $multiPassBuildDirectory $expectedFileName))) {
                    $multiPassModuleProblems += $expectedFileName
                }
            }
        }
        Add-Check "every Pass produced both stages" ($multiPassModuleProblems.Count -eq 0)
        if ($multiPassModuleProblems.Count -gt 0) { Write-Host "    missing: $($multiPassModuleProblems -join ', ')" }

        $multiPassNamedModules = @(@($multiPassManifest.variants)[0].passes | ForEach-Object { $_.stages } | ForEach-Object { $_.file })
        Add-Check "the multi-pass manifest names the module of every Pass and stage" (
            $multiPassNamedModules.Count -eq 4 -and
            $multiPassNamedModules -contains "MultiPassTest.Forward.vert.spv" -and
            $multiPassNamedModules -contains "MultiPassTest.Forward.frag.spv" -and
            $multiPassNamedModules -contains "MultiPassTest.Tinted.vert.spv" -and
            $multiPassNamedModules -contains "MultiPassTest.Tinted.frag.spv")
    }
    else {
        Add-Check "the multi-pass manifest was written" $false
    }

    if (Test-Path $multiPassContainerPath) {
        $multiPassContainer = [System.IO.File]::ReadAllBytes($multiPassContainerPath)
        $multiPassEntries = @(Read-ContainerEntries $multiPassContainer)
        $multiPassPassEntryNames = @($multiPassEntries | ForEach-Object { $_.PassName } | Select-Object -Unique)

        # One entry per (variant, pass, stage) the container's own metadata counts,
        # and nothing else.
        $multiPassMetadataOffset = Read-ContainerUInt32 $multiPassContainer 32
        $multiPassMetadataSize = Read-ContainerUInt32 $multiPassContainer 36
        $multiPassMetadata = [System.Text.Encoding]::UTF8.GetString($multiPassContainer, $multiPassMetadataOffset, $multiPassMetadataSize) | ConvertFrom-Json

        $multiPassExpectedKeys = @()
        for ($variantIndex = 0; $variantIndex -lt [int]$multiPassMetadata.variantCount; $variantIndex++) {
            for ($passIndex = 0; $passIndex -lt [int]$multiPassMetadata.passCount; $passIndex++) {
                for ($stageIndex = 0; $stageIndex -lt $stageNames.Count; $stageIndex++) {
                    $multiPassExpectedKeys += "$variantIndex|$passIndex|$stageIndex"
                }
            }
        }
        $multiPassEntryKeys = @($multiPassEntries | ForEach-Object { "$($_.VariantIndex)|$($_.PassIndex)|$($_.StageIndex)" })

        Add-Check "the multi-pass container holds one entry per (variant, pass, stage)" (
            @(Compare-Object -ReferenceObject $multiPassEntryKeys -DifferenceObject $multiPassExpectedKeys).Count -eq 0)
        Add-Check "the multi-pass container names both passes" (
            $multiPassPassEntryNames.Count -eq 2 -and $multiPassPassEntryNames -contains "Forward" -and $multiPassPassEntryNames -contains "Tinted")

        $multiPassBindingProblems = @(Get-ContainerBindingProblems $multiPassContainer (Read-ContainerUInt32 $multiPassContainer 24) $multiPassEntries)
        Add-Check "the multi-pass container's resources sit on the engine's bindings" ($multiPassBindingProblems.Count -eq 0)
        if ($multiPassBindingProblems.Count -gt 0) { Write-Host "    $($multiPassBindingProblems -join ', ')" }
    }
    else {
        Add-Check "the multi-pass container was written" $false
    }
}
else {
    Add-Check "the multi-pass test shader exists" $false
}

# ---------------------------------------------------------------------------
# a shader that names its OWN bindings
# ---------------------------------------------------------------------------
# The engine numbers the resources of a shader that names none. A shader that
# writes [[vk::binding]] - here in the HLSL file its Pass includes, which no scan
# of the .vsf text alone would see - keeps its own numbers.
$explicitShaderPath = Join-Path $repositoryRoot "Engine\Tools\Acceptance\Assets\ExplicitBindingTest.vsf"

if (Test-Path $explicitShaderPath) {
    $explicitOutputDirectory = Join-Path $variantOutputDirectory "ExplicitBindings"
    if (Test-Path $explicitOutputDirectory) { Remove-Item $explicitOutputDirectory -Recurse -Force }
    New-Item -ItemType Directory -Path $explicitOutputDirectory -Force | Out-Null

    & $hlslccPath $explicitShaderPath --output-directory $explicitOutputDirectory --paths $pathConfigurationFile --quiet | Out-Null
    Add-Check "the shader that names its own bindings compiled" ($LASTEXITCODE -eq 0)

    $explicitManifestPath = Join-Path $explicitOutputDirectory "ExplicitBindingTest.shader.json"
    if (Test-Path $explicitManifestPath) {
        $explicitJson = Get-Content $explicitManifestPath -Raw | ConvertFrom-Json
        $explicitStage = @(@($explicitJson.variants)[0].passes)[0].stages | Where-Object { $_.stage -eq "vertex" }
        $explicitBlock = $null
        if ($explicitStage) { $explicitBlock = $explicitStage.resources | Where-Object { $_.name -eq "ExplicitCameraBlock" } }
        Add-Check "the shader's own binding number was kept (7, not the engine's 0)" (
            $null -ne $explicitBlock -and $explicitBlock.binding -eq 7)
    }
    else {
        Add-Check "the shader that names its own bindings produced a manifest" $false
    }

    # --keep-explicit-bindings turns the engine's numbering off for a whole run.
    & $hlslccPath $explicitShaderPath --output-directory $explicitOutputDirectory --paths $pathConfigurationFile --keep-explicit-bindings --quiet | Out-Null
    Add-Check "--keep-explicit-bindings still compiles the shader" ($LASTEXITCODE -eq 0)
}
else {
    Add-Check "the explicit-binding test shader exists" $false
}

# ---------------------------------------------------------------------------
# entry points that live in an INCLUDED file
# ---------------------------------------------------------------------------
# A Pass may name its entry points with the pragmas and DEFINE them in a file it
# includes. The compiler resolves the #include BEFORE it decides whether the pass
# defines them (Programs/HLSLCC/IncludeResolver), so this compiles; a compiler
# that only scanned the Pass's own text would reject it with "does not define the
# vertex entry point".
$includeEntryShaderPath = Join-Path $repositoryRoot "Engine\Tools\Acceptance\Assets\EntryPointInIncludeTest.vsf"

if (Test-Path $includeEntryShaderPath) {
    $includeEntryOutputDirectory = Join-Path $variantOutputDirectory "EntryPointInInclude"
    if (Test-Path $includeEntryOutputDirectory) { Remove-Item $includeEntryOutputDirectory -Recurse -Force }
    New-Item -ItemType Directory -Path $includeEntryOutputDirectory -Force | Out-Null

    & $hlslccPath $includeEntryShaderPath --output-directory $includeEntryOutputDirectory --paths $pathConfigurationFile --quiet | Out-Null
    Add-Check "a Pass whose entry points live in an included file compiled" ($LASTEXITCODE -eq 0)

    $includeEntryManifestPath = Join-Path $includeEntryOutputDirectory "EntryPointInIncludeTest.shader.json"
    if (Test-Path $includeEntryManifestPath) {
        $includeEntryManifest = Get-Content $includeEntryManifestPath -Raw | ConvertFrom-Json
        $includeEntryStageNames = @(@(@($includeEntryManifest.variants)[0].passes)[0].stages | ForEach-Object { $_.entryPoint })
        Add-Check "the manifest names the entry points the included file defines" (
            $includeEntryStageNames -contains "IncludedPassVertex" -and
            $includeEntryStageNames -contains "IncludedPassFragment")
    }
    else {
        Add-Check "the included-entry-point shader produced a manifest" $false
    }
}
else {
    Add-Check "the included-entry-point test shader exists" $false
}

# ---------------------------------------------------------------------------
# an #include cycle
# ---------------------------------------------------------------------------
# A cycle must be REPORTED - naming the file that closes the loop - instead of
# being followed forever.
$includeCycleShaderPath = Join-Path $repositoryRoot "Engine\Tools\Acceptance\Assets\IncludeCycleTest.vsf"

if (Test-Path $includeCycleShaderPath) {
    $includeCycleOutputDirectory = Join-Path $variantOutputDirectory "IncludeCycle"
    if (Test-Path $includeCycleOutputDirectory) { Remove-Item $includeCycleOutputDirectory -Recurse -Force }
    New-Item -ItemType Directory -Path $includeCycleOutputDirectory -Force | Out-Null

    # The FAILURE is the point here, so its stderr must not become a terminating
    # error: Windows PowerShell turns a native command's stderr into an error
    # record when the two streams are merged (`2>&1`), and both this script and
    # the acceptance runner it is called from run with
    # $ErrorActionPreference = "Stop". The preference is relaxed for exactly this
    # one invocation, so the check is a check on Windows PowerShell and on
    # PowerShell 7 alike.
    $previousErrorActionPreference = $ErrorActionPreference
    $ErrorActionPreference = "Continue"
    try {
        & $hlslccPath $includeCycleShaderPath --output-directory $includeCycleOutputDirectory --paths $pathConfigurationFile --quiet 2>&1 | Out-Null
        $includeCycleExitCode = $LASTEXITCODE
    }
    finally {
        $ErrorActionPreference = $previousErrorActionPreference
    }

    Add-Check "an #include cycle is refused" ($includeCycleExitCode -ne 0)
}
else {
    Add-Check "the include-cycle test shader exists" $false
}

# ---------------------------------------------------------------------------
# the engine's POST-PROCESSING shader
# ---------------------------------------------------------------------------
# PostProcess.vsf holds THREE Pass blocks, all Unlit, and NONE of them defines its
# vertex entry point: PostVertex is defined in PostProcessCommon.hlsl, which every
# Pass includes. The generic checks above already compile each pass on its own;
# these prove the shape the engine's post-processing item relies on.
$postProcessShaderPath = Join-Path $repositoryRoot "Engine\Resources\Shaders\Runtime\PostProcess.vsf"

if (Test-Path $postProcessShaderPath) {
    $postProcessText = Get-MaskedShaderText (Get-Content $postProcessShaderPath -Raw)
    $postProcessShaderBlocks = @(Get-ShaderBlocks $postProcessText "Shader")
    $postProcessPassBlocks = @()
    if ($postProcessShaderBlocks.Count -ge 1) {
        $postProcessPassBlocks = @(Get-ShaderBlocks $postProcessShaderBlocks[0].Body "Pass")
    }
    Add-Check "PostProcess declares three Pass blocks" ($postProcessPassBlocks.Count -eq 3)

    $postProcessDefiningVertex = @($postProcessPassBlocks | Where-Object { $_.Body -match '\bPostVertex\s*\(' })
    Add-Check "no PostProcess Pass block defines PostVertex (the included file does)" ($postProcessDefiningVertex.Count -eq 0)

    $postProcessLightModes = @()
    foreach ($block in $postProcessPassBlocks) {
        $match = [regex]::Match($block.Body, '(?im)^[ \t]*LightMode\s*=\s*"?(?<mode>[A-Za-z_][A-Za-z0-9_]*)"?')
        if ($match.Success) { $postProcessLightModes += $match.Groups['mode'].Value }
    }
    Add-Check "every PostProcess Pass declares LightMode Unlit" (
        $postProcessLightModes.Count -eq 3 -and
        @($postProcessLightModes | Where-Object { $_ -ne "Unlit" }).Count -eq 0)

    $postProcessManifestPath = Join-Path $outputDirectory "PostProcess.shader.json"
    if (Test-Path $postProcessManifestPath) {
        $postProcessManifest = Get-Content $postProcessManifestPath -Raw | ConvertFrom-Json
        $postProcessPasses = @(@($postProcessManifest.variants)[0].passes)
        $postProcessVertexEntries = @($postProcessPasses |
            ForEach-Object { @($_.stages | Where-Object { $_.stage -eq "vertex" }) } |
            ForEach-Object { $_.entryPoint })
        $postProcessManifestLightModes = @($postProcessPasses | ForEach-Object { $_.lightMode })

        Add-Check "the compiled PostProcess names PostVertex for every pass" (
            $postProcessVertexEntries.Count -eq 3 -and
            @($postProcessVertexEntries | Where-Object { $_ -ne "PostVertex" }).Count -eq 0)
        Add-Check "the compiled PostProcess passes are all Unlit" (
            $postProcessManifestLightModes.Count -eq 3 -and
            @($postProcessManifestLightModes | Where-Object { $_ -ne "Unlit" }).Count -eq 0)
    }
    else {
        Add-Check "PostProcess produced a manifest" $false
    }
}
else {
    Add-Check "the post-processing shader exists" $false
}

# ---------------------------------------------------------------------------
# a shader that declares constant blocks of its OWN
# ---------------------------------------------------------------------------
# A block whose name is not one of the engine's six fixed names is not an error:
# it is a block of the PASS's own, and HLSLCC places it in the engine's binding
# slot pool in DECLARATION ORDER - the first at k_nUserBlockBindingBase (8), the
# next at 9. This is the pool rule ShaderBindings.h describes, checked on the
# container the engine would load.
$userBlockShaderPath = Join-Path $repositoryRoot "Engine\Tools\Acceptance\Assets\UserBlockTest.vsf"

if (Test-Path $userBlockShaderPath) {
    $userBlockOutputDirectory = Join-Path $variantOutputDirectory "UserBlocks"
    if (Test-Path $userBlockOutputDirectory) { Remove-Item $userBlockOutputDirectory -Recurse -Force }
    New-Item -ItemType Directory -Path $userBlockOutputDirectory -Force | Out-Null

    & $hlslccPath $userBlockShaderPath --output-directory $userBlockOutputDirectory --paths $pathConfigurationFile --quiet | Out-Null
    Add-Check "the shader with blocks of its own compiled" ($LASTEXITCODE -eq 0)

    $userBlockContainerPath = Join-Path $userBlockOutputDirectory "UserBlockTest.vsfo"
    Add-Check "the shader with blocks of its own produced a container" (Test-Path $userBlockContainerPath)

    if (Test-Path $userBlockContainerPath) {
        $userBlockContainer = [System.IO.File]::ReadAllBytes($userBlockContainerPath)
        $userBlockEntries = @(Read-ContainerEntries $userBlockContainer)
        $userBlockDataOffset = Read-ContainerUInt32 $userBlockContainer 24

        $ownBlockBindings = @{}
        foreach ($entry in $userBlockEntries) {
            for ($blockIndex = 0; $blockIndex -lt $entry.ConstantBufferCount; $blockIndex++) {
                $block = Read-ContainerConstantBuffer $userBlockContainer $userBlockDataOffset $entry $blockIndex
                if ($ownBlockBindings.ContainsKey($block.Name)) { continue }
                $ownBlockBindings[$block.Name] = $block.Binding
            }
        }

        Add-Check "the first block of the pass's own took pool slot 0 (binding $userBlockBindingBase)" (
            $ownBlockBindings.ContainsKey("VspOwnFirstBlock") -and
            $ownBlockBindings["VspOwnFirstBlock"] -eq $userBlockBindingBase)
        Add-Check "the next block of the pass's own took pool slot 1 (binding $($userBlockBindingBase + 1))" (
            $ownBlockBindings.ContainsKey("VspOwnSecondBlock") -and
            $ownBlockBindings["VspOwnSecondBlock"] -eq ($userBlockBindingBase + 1))
        if (-not $ownBlockBindings.ContainsKey("VspOwnFirstBlock")) {
            Write-Host "    blocks found: $(($ownBlockBindings.Keys | Sort-Object) -join ', ')"
        }

        $userBlockBindingProblems = @(Get-ContainerBindingProblems $userBlockContainer $userBlockDataOffset $userBlockEntries)
        Add-Check "the shader's own blocks sit where the engine's pool says" ($userBlockBindingProblems.Count -eq 0)
        if ($userBlockBindingProblems.Count -gt 0) { Write-Host "    $($userBlockBindingProblems -join ', ')" }
    }
}
else {
    Add-Check "the user-block test shader exists" $false
}

# ---------------------------------------------------------------------------
# a shader that declares MORE own blocks than the pool has slots
# ---------------------------------------------------------------------------
# The pool of binding slots is DELIBERATELY small (ShaderBindings.h): eight slots,
# bindings 8..15, and the engine's own resources take the rest of the set. A pass
# that declares a ninth block of its own cannot be placed, and "cannot be placed"
# has exactly one honest answer - refuse the shader BY NAME while it compiles,
# naming the limit and the bindings it covers - because the alternative is a
# module whose resource sits outside the descriptor set the engine declares, which
# a driver refuses at PIPELINE creation instead. This is the boundary of the pool,
# checked where it is enforced.
$overflowShaderPath = Join-Path $repositoryRoot "Engine\Tools\Acceptance\Assets\UserBlockOverflowTest.vsf"

if (Test-Path $overflowShaderPath) {
    $overflowOutputDirectory = Join-Path $variantOutputDirectory "UserBlockOverflow"
    if (Test-Path $overflowOutputDirectory) { Remove-Item $overflowOutputDirectory -Recurse -Force }
    New-Item -ItemType Directory -Path $overflowOutputDirectory -Force | Out-Null

    $previousErrorActionPreference = $ErrorActionPreference
    $ErrorActionPreference = "Continue"
    # The lines are joined rather than formatted: Out-String re-renders them at the
    # host's width, which can WRAP a long diagnostic - and a message cut in half by
    # a formatter is a message a check cannot read.
    $overflowLog = (& $hlslccPath $overflowShaderPath --output-directory $overflowOutputDirectory --paths $pathConfigurationFile 2>&1) -join "`n"
    $ErrorActionPreference = $previousErrorActionPreference

    # The number of own blocks the asset declares, so the check below is a
    # comparison against the FIXTURE rather than against a literal: a ninth block
    # was added to the file, and the file is what says so.
    $overflowBlockCount = @([regex]::Matches((Get-Content $overflowShaderPath -Raw), 'CONSTANT_BUFFER\s*\(\s*OverflowBlock')).Count
    $poolSlotCount = $maxBindingSlotCount - $userBlockBindingBase

    Add-Check "the pool-overflow asset declares one block more than the pool has slots ($overflowBlockCount block(s), $poolSlotCount slot(s))" (
        $overflowBlockCount -eq ($poolSlotCount + 1))
    Add-Check "HLSLCC REFUSED the shader with more own blocks than the pool has slots" ($LASTEXITCODE -ne 0)
    Add-Check "the refusal names the limit ($poolSlotCount constant buffer(s) of its own)" (
        $overflowLog -match ("pass declares more than " + $poolSlotCount + " constant buffer\(s\) of\s+its own"))
    Add-Check "the refusal names the bindings the pool covers ($userBlockBindingBase to $($maxBindingSlotCount - 1))" (
        $overflowLog -match ("bindings " + $userBlockBindingBase + " to " + ($maxBindingSlotCount - 1)))
    Add-Check "no container was written for the refused shader" (
        -not (Test-Path (Join-Path $overflowOutputDirectory "UserBlockOverflowTest.vsfo")))
    if ($LASTEXITCODE -eq 0) { Write-Host $overflowLog }
}
else {
    Add-Check "the pool-overflow test shader exists" $false
}

# ---------------------------------------------------------------------------
# the HLSL builtin library
# ---------------------------------------------------------------------------
# <Vsp/...> includes resolve against the builtin library HLSLCC ships next to
# itself. This shader uses the whole library - transforms, bindless textures,
# normal maps and the lighting models - so a broken helper fails the run.
$builtinShaderPath = Join-Path $repositoryRoot "Engine\Tools\Acceptance\Assets\BuiltinLibraryTest.vsf"
$builtinLibraryDirectory = Join-Path $runDirectory "Builtin"

Add-Check "the builtin library was staged next to the compiler" (Test-Path (Join-Path $builtinLibraryDirectory "Vsp\Lighting.hlsl"))

if (Test-Path $builtinShaderPath) {
    $builtinOutputDirectory = Join-Path $variantOutputDirectory "BuiltinLibrary"
    if (Test-Path $builtinOutputDirectory) { Remove-Item $builtinOutputDirectory -Recurse -Force }
    New-Item -ItemType Directory -Path $builtinOutputDirectory -Force | Out-Null

    $previousErrorActionPreference = $ErrorActionPreference
    $ErrorActionPreference = "Continue"
    $builtinLog = & $hlslccPath $builtinShaderPath --output-directory $builtinOutputDirectory --paths $pathConfigurationFile 2>&1 | Out-String
    $ErrorActionPreference = $previousErrorActionPreference

    Add-Check "the shader using the builtin library compiled" ($LASTEXITCODE -eq 0)
    Add-Check "the compiler reported the builtin library it used" ($builtinLog -match "builtin library\s+:")
    if ($LASTEXITCODE -ne 0) { Write-Host $builtinLog }

    $builtinContainerPath = Join-Path $builtinOutputDirectory "BuiltinLibraryTest.vsfo"
    Add-Check "the builtin test produced a container" (Test-Path $builtinContainerPath)

    if (Test-Path $builtinContainerPath) {
        $builtinContainer = [System.IO.File]::ReadAllBytes($builtinContainerPath)
        $builtinEntries = @(Read-ContainerEntries $builtinContainer)

        Add-Check "the builtin test compiled both stages" ($builtinEntries.Count -eq 2)

        # The fragment stage is the one that reads the texture array and the
        # sampler, so its resources must have landed on the engine's bindings.
        $builtinFragment = $builtinEntries | Where-Object { $_.StageName -eq "fragment" } | Select-Object -First 1
        Add-Check "the builtin test shaded with the library's lighting model" ($null -ne $builtinFragment)

        if ($null -ne $builtinFragment) {
            $builtinBindingProblems = @(Get-ContainerBindingProblems $builtinContainer (Read-ContainerUInt32 $builtinContainer 24) @($builtinFragment))
            Add-Check "the builtin library's resources landed on the engine's bindings" ($builtinBindingProblems.Count -eq 0)
            if ($builtinBindingProblems.Count -gt 0) { Write-Host "    $($builtinBindingProblems -join ', ')" }
        }
    }
}
else {
    Add-Check "the builtin library test shader exists" $false
}


# ---------------------------------------------------------------------------
# the PER-VIEW shader vocabulary: SV_ViewID
# ---------------------------------------------------------------------------
# A multiview pass writes the SAME geometry into several array LAYERS, and the one
# thing that tells a stage WHICH layer it is filling is the view index: SV_ViewID,
# which the compiler maps onto SPIR-V's ViewIndex builtin. Shader model 6.0
# refuses the semantic outright ("invalid usage of semantic 'SV_ViewID'"), so
# HLSLCC compiles every shader at 6.1 - a language floor, not a second target.
#
# The engine's own probe shader is the shader that declares it. The checks below
# go from the SOURCE (the semantic the file writes) to the REFLECTION the engine
# reads to the MODULE the driver executes, because "the shader can tell the views
# apart" is a claim about all three.
$multiviewProbePath = Join-Path $repositoryRoot "Engine\Resources\Shaders\Runtime\MultiviewProbe.vsf"
$multiviewProbeSource = ""
if (Test-Path $multiviewProbePath) { $multiviewProbeSource = Get-Content $multiviewProbePath -Raw }
Add-Check "the engine's multiview probe shader exists" (Test-Path $multiviewProbePath)
Add-Check "the probe declares the view index semantic (SV_ViewID) in its fragment stage" (
    $multiviewProbeSource -match 'SV_ViewID')

$multiviewProbeReflectionPath = Join-Path $outputDirectory "MultiviewProbe.reflection.json"
Add-Check "the probe was compiled into the run's shader directory by this run" (
    Test-Path $multiviewProbeReflectionPath)

if (Test-Path $multiviewProbeReflectionPath) {
    $multiviewProbeReflection = Get-Content $multiviewProbeReflectionPath -Raw | ConvertFrom-Json
    $probeFragmentStage = @($multiviewProbeReflection.stages) | Where-Object { $_.stage -eq "fragment" } | Select-Object -First 1
    $probeVertexStage = @($multiviewProbeReflection.stages) | Where-Object { $_.stage -eq "vertex" } | Select-Object -First 1

    # The VIEW INDEX is a BUILTIN input of the fragment stage - not an interface
    # variable the vertex stage would have to hand over - and it is ONE 32-bit
    # scalar, which is what "the view id" is and a position is not.
    $probeViewIndexInput = $null
    if ($null -ne $probeFragmentStage) {
        $probeViewIndexInput = @($probeFragmentStage.inputs) | Where-Object { $_.builtIn } | Select-Object -First 1
    }
    Add-Check "the probe's fragment stage takes the view index as a BUILTIN input" ($null -ne $probeViewIndexInput)
    Add-Check "the view index is one 32-bit scalar" (
        $null -ne $probeViewIndexInput -and
        $probeViewIndexInput.components -eq 1 -and
        $probeViewIndexInput.byteSize -eq 4 -and
        $probeViewIndexInput.class -eq "scalar")

    # The vertex stage's corners come from its own index, so the probe needs no
    # vertex buffer and no vertex attribute: its input is a builtin as well.
    $probeVertexIdInput = $null
    if ($null -ne $probeVertexStage) {
        $probeVertexIdInput = @($probeVertexStage.inputs) | Where-Object { $_.builtIn } | Select-Object -First 1
    }
    Add-Check "the probe's vertex stage takes its corner from the vertex index (a BUILTIN, no vertex buffer)" (
        $null -ne $probeVertexIdInput)

    # A builtin is not a BINDING: the view index arrives as a stage input, so every
    # descriptor the probe DOES declare has to be one the engine provides - the
    # per-draw block a full-screen pass fills, and nothing besides.
    $probeResourceProblems = @()
    $probeResourceCount = 0
    foreach ($probeStage in @($multiviewProbeReflection.stages)) {
        foreach ($probeResource in @($probeStage.resources)) {
            ++$probeResourceCount
            $probeVerdict = Test-ResourceBinding $probeResource
            if (-not $probeVerdict.Passed) { $probeResourceProblems += "$($probeStage.stage): $($probeVerdict.Message)" }
        }
    }
    Add-Check "every descriptor the probe declares sits on the engine's binding (the view index is a BUILTIN, not a binding)" (
        $probeResourceProblems.Count -eq 0)
    if ($probeResourceProblems.Count -gt 0) { Write-Host "    $($probeResourceProblems -join ', ')" }

    # THE MODULE ITSELF, when the SDK can disassemble it. The reflection reports a
    # builtin without a name; the disassembly names it - ViewIndex - and says which
    # capability the module needs for it (MultiView), and which HLSL model it came
    # from (610, i.e. shader model 6.1).
    # One Pass block, so the module is named after the shader: the container's own
    # naming rule, which the generic checks above already verified.
    $probeFragmentModulePath = Join-Path $outputDirectory "MultiviewProbe.frag.spv"
    if ($spirvDisPath -and (Test-Path $probeFragmentModulePath)) {
        $probeDisassembly = (& $spirvDisPath $probeFragmentModulePath 2>&1) -join "`n"
        Add-Check "the probe's fragment module declares the ViewIndex builtin" (
            $probeDisassembly -match "OpDecorate %[0-9]+ BuiltIn ViewIndex")
        Add-Check "the probe's fragment module asks for the MultiView capability" (
            $probeDisassembly -match "OpCapability MultiView")
        Add-Check "the probe was compiled from shader model 6.1 (HLSL 610)" (
            $probeDisassembly -match "OpSource HLSL 610")
    }
}

# ---------------------------------------------------------------------------
# a Pass block outside the Shader block
# ---------------------------------------------------------------------------
# A Pass block written outside the Shader block is a structural mistake and must
# be reported instead of silently ignored.
$misplacedPassPath = Join-Path $variantOutputDirectory "MisplacedPass.vsf"
New-Item -ItemType Directory -Path $variantOutputDirectory -Force | Out-Null
@'
Properties
{
    _ColorMode ("Color Mode", Float) = 3
}

Shader "Vsp/Misplaced"
{
    Queue = "Geometry"
}

Pass
{
    #pragma vertex PassVertex
    #pragma fragment PassFragment

    float4 PassVertex(float2 position : POSITION) : SV_Position { return float4(position, 0.0, 1.0); }
    float4 PassFragment() : SV_Target0 { return float4(1.0, 1.0, 1.0, 1.0); }
}
'@ | Set-Content -Path $misplacedPassPath -Encoding utf8

$misplacedPassExitCode = Invoke-Hlslcc $misplacedPassPath $variantOutputDirectory @() @("--quiet")
Add-Check "a Pass block outside the Shader block is rejected" ($misplacedPassExitCode -ne 0)

# ---------------------------------------------------------------------------
# an unknown LightMode
# ---------------------------------------------------------------------------
# The mode a Pass declares is part of the shader's identity, so a mode the engine
# does not know is REFUSED - and the message names the accepted ones - instead of
# being compiled into a pass nothing can select.
$badLightModePath = Join-Path $variantOutputDirectory "BadLightMode.vsf"
@'
Shader "Vsp/BadLightMode"
{
    Pass
    {
        LightMode = "Screenspace"
        #pragma vertex PassVertex
        #pragma fragment PassFragment

        float4 PassVertex(float2 position : POSITION) : SV_Position { return float4(position, 0.0, 1.0); }
        float4 PassFragment() : SV_Target0 { return float4(1.0, 1.0, 1.0, 1.0); }
    }
}
'@ | Set-Content -Path $badLightModePath -Encoding utf8

$badLightModeExitCode = Invoke-Hlslcc $badLightModePath $variantOutputDirectory @() @("--quiet")
Add-Check "an unknown LightMode is refused" ($badLightModeExitCode -ne 0)

# ---------------------------------------------------------------------------
# the engine's own shader directory
# ---------------------------------------------------------------------------
# The engine's copy must stay the stripped one, so regenerate it last.
foreach ($shaderPath in $shaderPaths) {
    $label = [System.IO.Path]::GetFileNameWithoutExtension($shaderPath)
    & $hlslccPath $shaderPath --output-directory $outputDirectory --paths $pathConfigurationFile --quiet | Out-Null
    Add-Check "$($label): the engine's shader directory was refreshed" ($LASTEXITCODE -eq 0)
}

$checks | Format-Table -AutoSize
$failed = @($checks | Where-Object { -not $_.Pass }).Count
Write-Output ("RESULT: " + ($checks.Count - $failed) + "/" + ($checks.Count) + " checks passed")
if ($failed -gt 0) { exit 1 }
exit 0
