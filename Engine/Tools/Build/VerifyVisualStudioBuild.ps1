<#
.SYNOPSIS
    Proves that VspEngine.slnx builds and stages a complete, runnable engine
    directory.

.DESCRIPTION
    VspEngine.slnx describes both halves as one mixed C++/C# Visual Studio
    solution: the native sources are static libraries that the solution
    aggregates into Engine.Native.dll and the executables, while Engine.Managed,
    Engine.Managed.UI, Engine.Managed.Profiler, Editor, GameAssembly, VspTests,
    BuildTool build through the .NET SDK and stage into
    the same run tree.

    This script is the acceptance for that claim, because a green MSBuild exit
    code is not enough on its own. A solution can compile yet still leak its
    binaries into per-project bin/obj directories, forget a content folder,
    stage an older assembly, or produce an Engine.Native.dll that cannot load. So
    the verifier checks the three things a broken solution gets wrong, in the
    order the failure would hurt:

      1. BUILD - MSBuild builds the solution with restore. On failure the first
         ': error ' lines are printed verbatim, followed by the tail of the
         build transcript, so the exact file:line and diagnostic are visible.
      2. STAGE - the run directory must hold every artifact a run needs: the
         loader DLL, the three executables plus BuildTool.exe, every managed
         assembly and the runtimeconfig, both manifests, the shipped
         configuration and every content folder. A present/missing table is
         printed and any missing item fails the run.
      3. RUN (Debug only) - Launch_Game.exe is started from the run directory with the same
         deterministic fixed frame clock the project's acceptance test uses
         (--silent --frames=N --fixed-delta-time=16.6667) and waited for. The
         smoke run fails when the process exits non-zero, writes no new engine
         log, or logs an [ERROR], [WARNING] or [FATAL] line - the same
         judgement RunAcceptance.ps1 makes, because this script reuses its
         helper file (Engine/Tools/Acceptance/AcceptanceTestHelpers.ps1) for
         process start, wait, newest-log discovery and log scanning instead of
         reimplementing them.

    The script writes one build transcript under Engine/Intermediate/VerifyVS/
    and otherwise changes nothing. It exits 0 only when the build, the staged
    tree and the smoke run all pass, and prints VERIFY PASSED or VERIFY FAILED
    as its final line.

.PARAMETER Configuration
    Debug (default) or Release. Selects Engine/Binaries/<Configuration> as the
    run directory that is checked and smoke-run.

.PARAMETER Platform
    MSBuild platform passed as -p:Platform; x64 by default.

.PARAMETER SolutionPath
    The solution to build. Defaults to <repository>/VspEngine.slnx.

.PARAMETER SkipBuild
    Check and smoke-run the run directory without building it first. Useful to
    re-check a staged tree quickly.

.PARAMETER SkipRun
    Build and verify the staged artifacts but do not start Launch_Game.exe.

.PARAMETER Verbosity
    MSBuild -v: value: quiet, minimal (default), normal, detailed, diagnostic.

.PARAMETER SmokeFrames
    Number of frames the smoke run asks the engine for. 120 by default: enough
    to open the window, load the shaders and draw frames, while staying well
    below the acceptance test's 640-frame run.

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File Engine/Tools/Build/VerifyVisualStudioBuild.ps1

    Verifies a Debug build from scratch: builds VspEngine.slnx, checks the run
    directory and runs the smoke test.

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File Engine/Tools/Build/VerifyVisualStudioBuild.ps1 -Configuration Release

    The same for Release.

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File Engine/Tools/Build/VerifyVisualStudioBuild.ps1 -SkipBuild -SkipRun

    Artifact-only check of the Debug run directory.

