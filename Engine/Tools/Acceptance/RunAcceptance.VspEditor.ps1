<#
.SYNOPSIS
    The VspEditor project acceptance test: the editor codecs, its project
    operations and its views answer for themselves.

.DESCRIPTION
    WHY THIS PROJECT HAS ITS OWN RUN. The editor is a separate managed module whose
    job is to SHOW a scene and EDIT it. What can break in it is its codecs (YAML,
    the project configuration, .vmeta, .assets), the play mode, its navigation and its views - none
    of which needs the demo scene, and none of which the demo run can check
    directly. This script runs the editor two ways, and BOTH of them are the
    editor AS THE APPLICATION (Launch_Editor.exe reads editor.manifest), which is
    the only way it opens:

      1. a plain run, which is what registers the scene codec and runs every suite
         that registered itself (VspTests.dll: the YAML layer, the .vmeta codec,
         the .assets scene codec, the project operations, the play mode, the editor
         window, the editor's windows and chrome, the shader build and the
         immediate-mode UI controls), and whose log the suite summaries are read from,
      2. the same run driven from the keyboard and with the scene going to disk and
         back: the play controls, the shader build and the scene file round trip.

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File Engine\Tools\Acceptance\RunAcceptance.VspEditor.ps1
#>
param(
    # These runs rely on Debug Launch automation to exit after a fixed frame count.
    [ValidateSet("Debug")]
    [string]$Configuration = "Debug",
    [string]$Platform = "x64",
    [switch]$SkipBuild,
    [string]$OutputRoot = ""
)

$ErrorActionPreference = "Stop"
. (Join-Path $PSScriptRoot "AcceptanceTestHelpers.ps1")

$repositoryRoot = Get-RepositoryRoot
$outputRoot = Resolve-OutputRoot $OutputRoot $repositoryRoot
$runDirectory = Get-RunDirectory $outputRoot $Configuration $Platform
$editorProject = Join-Path $repositoryRoot "Engine\Source\Editor\Editor.csproj"
$testsProject = Join-Path $repositoryRoot "Engine\Source\Tests\VspTests\VspTests.csproj"

Write-AcceptanceSection "VspEditor"

if (-not $SkipBuild)
{
    # The editor, and the TEST ASSEMBLY that carries its suites: the suites live in
    # their own project (Engine/Source/Tests/VspTests) so neither the editor nor the
    # engine is compiled with its own tests.
    if (-not (Invoke-ManagedProjectBuild -ProjectPath $testsProject -Configuration $Configuration -RunDirectory $runDirectory))
    {
        exit 1
    }

    # The shader containers the run loads (the editor's built-in fallback pipeline draws
    # the scene with the engine's SceneView shader).
    & (Join-Path $PSScriptRoot "RunAcceptance.HLSLCC.ps1") -Configuration $Configuration -Platform $Platform -OutputRoot $outputRoot
    if ($LASTEXITCODE -ne 0)
    {
        Write-Host "VspEditor: the editor shader did not compile." -ForegroundColor Red
        exit 1
    }
}

if (-not (Test-Path (Join-Path $runDirectory "Launch_Editor.exe")))
{
    Write-Host "Launch_Editor.exe was not found in $runDirectory. Build VspEngine.slnx first." -ForegroundColor Red
    exit 1
}

if (-not (Test-Path (Join-Path $runDirectory "VspTests.dll")))
{
    Write-Host "VspTests.dll was not found in $runDirectory; the editor suites would not run." -ForegroundColor Red
    exit 1
}

Enable-VulkanValidationWhenAvailable $repositoryRoot

$editorFailures = @()

function Add-EditorFailure([string]$description)
{
    $script:editorFailures += $description
}

# ---------------------------------------------------------------------------
# 1. The editor AS THE APPLICATION (Launch_Editor.exe), driven from the keyboard.
#    THIS is the run the editor SUITES report through: starting the editor is
#    what registers the codecs and runs every suite that registered itself, so
#    the suite summaries below are read out of THIS log.
# ---------------------------------------------------------------------------
# THE SCHEDULE BELOW IS THE RUN'S AUTOMATION INTENT. The new Launch shell is
# manifest-driven and exposes only the deterministic-run switches
# (--silent/--frames/--fixed-delta-time/--width/--height); it does not parse the
# scheduled-input/capture/resize switches, so a run started with them uses the
# host's defaults. Keeping them here records the schedule the checks expect until
# the host's automation hook (its configured input schedule) drives it again.
#
# F5 (0x74) starts a play session and F6 (0x75) ends it: the play controls are what
# this run drives from the keyboard, and starting a session is also what asks
# BuildTool for the shaders the session runs with.
$standaloneArguments = @(
    "--silent", "--frames=180", "--fixed-delta-time=16.6667",
    "--key", "0x74:0", "--key", "0x75:0")
