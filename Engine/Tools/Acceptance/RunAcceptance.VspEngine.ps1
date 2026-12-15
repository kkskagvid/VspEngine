<#
.SYNOPSIS
    The VspEngine project acceptance test: the managed engine draws a frame,
    owns the sky and the interface, and answers for itself.

.DESCRIPTION
    WHY THIS PROJECT HAS ITS OWN RUN. Engine.Managed is the managed runtime assembly: the frame
    driver, the render graph, the UI system, the shader loader and the interop
    bridge. What can break in it is what a FRAME shows and what the ENGINE owns -
    the sky, the interface, the clock, the draw list - so the checks below are
    those and nothing else. The game behaviour (the cube, its physics, the camera
    rig and the keys) belongs to the ASSEMBLY project and is checked by its own
    script.

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File Engine\Tools\Acceptance\RunAcceptance.VspEngine.ps1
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
$engineProject = Join-Path $repositoryRoot "Engine\Source\Runtime\Managed\Engine.Managed\Engine.Managed.csproj"

Write-AcceptanceSection "VspEngine"

if (-not $SkipBuild)
{
    if (-not (Invoke-ManagedProjectBuild -ProjectPath $engineProject -Configuration $Configuration -RunDirectory $runDirectory))
    {
        exit 1
    }

    # The engine owns runtime shaders (the sky, the depth pass, the editor views),
    # and they are compiled into the run directory this script loads them from.
    & (Join-Path $PSScriptRoot "RunAcceptance.HLSLCC.ps1") -Configuration $Configuration -Platform $Platform -SkipBuild:$false -OutputRoot $outputRoot
    if ($LASTEXITCODE -ne 0)
    {
        Write-Host "VspEngine: the engine shaders did not compile." -ForegroundColor Red
        exit 1
    }
}

if (-not (Test-Path (Join-Path $runDirectory "Launch_Game.exe")))
{
    Write-Host "Launch_Game.exe was not found in $runDirectory. Build VspEngine.slnx first." -ForegroundColor Red
    exit 1
}

Enable-VulkanValidationWhenAvailable $repositoryRoot

Get-ChildItem $runDirectory -Filter "shot*.bmp" -ErrorAction SilentlyContinue | Remove-Item -Force

# The demo is what DRAWS the engine: it installs a pipeline, publishes a JSON
# layout and a code canvas, and reports what the engine did with them. The
# scheduled keys and captures are the demo OWN, so they are not scheduled here:
# this run needs frames, not input.
#
# THE RUN IS THE MANIFEST'S NOW: Launch_Game.exe reads game.manifest from its own
# directory (the old --assembly/--editor launch switches are gone). The
# frame/capture schedule below is the run's automation intent; the new Launch
# shell does not parse those switches, so the run uses the host's defaults until
# the automation hook drives them again.
$engineRunArguments = @(
    "--silent", "--frames=120", "--fixed-delta-time=16.6667", "--no-cursor-lock",
    "--capture", "40:shot0_initial.bmp",
    "--capture", "100:shot1_later.bmp")

$launchExitCode = Start-EngineRun -ExecutablePath (Join-Path $runDirectory "Launch_Game.exe") -Arguments $engineRunArguments -WorkingDirectory $runDirectory
if ($launchExitCode -ne 0)
{
    Write-Host "VspEngine: Launch_Game.exe exited with code $launchExitCode." -ForegroundColor Red
    exit 1
}

$runLog = Get-LatestRunLog $runDirectory
if (-not (Assert-EngineLogClean $runLog "VspEngine"))
{
    exit 1
}

# The checks, each one naming behaviour the ENGINE owns.
$engineChecks = @()
function Add-EngineCheck([string]$name, [bool]$passed)
{
    $script:engineChecks += [PSCustomObject]@{ Check = $name; Pass = $passed }
}