.NOTES
    Exit codes: 0 = VERIFY PASSED, 1 = VERIFY FAILED.
    Build transcripts: Engine/Intermediate/VerifyVS/VerifyVS-<Configuration>-<timestamp>.log
    Reuses: Engine/Tools/Acceptance/AcceptanceTestHelpers.ps1
    Do not run this while another build of the same tree is running: MSBuild
    and the staged run directory are shared, and concurrent builds collide.
    MSBuild node count: the verifier builds with -m:1 (one MSBuild node). A
    confined host can refuse the named pipes multi-node MSBuild worker nodes
    use, so a -m build can fail without a compiler diagnostic; the project's
    acceptance helpers document and follow the same -m:1 rule.
#>
param(
    [ValidateSet("Debug", "Release")]
    [string]$Configuration = "Debug",

    [string]$Platform = "x64",

    [string]$SolutionPath = "",

    [switch]$SkipBuild,

    [switch]$SkipRun,

    [ValidateSet("quiet", "minimal", "normal", "detailed", "diagnostic")]
    [string]$Verbosity = "minimal",

    [int]$SmokeFrames = 120
)

$ErrorActionPreference = "Stop"

# ---------------------------------------------------------------------------
# Where things are
# ---------------------------------------------------------------------------

$repositoryRoot = (Resolve-Path -Path (Join-Path $PSScriptRoot "..\..\..")).Path
if (-not $SolutionPath)
{
    $SolutionPath = Join-Path -Path $repositoryRoot -ChildPath "VspEngine.slnx"
}
$solutionPath = [System.IO.Path]::GetFullPath($SolutionPath)
$runDirectory = Join-Path -Path $repositoryRoot -ChildPath ("Engine\Binaries\" + $Configuration)
$transcriptDirectory = Join-Path -Path $repositoryRoot -ChildPath "Engine\Intermediate\VerifyVS"
$acceptanceHelpersPath = Join-Path -Path $repositoryRoot -ChildPath "Engine\Tools\Acceptance\AcceptanceTestHelpers.ps1"
$pathsConfigPath = Join-Path -Path $repositoryRoot -ChildPath "Engine\Resources\Config\VspPaths.yaml"

# ---------------------------------------------------------------------------
# Bookkeeping
# ---------------------------------------------------------------------------

$script:failures = New-Object 'System.Collections.Generic.List[string]'
$script:smokeFailures = New-Object 'System.Collections.Generic.List[string]'
$script:msbuildDescription = "(not resolved)"
$script:buildResult = "not run"
$script:artifactsResult = "not checked"
$script:smokeResult = "not run"
$script:buildDuration = $null
$script:buildWarningCount = 0
$script:artifactsPresent = 0
$script:artifactsRequired = 0
$script:smokeDuration = $null
$script:smokeLogName = ""
$script:smokeProblemCount = 0
$script:smokeFrameLine = ""

# ---------------------------------------------------------------------------
# Reporting helpers
# ---------------------------------------------------------------------------

function Write-Section([string]$title)
{
    Write-Host ""
    Write-Host ("=== " + $title + " ===") -ForegroundColor Cyan
}

function Write-Step([string]$text)
{
    Write-Host ("  " + $text)
}

function Add-Failure([string]$message)
{
    if (-not $script:failures.Contains($message))
    {
        $script:failures.Add($message)
    }
    Write-Host ("  FAIL: " + $message) -ForegroundColor Red
}

function Add-SmokeFailure([string]$message)
{
    $script:smokeFailures.Add($message)
    Add-Failure $message
}

function Add-Pass([string]$message)
{
    Write-Host ("  OK:   " + $message) -ForegroundColor Green
}

function Format-Duration($span)
{
    if (-not $span)
    {
        return ""
    }
    if ($span.TotalSeconds -lt 90)
    {
        return ("{0:N1}s" -f $span.TotalSeconds)
    }
    return ("{0:N1}m" -f $span.TotalMinutes)
}

function Complete-Verification
{
    Write-Section "VERIFY SUMMARY"
    Write-Host ("  {0,-16} {1}" -f "Configuration", $Configuration)
    Write-Host ("  {0,-16} {1}" -f "Platform", $Platform)
    Write-Host ("  {0,-16} {1}" -f "MSBuild", $script:msbuildDescription)
    Write-Host ("  {0,-16} {1}" -f "Solution", $solutionPath)
    Write-Host ("  {0,-16} {1}" -f "Run directory", $runDirectory)
    Write-Host ("  {0,-16} {1}" -f "Build", $script:buildResult)
    Write-Host ("  {0,-16} {1}" -f "Artifacts", $script:artifactsResult)
    Write-Host ("  {0,-16} {1}" -f "Smoke run", $script:smokeResult)

    if ($script:failures.Count -eq 0)
    {
        Write-Host ""
        Write-Host "VERIFY PASSED" -ForegroundColor Green
        Write-Host ("Verified the staged " + $Configuration + " artifacts. Smoke run " + $script:smokeResult)
        exit 0
    }

    Write-Host ""
    Write-Host ("VERIFY FAILED (" + $script:failures.Count + " problem(s))") -ForegroundColor Red
    foreach ($failure in $script:failures)
    {
        Write-Host ("  - " + $failure) -ForegroundColor Red
    }
    exit 1
}

# ---------------------------------------------------------------------------
# MSBuild discovery
# ---------------------------------------------------------------------------

function Get-VsWherePath
{
    $candidates = @()
    if ($env:ProgramFiles)
    {
        $candidates += (Join-Path -Path $env:ProgramFiles -ChildPath "Microsoft Visual Studio\Installer\vswhere.exe")
    }
    $programFilesX86 = [Environment]::GetEnvironmentVariable("ProgramFiles(x86)")
    if ($programFilesX86)
    {
        $candidates += (Join-Path -Path $programFilesX86 -ChildPath "Microsoft Visual Studio\Installer\vswhere.exe")
    }
    foreach ($candidate in $candidates)
    {
        if (Test-Path -Path $candidate -PathType Leaf)
        {
            return $candidate
        }
    }
    return $null
}

# The probe list buildTool.msbuildRelativePaths publishes in VspPaths.yaml: a
# flat YAML list of Visual Studio install layouts relative to Program Files.
function Get-MsBuildProbeRelativePaths([string]$configPath)
{
    if (-not (Test-Path -Path $configPath -PathType Leaf))
    {
        return @()
    }
    $probes = @()
    $inSection = $false
    foreach ($line in (Get-Content -Path $configPath))
    {
        if ($line -match '^\s*msbuildRelativePaths:\s*$')
        {
            $inSection = $true
            continue
        }
        if (-not $inSection)
        {
            continue
        }
        if ($line -match '^\s*-\s*(\S.*?)\s*$')
        {
            $probes += $Matches[1]
            continue
        }
        if ($line -match '^\s*(#.*)?$')
        {
            continue
        }
        break
    }
    return $probes
}

function Resolve-MsBuildPath
{
    $previousErrorAction = $ErrorActionPreference
    $ErrorActionPreference = "Continue"
    try
    {
        # 1. vswhere, the way Visual Studio is meant to be discovered.
        $vsWherePath = Get-VsWherePath
        if ($vsWherePath)
        {
            $found = @(& $vsWherePath -latest -requires Microsoft.Component.MSBuild -find "MSBuild\**\Bin\MSBuild.exe" 2>$null)
            foreach ($candidate in $found)
            {
                $trimmed = ("$candidate").Trim()
                if ($trimmed -and (Test-Path -Path $trimmed -PathType Leaf))
                {
                    return [PSCustomObject]@{ Path = $trimmed; Source = "vswhere" }
                }
            }
        }

        # 2. The probe list VspPaths.yaml publishes for the build tool.
        $programFilesX86 = [Environment]::GetEnvironmentVariable("ProgramFiles(x86)")
        $roots = @()
        if ($env:ProgramFiles) { $roots += $env:ProgramFiles }
        if ($programFilesX86) { $roots += $programFilesX86 }
        foreach ($relativePath in (Get-MsBuildProbeRelativePaths -configPath $pathsConfigPath))
        {
            foreach ($root in $roots)
            {
                $candidate = [System.IO.Path]::GetFullPath((Join-Path -Path $root -ChildPath $relativePath))
                if (Test-Path -Path $candidate -PathType Leaf)
                {
                    return [PSCustomObject]@{ Path = $candidate; Source = "VspPaths.yaml buildTool.msbuildRelativePaths" }
                }
            }
        }

        # 3. An explicit override.
        if ($env:MSBUILD)
        {
            $candidate = ($env:MSBUILD).Trim().Trim('"')
            if (Test-Path -Path $candidate -PathType Container)
            {
                $candidate = Join-Path -Path $candidate -ChildPath "MSBuild.exe"
            }
            if (Test-Path -Path $candidate -PathType Leaf)
            {
                return [PSCustomObject]@{ Path = [System.IO.Path]::GetFullPath($candidate); Source = '$env:MSBUILD' }
            }
        }
    }
    finally
    {
        $ErrorActionPreference = $previousErrorAction
    }
    return $null
}

# Runs one MSBuild invocation, collects its merged output and returns it with
# the exit code and duration. EAP is relaxed around the native command so a
# build failure is returned as data instead of a terminating error, and the
# transcript is written from the same lines that are inspected below.
function Invoke-BuildCommand([string[]]$arguments, [string]$transcriptPath)
{
    $lines = @()
    $exitCode = 0
    $stopwatch = [System.Diagnostics.Stopwatch]::StartNew()
    $previousErrorAction = $ErrorActionPreference
    $ErrorActionPreference = "Continue"
    try
    {
        $lines = @(
            & $msbuild.Path @arguments 2>&1 |
                ForEach-Object {
                    if ($_ -is [System.Management.Automation.ErrorRecord]) { $_.ToString() } else { [string]$_ }
                } |
                Tee-Object -FilePath $transcriptPath
        )
        $exitCode = $LASTEXITCODE
    }
    finally
    {
        $ErrorActionPreference = $previousErrorAction
        $stopwatch.Stop()
    }
    return [PSCustomObject]@{ Lines = $lines; ExitCode = $exitCode; Duration = $stopwatch.Elapsed }
}

# ---------------------------------------------------------------------------
# 1. Build the solution
# ---------------------------------------------------------------------------

$buildFailed = $false

if ($SkipBuild)
{
    $script:buildResult = "SKIPPED (-SkipBuild)"
    Write-Section "Build (skipped)"
    Write-Step "The staged run directory is verified as it stands."
}
else
{
    Write-Section ("Build: " + $solutionPath)
    Write-Step ("Configuration: " + $Configuration + " | Platform: " + $Platform + " | Verbosity: " + $Verbosity)

    $msbuild = Resolve-MsBuildPath
    if (-not $msbuild)
    {
        Write-Step "MSBuild.exe was not found. Locations tried:"
        $vsWherePath = Get-VsWherePath
        if ($vsWherePath) { Write-Step ("vswhere: " + $vsWherePath) } else { Write-Step "vswhere: not found at C:\Program Files\Microsoft Visual Studio\Installer\vswhere.exe" }
        foreach ($probe in (Get-MsBuildProbeRelativePaths -configPath $pathsConfigPath))
        {
            if ($env:ProgramFiles) { Write-Step ("VspPaths.yaml probe: " + (Join-Path -Path $env:ProgramFiles -ChildPath $probe)) }
        }
        if ($env:MSBUILD) { Write-Step ("MSBUILD environment variable: " + $env:MSBUILD) } else { Write-Step "MSBUILD environment variable: not set" }
        $script:buildResult = "FAILED (MSBuild not found)"
        $script:artifactsResult = "NOT RUN (build failed)"
        $script:smokeResult = "NOT RUN (build failed)"
        Add-Failure "MSBuild.exe was not found through vswhere, the VspPaths.yaml probe list or the MSBUILD environment variable. Install Visual Studio with the MSBuild component, or set MSBUILD to a full MSBuild.exe path."
        Complete-Verification
    }

    $script:msbuildDescription = $msbuild.Path + " (" + $msbuild.Source + ")"
    Write-Step ("MSBuild: " + $script:msbuildDescription)

    if (-not (Test-Path -Path $solutionPath -PathType Leaf))
    {
        $script:buildResult = "FAILED (solution missing)"
        $script:artifactsResult = "NOT RUN (build failed)"
        $script:smokeResult = "NOT RUN (build failed)"
        Add-Failure ("The solution file " + $solutionPath + " does not exist. VspEngine.slnx and its projects must exist before the Visual Studio build can be verified.")
        Complete-Verification
    }

    # MSBuild version, for the record.
    $previousErrorAction = $ErrorActionPreference
    $ErrorActionPreference = "Continue"
    try { $versionOutput = @(& $msbuild.Path -version -nologo 2>&1) } finally { $ErrorActionPreference = $previousErrorAction }
    if ($versionOutput.Count -gt 0) { Write-Step ("Version: " + ("$($versionOutput[0])").Trim()) }

    New-Item -ItemType Directory -Force -Path $transcriptDirectory | Out-Null
    $transcriptPath = Join-Path -Path $transcriptDirectory -ChildPath ("VerifyVS-" + $Configuration + "-" + (Get-Date -Format "yyyyMMdd-HHmmss") + ".log")
    Write-Step ("Transcript: " + $transcriptPath)

    # The build line: restore and ONE MSBuild node (-m:1). A confined host can
    # refuse the named pipes multi-node MSBuild worker nodes use, which makes a
    # multi-node build fail without any compiler diagnostic; the project's own
    # acceptance helpers document and follow the same -m:1 rule.
    $buildArguments = @(
        $solutionPath,
        "-restore",
        "-m:1",
        ("-v:" + $Verbosity),
        ("-p:Configuration=" + $Configuration),
        ("-p:Platform=" + $Platform),
        "-nologo"
    )
    Write-Step ("Command: " + $msbuild.Path + " " + ($buildArguments -join " "))
    Write-Host ""

    $buildAttempt = Invoke-BuildCommand -arguments $buildArguments -transcriptPath $transcriptPath
    $buildLines = $buildAttempt.Lines
    $buildExitCode = $buildAttempt.ExitCode
    $script:buildDuration = $buildAttempt.Duration
    $script:buildWarningCount = @($buildLines | Where-Object { $_ -match ": warning " }).Count

    if ($buildExitCode -ne 0)
    {
        $buildFailed = $true
        $errorLines = @($buildLines | Where-Object { $_ -match ": error " })
        if ($errorLines.Count -eq 0)
        {
            $errorLines = @($buildLines | Where-Object { $_ -match "\berror\b" })
        }

        Write-Host ""
        Write-Host ("=== FIRST " + [Math]::Min(20, $errorLines.Count) + " BUILD ERROR LINE(S) ===") -ForegroundColor Red
        if ($errorLines.Count -eq 0)
        {
            Write-Host "  (the build reported no ': error ' line; see the transcript below)" -ForegroundColor Red
        }
        else
        {
            $errorLines | Select-Object -First 20 | ForEach-Object { Write-Host ("  " + $_) -ForegroundColor Red }
        }
        Write-Host ""
        Write-Host ("=== LAST 60 LINES OF " + $transcriptPath + " ===") -ForegroundColor Red
        $buildLines | Select-Object -Last 60 | ForEach-Object { Write-Host $_ }

        $firstError = "(no ': error ' line in the output)"
        if ($errorLines.Count -gt 0) { $firstError = $errorLines[0] }
        $script:buildResult = "FAILED (exit code " + $buildExitCode + ")"
        Add-Failure ("The solution build failed with exit code " + $buildExitCode + " after " + (Format-Duration $script:buildDuration) + ". First error: " + $firstError)
    }
    else
    {
        $script:buildResult = "PASS (" + (Format-Duration $script:buildDuration) + ", " + $script:buildWarningCount + " warning line(s), transcript " + [System.IO.Path]::GetFileName($transcriptPath) + ")"
        Add-Pass ("The solution built with exit code 0 in " + (Format-Duration $script:buildDuration) + " (" + $script:buildWarningCount + " warning line(s)).")
    }
}

# ---------------------------------------------------------------------------
# 2. The staged run directory
# ---------------------------------------------------------------------------

if ($buildFailed)
{
    Write-Section "Run directory (not checked)"
    Write-Step "The build failed, so the staged tree was not verified or run."
    $script:artifactsResult = "NOT RUN (build failed)"
    $script:smokeResult = "NOT RUN (build failed)"
}
else
{
    $requiredFiles = @(
        "Engine.Native.dll",
        "Launch_Game.exe",
        "Launch_Editor.exe",
        "HLSLCC.exe",
        "BuildTool.exe",
        "Engine.Managed.dll",
        "Engine.Managed.UI.dll",
        "Engine.Managed.Profiler.dll",
        "Editor.dll",
        "GameAssembly.dll",
        "Launch.runtimeconfig.json",
        "game.manifest",
        "editor.manifest",
        "BuildTool.dll",
        "BuildTool.runtimeconfig.json",
        "Shaders/SceneView.vsfo",
        "Shaders/UiQuad.vsfo",
        "Shaders/LitCube.vsfo"
    )
    $requiredDirectories = @(
        "Shaders",
        "Assets",
        "Project",
        "Locales",
        "Ui",
        "Builtin"
    )

    $script:artifactsRequired = $requiredFiles.Count + $requiredDirectories.Count
    $missingArtifacts = @()

    Write-Section ("Run directory: " + $runDirectory)
    Write-Host ("  {0,-42} {1,-6} {2,-8} {3}" -f "ARTIFACT", "KIND", "PRESENT", "DETAIL")
    Write-Host ("  {0,-42} {1,-6} {2,-8} {3}" -f ("-" * 42), ("-" * 6), ("-" * 8), ("-" * 24))

    foreach ($file in $requiredFiles)
    {
        $fullPath = Join-Path -Path $runDirectory -ChildPath $file
        $present = Test-Path -Path $fullPath -PathType Leaf
        $detail = ""
        if ($present)
        {
            $script:artifactsPresent += 1
            $size = (Get-Item -LiteralPath $fullPath).Length
            $detail = $size.ToString("N0") + " bytes"
        }
        else
        {
            $missingArtifacts += ($file -replace '\\', '/')
        }
        $presentText = "no"
        if ($present) { $presentText = "yes" }
        $line = "  {0,-42} {1,-6} {2,-8} {3}" -f $file, "file", $presentText, $detail
        if ($present) { Write-Host $line } else { Write-Host $line -ForegroundColor Red }
    }

    foreach ($directory in $requiredDirectories)
    {
        $fullPath = Join-Path -Path $runDirectory -ChildPath $directory
        $present = Test-Path -Path $fullPath -PathType Container
        $detail = ""
        if ($present)
        {
            $script:artifactsPresent += 1
            $count = @(Get-ChildItem -LiteralPath $fullPath -File -Recurse -ErrorAction SilentlyContinue).Count
            $detail = $count.ToString() + " file(s)"
        }
        else
        {
            $missingArtifacts += ($directory + "/")
        }
        $presentText = "no"
        if ($present) { $presentText = "yes" }
        $line = "  {0,-42} {1,-6} {2,-8} {3}" -f ($directory + "/"), "dir", $presentText, $detail
        if ($present) { Write-Host $line } else { Write-Host $line -ForegroundColor Red }
    }

    # ONE BUILD DESCRIPTION, ONE LIBRARY LOCATION: the solution links its static
    # libraries from Engine/Intermediate/Object/<Configuration>_x64/lib. A lib/
    # directory inside the run directory is residue of the removed second build
    # description, and it could silently satisfy a link with stale archives.
    $staleLibraryDirectory = Join-Path -Path $runDirectory -ChildPath "lib"
    if (Test-Path -Path $staleLibraryDirectory -PathType Container)
    {
        Add-Failure ("The run directory holds a stale static-library directory (" + $staleLibraryDirectory + "). Static libraries belong in Engine/Intermediate/Object/<Configuration>_x64/lib; a lib/ inside the run directory is residue of the removed second build description and could satisfy a link with stale archives.")
    }
    else
    {
        Add-Pass "The run directory holds no stale static-library directory (lib/)."
    }

    # THE MANAGED P/INVOKE SURFACE. Both sides of the C ABI are hand-maintained,
    # and neither compiler checks the contract between them. The same check the
    # Engine.Native post-build runs is repeated here as an independent, named step so
    # a verification report says whether the surface matched on this build.
    $interopSurfaceScript = Join-Path -Path $PSScriptRoot -ChildPath "VerifyInteropSurface.ps1"
    if (-not (Test-Path -Path $interopSurfaceScript -PathType Leaf))
    {
        Add-Failure ("The interop surface check script is missing: " + $interopSurfaceScript)
    }
    else
    {
        & powershell -NoProfile -ExecutionPolicy Bypass -File $interopSurfaceScript -RepositoryRoot $repositoryRoot -Quiet
        if ($LASTEXITCODE -ne 0)
        {
            Add-Failure "The native interop exports and the managed P/Invoke declarations do not match (name/arity; see the check output above)."
        }
        else
        {
            Add-Pass "The native interop exports and the managed P/Invoke declarations match in name and arity."
        }
    }

    if ($missingArtifacts.Count -eq 0)
    {
        $script:artifactsResult = "PASS (" + $script:artifactsPresent + "/" + $script:artifactsRequired + " present)"
        Add-Pass ("Every one of the " + $script:artifactsRequired + " required artifacts is staged in " + $runDirectory + ".")
    }
    else
    {
        $script:artifactsResult = "FAILED (" + $missingArtifacts.Count + " of " + $script:artifactsRequired + " missing)"
        Add-Failure ("The run directory is missing " + $missingArtifacts.Count + " required artifact(s): " + ($missingArtifacts -join ", "))
    }

    # -----------------------------------------------------------------------
    # 3. Smoke run
    # -----------------------------------------------------------------------

    if ($SkipRun -or $Configuration -ne "Debug")
    {
        $script:smokeResult = if ($SkipRun) { "SKIPPED (-SkipRun)" } else { "SKIPPED (Launch automation requires Debug)" }
        Write-Section "Smoke run (skipped)"
        Write-Step "The staged artifacts were checked but Launch_Game.exe was not started."
    }
    else
    {
        Write-Section ("Smoke run: Launch_Game.exe (" + $SmokeFrames + " frames, fixed 16.6667 ms clock)")
        $launchExecutablePath = Join-Path -Path $runDirectory -ChildPath "Launch_Game.exe"

        if (-not (Test-Path -Path $launchExecutablePath -PathType Leaf))
        {
            Add-SmokeFailure "The smoke run cannot start: Launch_Game.exe is not staged in the run directory."
        }
        elseif (-not (Test-Path -Path $acceptanceHelpersPath -PathType Leaf))
        {
            Add-SmokeFailure ("The smoke run cannot start: the acceptance helpers " + $acceptanceHelpersPath + " were not found, and the smoke run reuses them so its process/run/log judgement matches the acceptance test.")
        }
        else
        {
            # Reuse the project's acceptance helpers for the two things that must
            # not be reimplemented: starting a GUI-subsystem executable and
            # waiting for it, and judging the engine log.
            . $acceptanceHelpersPath
            Enable-VulkanValidationWhenAvailable -repositoryRoot $repositoryRoot

            $logsBefore = @(Get-ChildItem -LiteralPath $runDirectory -Filter "*.log" -File -ErrorAction SilentlyContinue | ForEach-Object { $_.FullName })

            # The acceptance arguments, reduced to the deterministic part:
            # --silent keeps the window hidden, --frames bounds the run,
            # --fixed-delta-time pins the clock so frame N is always at
            # N * step of engine time, and --no-cursor-lock keeps the smoke run
            # from taking the pointer (RunAcceptance.ps1 does the same).
            $smokeArguments = @(
                "--silent",
                ("--frames=" + $SmokeFrames),
                "--fixed-delta-time=16.6667",
                "--no-cursor-lock"
            )
            Write-Step ("Command: Launch_Game.exe " + ($smokeArguments -join " "))
            Write-Step ("Working directory: " + $runDirectory)

            $smokeStopwatch = [System.Diagnostics.Stopwatch]::StartNew()
            $smokeExitCode = Start-EngineRun -ExecutablePath $launchExecutablePath -Arguments $smokeArguments -WorkingDirectory $runDirectory
            $smokeStopwatch.Stop()
            $script:smokeDuration = $smokeStopwatch.Elapsed

            if ($smokeExitCode -ne 0)
            {
                Add-SmokeFailure ("Launch_Game.exe exited with code " + $smokeExitCode + " after " + (Format-Duration $script:smokeDuration) + ".")
            }
            else
            {
                Add-Pass ("Launch_Game.exe exited with code 0 after " + (Format-Duration $script:smokeDuration) + ".")
            }

            $runLog = Get-LatestRunLog -runDirectory $runDirectory
            if (-not $runLog)
            {
                Add-SmokeFailure "The smoke run wrote no engine log: no *.log file was found in the run directory."
            }
            elseif ($logsBefore -contains $runLog.FullName)
            {
                Add-SmokeFailure ("The smoke run wrote no NEW engine log: the newest log " + $runLog.Name + " already existed before the run.")
            }
            else
            {
                $script:smokeLogName = $runLog.Name
                Add-Pass ("New engine log: " + $runLog.Name)

                if (Assert-EngineLogClean -runLog $runLog -projectName "VerifyVisualStudioBuild")
                {
                    Add-Pass "The engine log contains no [ERROR], [WARNING] or [FATAL] line."
                }
                else
                {
                    Add-SmokeFailure ("The smoke run logged errors or warnings; see " + $runLog.Name + ".")
                }

                $script:smokeProblemCount = @(Select-String -Path $runLog.FullName -Pattern "\[ERROR\]|\[WARNING\]|\[FATAL\]").Count
                Write-Step ("Log scan: " + $script:smokeProblemCount + " problem line(s).")

                $validationEnabled = Select-String -Path $runLog.FullName -Pattern "Vulkan validation layer enabled" -Quiet
                if ($validationEnabled) { Write-Step "Vulkan validation layer: enabled." } else { Write-Step "Vulkan validation layer: not enabled for this configuration." }

                $frameLine = Select-String -Path $runLog.FullName -Pattern "Main loop exited after ([0-9]+) frames" | Select-Object -Last 1
                if ($frameLine)
                {
                    $script:smokeFrameLine = $frameLine.Line.Trim()
                    Write-Step ("Reached: " + $script:smokeFrameLine)
                }
                else
                {
                    Write-Step "The log does not record 'Main loop exited after N frames' (information only)."
                }
            }
        }

        if ($script:smokeFailures.Count -eq 0)
        {
            $script:smokeResult = "PASS (exit 0, new log " + $script:smokeLogName + ", " + $script:smokeProblemCount + " problem line(s), " + (Format-Duration $script:smokeDuration) + ")"
        }
        else
        {
            $script:smokeResult = "FAILED (" + ($script:smokeFailures -join "; ") + ")"
        }
    }
}

Complete-Verification