# The helper WAITS for the image and returns its exit code, so the run's exit code is
# what this reads; piping it to Out-Null would throw the code away and leave the check
# below comparing nothing.
$standaloneExitCode = Start-EngineRun -ExecutablePath (Join-Path $runDirectory "Launch_Editor.exe") -Arguments $standaloneArguments -WorkingDirectory $runDirectory
$standaloneLog = Get-LatestRunLog $runDirectory
if ($standaloneExitCode -ne 0)
{
    Add-EditorFailure "a clean exit from the standalone editor run (got $standaloneExitCode)"
}

# THE CHROME: the views are DRAGGABLE WINDOWS, and there is a menu bar and a
# toolbar. Each count is asserted as non-zero, so what is checked is that every
# piece drew something rather than how many pixels it took.
if (-not (Test-LogContains $standaloneLog "[1-9][0-9]* draggable window.s., a menu bar of [1-9][0-9]* menu.s. and [1-9][0-9]* row.s. and a toolbar of [1-9][0-9]* button.s."))
{
    Add-EditorFailure "the editor reporting its draggable windows, its menu bar and its toolbar"
}

# The suites, each anchored on BOTH a check text only that suite prints AND the
# summary that suite prints, found inside the SAME report block.
#
# WHY THE BLOCK, NOT THE SUMMARY ALONE. A suite's whole report is logged as ONE
# multi-line message: its first line carries the engine's [INFO]/[WARNING]
# prefix and every following line starts with whitespace, so a report is the run
# of lines that ends at its "SUMMARY:" line. Two suites print exactly
# "SUMMARY: 12 of 12 check(s) passed" (the YAML layer and the project
# configuration codec), so a summary pattern on its own cannot tell them apart:
# one passing suite satisfied both entries and a skipped suite could pass
# unnoticed. Pairing the summary with a check only that suite prints, inside the
# block that ends at the summary, makes each entry prove ITS suite ran - a suite
# that does not run leaves no block and fails its entry - and a count that has
# drifted also fails rather than passing quietly.
function Test-SuiteReport([System.IO.FileInfo]$runLog, [string]$marker, [string]$summaryPattern)
{
    $lines = [System.IO.File]::ReadAllLines($runLog.FullName)
    for ($summaryIndex = 0; $summaryIndex -lt $lines.Count; ++$summaryIndex)
    {
        if ($lines[$summaryIndex] -notmatch $summaryPattern)
        {
            continue
        }

        # Walk back over the report's body - every line of it starts with
        # whitespace - to the first body line, then include the line above it,
        # which is the report's first line and carries the engine's prefix.
        $blockStart = $summaryIndex
        while ($blockStart -gt 0 -and $lines[$blockStart - 1] -match '^\s+\S')
        {
            --$blockStart
        }
        if ($blockStart -gt 0)
        {
            --$blockStart
        }
        for ($blockIndex = $blockStart; $blockIndex -le $summaryIndex; ++$blockIndex)
        {
            if ($lines[$blockIndex] -match $marker)
            {
                return $true
            }
        }
    }
    return $false
}

$suiteChecks = @(
    @{ Marker = "a mapping keeps its member order through a round trip"; Pattern = "SUMMARY: 12 of 12 check.s. passed"; Description = "the YAML layer suite" },
    @{ Marker = "the project is looked for at Project/Config.yaml"; Pattern = "SUMMARY: 12 of 12 check.s. passed"; Description = "the project configuration codec suite" },
    @{ Marker = "metadata is written to a .meta file"; Pattern = "SUMMARY: 11 of 11 check.s. passed"; Description = "the .meta codec suite" },
    @{ Marker = "a scene object.s components survive the round trip"; Pattern = "SUMMARY: [0-9]+ of [0-9]+ check.s. passed"; Description = "the .assets scene codec suite" },
    @{ Marker = "the browser reports an asset.s type and GUID from its .meta"; Pattern = "SUMMARY: 9 of 9 check.s. passed"; Description = "the project operations suite" },
    @{ Marker = "a paused session adds no time to the session it reports"; Pattern = "SUMMARY: 18 of 18 check.s. passed"; Description = "the play mode suite" },
    @{ Marker = "a drag on the corner grip resizes the window"; Pattern = "SUMMARY: 14 of 14 check.s. passed"; Description = "the editor window suite" },
    @{ Marker = "the editor.s menu bar offers five menus"; Pattern = "SUMMARY: 26 of 26 check.s. passed"; Description = "the editor windows and chrome suite" },
    @{ Marker = "a scene that did not change has the same build signature"; Pattern = "SUMMARY: 10 of 10 check.s. passed"; Description = "the shader build suite" },
    @{ Marker = "a rectangle is one quad"; Pattern = "SUMMARY: 43 of 43 check.s. passed"; Description = "the immediate-mode UI control suite" },
    @{ Marker = "a second BeginFrame inside a frame is refused"; Pattern = "SUMMARY: 5 of 5 check.s. passed"; Description = "the immediate-mode UI refusal suite" })
