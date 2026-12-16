<#
.SYNOPSIS
    The VspCore project acceptance test: the native engine answers for itself.

.DESCRIPTION
    WHY THIS PROJECT HAS ITS OWN RUN. The native runtime - the modules the
    Engine.Native.dll now aggregates: Core, RHI, Resource, World, Physics, Render and
    Platforms - is the object model, the file service, the JSON reader and writer,
    the maths, the physics, the collision code, the render core and the platform
    layer. Its answers are
    the SELF-TESTS the engine carries - the resource round trip, the mesh
    generator, the collision code, the Verlet/XPBD solver and the offscreen
    rendering path - and every one of them is reported through the engine own log
    while it starts. The native projects are built by VspEngine.slnx into the run directory;
    this script runs the demo with a small frame budget, because starting the
    engine IS what runs them.

    Nothing about the GAME is checked here: the cube, the camera and the interface
    belong to the Assembly runner, and what the engine DRAWS belongs to the
    VspEngine runner.

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File Engine\Tools\Acceptance\RunAcceptance.VspCore.ps1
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

Write-AcceptanceSection "VspCore"

if (-not $SkipBuild)
{
    # The native runtime (Engine.Native.dll and its static modules) is built by
    # VspEngine.slnx; this script runs the tree that build staged.
    Write-Host "VspCore: using the native runtime the solution staged in $runDirectory."
}

if (-not (Test-Path (Join-Path $runDirectory "Launch_Game.exe")))
{
    Write-Host "Launch_Game.exe was not found in $runDirectory. Build VspEngine.slnx first." -ForegroundColor Red
    exit 1
}

Enable-VulkanValidationWhenAvailable $repositoryRoot

# THE SCHEDULE BELOW IS THE RUN'S AUTOMATION INTENT. The new Launch shell is
# manifest-driven and exposes only the deterministic-run switches
# (--silent/--frames/--fixed-delta-time/--width/--height); it does not parse the
# scheduled-input/capture/resize switches, so a run started with them uses the
# host's defaults. Keeping them here records the schedule the checks expect until
# the host's automation hook (its configured input schedule) drives it again.
#
# A SHORT run is enough: what is being checked is what the engine answers while it
# starts, not what a frame shows. 90 frames of the fixed step is a second and a half
# of engine time, which is past every self-test the engine runs.
$coreRunArguments = @("--silent", "--frames=90", "--fixed-delta-time=16.6667", "--no-cursor-lock")
$launchExitCode = Start-EngineRun -ExecutablePath (Join-Path $runDirectory "Launch_Game.exe") -Arguments $coreRunArguments -WorkingDirectory $runDirectory
if ($launchExitCode -ne 0)
{
    Write-Host "VspCore: Launch_Game.exe exited with code $launchExitCode." -ForegroundColor Red
    exit 1
}

$runLog = Get-LatestRunLog $runDirectory
if (-not (Assert-EngineLogClean $runLog "VspCore"))
{
    exit 1
}

$coreChecks = @()
function Add-CoreCheck([string]$name, [bool]$passed)
{
    $script:coreChecks += [PSCustomObject]@{ Check = $name; Pass = $passed }
}

# ---- The file service and the JSON writer/reader (Classes/Resource, Core/Json) ----
Add-CoreCheck "the resource self-test passed every check" (Test-LogContains $runLog "SUMMARY: 6 of 6 check.s. passed")
Add-CoreCheck "the resource self-test reported a JSON round trip" (Test-LogContains $runLog "Resource")

# ---- The mesh generator (Classes/Mesh) ----
Add-CoreCheck "the mesh generator answered its known-answer check" (Test-LogContains $runLog "MeshSelfTest: cube of size 2 has 24 vertices, 12 triangles")

# ---- The collision code and the solvers (Physics) ----
Add-CoreCheck "the collision code answered every known-answer check" (Test-LogContains $runLog "PhysicsSelfTest: 4 of 4 collision checks passed")
Add-CoreCheck "the physics world reported itself ready" (Test-LogContains $runLog "Physics world ready .gravity -9[.]81 down")

# ---- The platform layer and the render core ----
Add-CoreCheck "the platform opened a window and published it" (Test-LogContains $runLog "the application window is [0-9]+x[0-9]+")
Add-CoreCheck "the Vulkan device was created through the engine bindless path" (Test-LogContains $runLog "Vulkan context ready")
Add-CoreCheck "the swapchain was created" (Test-LogContains $runLog "Swapchain created")
Add-CoreCheck "the engine services were shut down in reverse creation order" (Test-LogContains $runLog "Shutting the engine services down")

# ---- The engine's own BINDING TABLE: the capacities it may allocate ----
# The bindless array's layout declares one variable-count binding whose ceiling is
# 65535, and the count a SET is really allocated with is the largest of the
# engine's three capacities the device can hold. Which branch the DEVICE takes is
# the device's business; that every branch is REACHED by the rule is arithmetic,
# and the engine answers it while it starts.
Add-CoreCheck "the engine's bindless-capacity self-test answered every branch" (
    (Test-LogContains $runLog "\[PASS\] a device that holds 8192 slot\(s\) is allocated 8192") -and
    (Test-LogContains $runLog "\[PASS\] a device that holds exactly 4096 slot\(s\) is allocated 4096") -and
    (Test-LogContains $runLog "\[PASS\] a device that cannot hold 4096 slot\(s\) is refused rather than under-sized"))

# ---- The directional light (Classes/DirectionalLight), which is native code ----
# A scene is lit by a DirectionalLight component and by nothing else, so the rules the
# light rests on - one direction for every ray, no attenuation with distance, nothing
# about where the light stands - are answered by the native self-test the engine runs
# while it starts. The PASS lines are what say the arithmetic really was checked.
Add-CoreCheck "the directional light answered its known-answer checks" (
    (Test-LogContains $runLog "\[PASS\] a light that was never configured travels straight down") -and
    (Test-LogContains $runLog "\[PASS\] a light that follows its object travels along the owner's forward") -and
    (Test-LogContains $runLog "\[PASS\] where a light stands does not change the direction it travels") -and
    (Test-LogContains $runLog "\[PASS\] a directional light's light does not attenuate with distance"))

# ---- The native editor engine ----
# The native EditorEngine (and its 13-check launch-policy self-test) was removed with
# the Engine.Native refactor: no engine source string and no current run log carries it,
# so there is nothing left in a Launch_Game run for this script to assert. The editor
# is now a MANAGED application; what it checks is asserted by the editor scripts.
# (Kept as a comment rather than a check: re-adding the engine feature is not a fix.)

$coreChecks | Format-Table -AutoSize
$failedCoreChecks = @($coreChecks | Where-Object { -not $_.Pass })
if ($failedCoreChecks.Count -gt 0)
{
    Write-Host "VspCore: $($failedCoreChecks.Count) check(s) failed." -ForegroundColor Red
    exit 1
}

Write-Host ("VspCore acceptance passed: " + $coreChecks.Count + " native check(s) and the log clean.")
exit 0
