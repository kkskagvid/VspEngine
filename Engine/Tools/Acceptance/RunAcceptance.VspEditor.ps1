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
    editor AS THE APPLICATION (--editor), which is the only way it opens:

      1. a plain run, which is what registers the scene codec and runs every suite
         that registered itself (VspTests.dll: the YAML layer, the .vmeta
         codec, the .assets scene codec, the project
         operations, the play mode, the editor window and the scene view
         navigation and its transform toolbar), and whose log the suite summaries
         are read from,
      2. the same run driven from the keyboard and with the scene going to disk
         and back: the play controls, the transform toolbar and the scene file
         round trip.

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File Engine\Tools\Acceptance\RunAcceptance.VspEditor.ps1
#>
param(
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
$editorProject = Join-Path $repositoryRoot "Engine\Source\Runtime\Editor\VspEditor.csproj"
$testsProject = Join-Path $repositoryRoot "Engine\Source\Runtime\Tests\VspTests.csproj"
$solutionPath = Join-Path $repositoryRoot "VspEngine.slnx"

Write-AcceptanceSection "VspEditor"

if (-not $SkipBuild)
{
    # The editor, and the TEST ASSEMBLY that carries its suites: the suites live in
    # their own project (Engine/Source/Runtime/Tests) so neither the editor nor the
    # engine is compiled with its own tests.
    if (-not (Invoke-ProjectBuild -ProjectPath $testsProject -SolutionPath $solutionPath -Configuration $Configuration -Platform $Platform -RunDirectory $runDirectory -OutputRoot $outputRoot))
    {
        exit 1
    }

    # The editor own pass, which its Game and Scene views draw through.
    & (Join-Path $PSScriptRoot "RunAcceptance.HLSLCC.ps1") -Configuration $Configuration -Platform $Platform -OutputRoot $outputRoot
    if ($LASTEXITCODE -ne 0)
    {
        Write-Host "VspEditor: the editor shader did not compile." -ForegroundColor Red
        exit 1
    }
}

if (-not (Test-Path (Join-Path $runDirectory "Launch.exe")))
{
    Write-Host "Launch.exe was not found in $runDirectory. Build the solution first." -ForegroundColor Red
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
# 1. The editor AS THE APPLICATION (--editor), driven from the keyboard.
#    THIS is the run the editor SUITES report through: starting the editor is
#    what registers the codecs and runs every suite that registered itself, so
#    the suite summaries below are read out of THIS log.
# ---------------------------------------------------------------------------
$standaloneArguments = @(
    "--silent", "--frames=180", "--fixed-delta-time=16.6667",
    "--editor",
    "--key", "0x74:0", "--key", "0x75:0",
    "--key", "0x27:0", "--key", "0x32:0", "--key", "0x27:0",
    "--key", "0x33:0", "--key", "0x27:0")
# The helper WAITS for the image and returns its exit code, so the run's exit code is
# what this reads; piping it to Out-Null would throw the code away and leave the check
# below comparing nothing.
$standaloneExitCode = Start-EngineRun -ExecutablePath (Join-Path $runDirectory "Launch.exe") -Arguments $standaloneArguments -WorkingDirectory $runDirectory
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

# The suites, each anchored on the summary the SUITE prints. The counts are
# distinct on purpose, so one suite cannot satisfy another suites check, and a
# count that has drifted shows up as a failure rather than passing quietly.
$suiteChecks = @(
    @{ Pattern = "SUMMARY: 12 of 12 check.s. passed"; Description = "the YAML layer suite" },
    @{ Pattern = "SUMMARY: 10 of 10 check.s. passed"; Description = "the editor window suite" },
    @{ Pattern = "SUMMARY: 11 of 11 check.s. passed"; Description = "the project configuration codec suite" },
    @{ Pattern = "SUMMARY: 9 of 9 check.s. passed";  Description = "the .vmeta codec suite" },
    @{ Pattern = "\[PASS\] a scene object.s components survive the round trip"; Description = "the .assets scene codec suite" },
    @{ Pattern = "SUMMARY: 8 of 8 check.s. passed";  Description = "the project operations suite" },
    @{ Pattern = "SUMMARY: 18 of 18 check.s. passed"; Description = "the play mode suite" },
    @{ Pattern = "SUMMARY: 17 of 17 check.s. passed"; Description = "the scene view navigation and transform toolbar suite" },
    @{ Pattern = "SUMMARY: 21 of 21 check.s. passed"; Description = "the editor chrome and view state suite" })
foreach ($suiteCheck in $suiteChecks)
{
    if (-not (Test-LogContains $standaloneLog $suiteCheck.Pattern))
    {
        Add-EditorFailure $suiteCheck.Description
    }
}

$standaloneChecks = @(
    @{ Pattern = "SUMMARY: 13 of 13 check.s. passed"; Description = "the editor engine launch-policy suite" },
    @{ Pattern = "Editor: running as the APPLICATION"; Description = "the editor reporting that it is the application" },
    @{ Pattern = "Editor: hierarchy [1-9][0-9]* object.s. .deepest parent chain 1 level.s.."; Description = "the hierarchy showing a parented scene" },
    @{ Pattern = "Editor viewport renderer: the views draw the scene with the engine's 'SceneView' shader"; Description = "the views rendering with the engine scene shader" },
    @{ Pattern = "scene view picture: yes, game view picture: yes .[1-9][0-9]* view.s. rendered, [1-9][0-9]* draw.s.."; Description = "a picture with at least one draw in it" },
    @{ Pattern = "Editor: the play control was triggered from the keyboard .F5.; the simulation is now playing"; Description = "the play control starting a session from the keyboard" },
    @{ Pattern = "Editor: the play control was triggered from the keyboard .F6.; the session it ended ran [1-9][0-9]* frame.s."; Description = "the play control stopping a session that ran" },
    @{ Pattern = "Editor: the transform toolbar changed the selection's position to .0[.]25,"; Description = "the transform toolbar translating the selection" },
    @{ Pattern = "Editor: the transform toolbar changed the selection's rotation to .21,"; Description = "the transform toolbar rotating the selection" },
    @{ Pattern = "Editor: the transform toolbar changed the selection's scale to .1[.]1,"; Description = "the transform toolbar scaling the selection" })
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
Start-EngineRun -ExecutablePath (Join-Path $runDirectory "Launch.exe") -Arguments @(
    "--silent", "--frames=120", "--fixed-delta-time=16.6667",
    "--editor", "--key", "0x71:0") -WorkingDirectory $runDirectory | Out-Null
$saveLog = Get-LatestRunLog $runDirectory
if (-not (Test-LogContains $saveLog "Editor: saved the scene to the project's default scene"))
{
    Add-EditorFailure "the editor saving the scene to the project default scene"
}

Start-EngineRun -ExecutablePath (Join-Path $runDirectory "Launch.exe") -Arguments @(
    "--silent", "--frames=120", "--fixed-delta-time=16.6667",
    "--editor") -WorkingDirectory $runDirectory | Out-Null
$reloadLog = Get-LatestRunLog $runDirectory

if (-not (Test-LogContains $reloadLog "EditorProject: read the project's default scene .* .[1-9][0-9]* object.s.."))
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