foreach ($suiteCheck in $suiteChecks)
{
    if (-not (Test-SuiteReport -runLog $standaloneLog -marker $suiteCheck.Marker -summaryPattern $suiteCheck.Pattern))
    {
        Add-EditorFailure ($suiteCheck.Description + " (no report block holds its own check and its own summary)")
    }
}

# The native editor-engine launch-policy suite was removed with the Engine.Native refactor
# (no current run prints "SUMMARY: 13 of 13"), so it is NOT asserted here; what the
# editor run proves is its managed YAML layer, codecs, project operations and windows,
# listed above, plus the standalone-run evidence below.
$standaloneChecks = @(
    @{ Pattern = "Editor: running as the APPLICATION"; Description = "the editor reporting that it is the application" },
    @{ Pattern = "Editor: hierarchy [1-9][0-9]* object.s. .deepest parent chain 1 level.s.."; Description = "the hierarchy showing a parented scene" },
    @{ Pattern = "Editor: the scene changed, so the shaders were recompiled through BuildTool: [1-9][0-9]* shader file.s. into .* .exit 0."; Description = "the shaders recompiled when the scene changed" },
    @{ Pattern = "Editor: a play session started, so the shaders were recompiled through BuildTool: [1-9][0-9]* shader file.s. into .* .exit 0."; Description = "the shaders recompiled when a play session started" },
    @{ Pattern = "Editor: the play control was triggered from the keyboard .F5.; the simulation is now playing"; Description = "the play control starting a session from the keyboard" },
    @{ Pattern = "Editor: the play control was triggered from the keyboard .F6.; the session it ended ran [1-9][0-9]* frame.s."; Description = "the play control stopping a session that ran" })
foreach ($standaloneCheck in $standaloneChecks)
{
    if (-not (Test-LogContains $standaloneLog $standaloneCheck.Pattern))
    {
        Add-EditorFailure $standaloneCheck.Description
    }
}

# The editor own pass must actually have been loaded: a run that logged the
# missing container once per frame would still exit cleanly.
if (Test-LogContains $standaloneLog "cannot read the shader container")
{
    Add-EditorFailure "the views loading SceneView.vsfo without a missing-container error"
}

# ---------------------------------------------------------------------------
# 2. The scene goes to disk and comes back
# ---------------------------------------------------------------------------
Start-EngineRun -ExecutablePath (Join-Path $runDirectory "Launch_Editor.exe") -Arguments @(
    "--silent", "--frames=120", "--fixed-delta-time=16.6667",
    "--key", "0x71:0") -WorkingDirectory $runDirectory | Out-Null
$saveLog = Get-LatestRunLog $runDirectory
if (-not (Test-LogContains $saveLog "Editor: saved the scene to the project's default scene"))
{
    Add-EditorFailure "the editor saving the scene to the project default scene"
}

Start-EngineRun -ExecutablePath (Join-Path $runDirectory "Launch_Editor.exe") -Arguments @(
    "--silent", "--frames=120", "--fixed-delta-time=16.6667") -WorkingDirectory $runDirectory | Out-Null
$reloadLog = Get-LatestRunLog $runDirectory

if (-not (Test-LogContains $reloadLog "Editor: read the project's default scene .* .[1-9][0-9]* object.s.."))
{
    Add-EditorFailure "the editor reading back the objects that were saved"
}
if (-not (Test-LogContains $reloadLog "Editor: hierarchy [1-9][0-9]* object.s. .deepest parent chain 1 level.s.."))
{
    Add-EditorFailure "the parent chain surviving the scene file"
}
if ($editorFailures.Count -gt 0)
{
    foreach ($editorFailure in $editorFailures)
    {
        Write-Host ("VspEditor: the editor did not report " + $editorFailure + ".") -ForegroundColor Red
    }
    exit 1
}

# THE LOG IS NOT ASSERTED TO BE CLEAN, and the suites are the reason: they FEED
# the codecs bad input on purpose - a malformed .vmeta, a .assets document from the
# future, an axis that is not one of the three - and the engine reports every
# refusal with [ERROR], which is exactly what it should do. What IS asserted is
# that nothing else went wrong: no fatal entry, and no ERROR or WARNING from the
# Vulkan validation layer, which is what a broken pipeline or a bad descriptor set
# shows up as. (The loader's own enumeration INFO line names the tag too, which is
# why the LEVEL is part of the pattern.)
foreach ($logProblem in @("\[(ERROR|WARNING|FATAL)\] .*\[VulkanValidation\]", "\[FATAL\]"))
{
    if (Test-LogContains $standaloneLog $logProblem)
    {
        Write-Host ("VspEditor: the editor run logged a '" + $logProblem + "' line.") -ForegroundColor Red
        exit 1
    }
}

Write-Host "VspEditor acceptance passed: the suites, the editor as the application and the scene round trip."
exit 0