Add-EngineCheck "the engine frame ran to its budget" (Test-LogContains $runLog "Main loop exited after 120 frames")
Add-EngineCheck "the engine clock ran on the requested fixed step" (Test-LogContains $runLog "Frame clock: fixed step")
Add-EngineCheck "the engine loaded the shader the sky is painted with" (Test-LogContains $runLog "Loaded shader .Vsp/Skybox.")
Add-EngineCheck "the engine sky was ready to paint" (Test-LogContains $runLog "SkyboxRenderer: the engine.s sky is ready")
Add-EngineCheck "the interface shader the engine draws with was loaded" (Test-LogContains $runLog "UiRenderer: shader .Assembly/UiQuad. ready")
Add-EngineCheck "the engine loaded the demo's YAML UI layout itself" (Test-LogContains $runLog "UiSystem: the layout .[^']*DemoHud[.]yaml. is loaded")
Add-EngineCheck "the layout was read from the project's YAML document, not the old JSON one" (
    (Test-LogContains $runLog "UiSystem: the layout .[^']*DemoHud[.]yaml. is loaded") -and
    -not (Test-LogContains $runLog "UiSystem: the layout .[^']*DemoHud[.]json. is loaded"))
Add-EngineCheck "the frame was assembled by the render graph" (Test-LogContains $runLog "RenderGraph")
Add-EngineCheck "the localisation catalog was read by the engine" (Test-LogContains $runLog "locale .[^.]+. with [1-9][0-9]* translation")
Add-EngineCheck "the resource self-test passed every check" (Test-LogContains $runLog "SUMMARY: 6 of 6 check.s. passed")
Add-EngineCheck "the immediate-mode UI layer passed its self-test" (Test-LogContains $runLog "SUMMARY: 43 of 43 check.s. passed")
# The editor suites are NOT asserted here: they are registered by VspTests and run
# when the editor starts, and this run does not open the editor - that is the
# VspEditor script's job. Asserting them here would assert a suite this run never
# runs.
Add-EngineCheck "the offscreen rendering self-test passed every check" (Test-LogContains $runLog "SUMMARY: 44 of 44 check.s. passed")
# MULTIVIEW is device work too, and its failure mode is a validation error rather
# than a wrong picture. It is anchored on its own LINES rather than on a check
# COUNT, because a count is shared with other suites: what has to be true is that a
# frame really recorded a pass into a multiview target - the step that makes the
# device execute one - and that the views it filled really carry their OWN content,
# which is what the per-view readback answers.
Add-EngineCheck "the multiview rendering self-test recorded a multiview pass" (
    Test-LogContains $runLog "\[PASS\] a frame can record a pass into the multiview target")
Add-EngineCheck "the multiview self-test read every view back and saw its own value" (
    (Test-LogContains $runLog "\[PASS\] every view of the multiview target was filled with its own value") -and
    (Test-LogContains $runLog "\[PASS\] the view index reached the probe shader"))
Add-EngineCheck "the bindless-capacity self-test answered every branch" (
    (Test-LogContains $runLog "\[PASS\] a device that holds 8192 slot\(s\) is allocated 8192") -and
    (Test-LogContains $runLog "\[PASS\] a device that cannot hold 4096 slot\(s\) is refused rather than under-sized"))

$engineChecks | Format-Table -AutoSize
$failedEngineChecks = @($engineChecks | Where-Object { -not $_.Pass })
if ($failedEngineChecks.Count -gt 0)
{
    Write-Host "VspEngine: $($failedEngineChecks.Count) check(s) failed." -ForegroundColor Red
    exit 1
}

# The pixels: the sky the engine paints, the cube on screen and the interface the
# engine draws on top of the scene. The analyzer is what says whether a frame
# shows them, and it is the same analyzer the full run uses.
# The analyzer's exit code is cleared FIRST: $LASTEXITCODE still holds whatever the
# engine process above left there, and the engine is a process this script STARTS -
# so a stale value would be read as the analyzer's own answer.
# The sky-material swap is a DEMO behaviour this run does not schedule, so the
# analyzer is told not to assert on it here; the Assembly run performs it and does.
$global:LASTEXITCODE = 0
& (Join-Path $PSScriptRoot "AnalyzeShots.ps1") -RunDirectory $runDirectory
if ($LASTEXITCODE -ne 0)
{
    Write-Host "VspEngine: the captured frames did not show what the engine draws." -ForegroundColor Red
    exit 1
}

Write-Host ("VspEngine acceptance passed: " + $engineChecks.Count + " engine check(s), the log clean and the frames analysed.")
exit 0
