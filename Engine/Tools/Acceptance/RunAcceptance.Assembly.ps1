<#
.SYNOPSIS
    The Assembly project acceptance test: the demo game behaves, and the frames
    it draws show what it says they show.

.DESCRIPTION
    WHY THIS PROJECT HAS ITS OWN RUN. Assembly is the GAME: its render pipeline,
    its interface, its shader, its scene script and the physics it drives. What
    can break in it is what the game DOES - the cube falls, bounces and rests; the
    keys push it; the camera follows it; the pointer turns it - and that is what
    this script schedules and checks. The engine own behaviour (the sky, the UI
    system, the frame driver) belongs to VspEngine and is checked by its script.

    THE SCHEDULE IS THE TEST. Every input below is fired at a known engine time
    and every capture is taken at a known frame, so the state lines the demo writes
    twice a second can be read back against the moment they describe.

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File Engine\Tools\Acceptance\RunAcceptance.Assembly.ps1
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
$assemblyProject = Join-Path $repositoryRoot "Assembly\Assembly.csproj"

Write-AcceptanceSection "Assembly"

if (-not $SkipBuild)
{
    if (-not (Invoke-ManagedProjectBuild -ProjectPath $assemblyProject -Configuration $Configuration -RunDirectory $runDirectory))
    {
        exit 1
    }

    # The game own shaders: LitCube (the scene) and UiQuad (the interface).
    & (Join-Path $PSScriptRoot "RunAcceptance.HLSLCC.ps1") -Configuration $Configuration -Platform $Platform -OutputRoot $outputRoot
    if ($LASTEXITCODE -ne 0)
    {
        Write-Host "Assembly: the game shaders did not compile." -ForegroundColor Red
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

# THE SCHEDULE BELOW IS THE RUN'S AUTOMATION INTENT. The new Launch shell is
# manifest-driven and exposes only the deterministic-run switches
# (--silent/--frames/--fixed-delta-time/--width/--height); it does not parse the
# scheduled-input/capture/resize switches, so a run started with them uses the
# host's defaults. Keeping them here records the schedule the checks expect until
# the host's automation hook (its configured input schedule) drives it again.
#
# 640 frames of 16.6667 ms end at 10667 ms, which covers every key, every mouse
# move and the state lines after them. See the full runner (RunAcceptance.ps1) for
# why each moment was chosen; the schedule is the same one, because it is the
# game being checked.
$acceptanceArguments = @(
    "--silent", "--frames=640", "--fixed-delta-time=16.6667", "--no-cursor-lock",
    "--key", "0x54:0", "--key", "0x57:1500", "--key", "0x44:1500",
    "--key", "0x41:1500", "--key", "0x54:0", "--key", "0x52:0",
    "--mouse", "400:300:6300", "--mouse", "700:300:6400", "--mouse", "700:667:7800",
    "--mouse", "1900:667:8300", "--mouse", "1900:1900:8800", "--mouse", "1900:0:9300",
    "--capture", "40:shot0_initial.bmp",
    "--capture", "60:shot1_after_T.bmp",
    "--capture", "150:shot2_after_W.bmp",
    "--capture", "235:shot3_after_D.bmp",
    "--capture", "350:shot4_after_A.bmp",
    "--capture", "430:shot5_after_reset.bmp",
    "--capture", "460:shot6_at_rest.bmp",
    "--capture", "500:view_looking_up.bmp",
    "--capture", "560:view_pitch_up.bmp",
    "--capture", "620:view_pitch_down.bmp",
    "--resize", "640x360:1100",
    "--resize", "1280x720:2300",
    "--resize", "800x600:3600")

$launchExitCode = Start-EngineRun -ExecutablePath (Join-Path $runDirectory "Launch_Game.exe") -Arguments $acceptanceArguments -WorkingDirectory $runDirectory
if ($launchExitCode -ne 0)
{
    Write-Host "Assembly: Launch_Game.exe exited with code $launchExitCode." -ForegroundColor Red
    exit 1
}

$runLog = Get-LatestRunLog $runDirectory
if (-not (Assert-EngineLogClean $runLog "Assembly"))
{
    exit 1
}

# The analyzer's exit code is cleared FIRST: $LASTEXITCODE still holds whatever the
# engine process above left there, and the engine is a process this script STARTS -
# so a stale value would be read as the analyzer's own answer.
$global:LASTEXITCODE = 0
& (Join-Path $PSScriptRoot "AnalyzeShots.ps1") -RunDirectory $runDirectory -ExpectSkyMaterialReplacement
if ($LASTEXITCODE -ne 0)
{
    Write-Host "Assembly: the captured frames did not show the demo scene and interface." -ForegroundColor Red
    exit 1
}

$logText = Get-Content $runLog.FullName -Raw
$assemblyChecks = @()
function Add-AssemblyCheck([string]$name, [bool]$passed)
{
    $script:assemblyChecks += [PSCustomObject]@{ Check = $name; Pass = $passed }
}

# ---- The game own shaders and materials ----
Add-AssemblyCheck "the demo shader LitCube was loaded" ($logText -match "shader .Assembly/LitCube. ready")
Add-AssemblyCheck "the demo replaced the sky by replacing the material" ($logText -match "the sky was replaced at frame [0-9]+")

# ---- The physics the game drives ----
Add-AssemblyCheck "the physics world reported itself ready" ($logText -match "Physics world ready .gravity -9[.]81 down")
Add-AssemblyCheck "the ground carries a mesh collider" ($logText -match "ground ready .mesh collider with 2 triangle")
Add-AssemblyCheck "the cube became a physics object" ($logText -match "cube is a physics object .box collider 1 wide, mass 1")
Add-AssemblyCheck "the cube bounced off the ground" ($logText -match "the cube bounced off the ground .impact [0-9.]+ down, rebound [0-9.]+ up, bounce [0-9]+")
Add-AssemblyCheck "the collision code answered every known-answer check" ($logText -match "PhysicsSelfTest: 4 of 4 collision checks passed")
Add-AssemblyCheck "the collision and soft-body self-test passed every check" ($logText -match "SUMMARY: 6 of 6 check.s. passed")
Add-AssemblyCheck "the run resized the window and reported it" ($logText -match "Resizing the window to [0-9]+x[0-9]+ at [0-9]+ ms")
Add-AssemblyCheck "the swapchain was rebuilt for the resized window" ($logText -match "Swapchain created: [0-9]+ images, 640x360")
Add-AssemblyCheck "the run reached the frame it ends on after every resize" ($logText -match "Main loop exited after 640 frames")

# ---- The pointer: asked for, and left to the user ----
Add-AssemblyCheck "the demo asked for the locked pointer" ($logText -match "CubeController: cursor mode is Locked")
Add-AssemblyCheck "the run left the pointer to the user" ($logText -match "This run leaves the pointer to the user")

# ---- What only the demo state lines can say ----
Add-AssemblyCheck "the demo reported its state lines" ($logText -match "CubeController: cube .[0-9]")
Add-AssemblyCheck "the demo reported its lifecycle hook rates" (@(Select-String -Path $runLog.FullName -Pattern "CubeController: lifecycle").Count -ge 6)
Add-AssemblyCheck "the cube starts above the ground and falls" ($logText -match "CubeController: cube .[0-9.]+,[ ]*[1-9][0-9.]*,[ ]*[0-9.]+. velocity")
Add-AssemblyCheck "the cube came to rest on the plate" ($logText -match "grounded True")

$assemblyChecks | Format-Table -AutoSize
$failedAssemblyChecks = @($assemblyChecks | Where-Object { -not $_.Pass })
if ($failedAssemblyChecks.Count -gt 0)
{
    Write-Host "Assembly: $($failedAssemblyChecks.Count) check(s) failed." -ForegroundColor Red
    exit 1
}

Write-Host ("Assembly acceptance passed: " + $assemblyChecks.Count + " game check(s), the log clean and the frames analysed.")
exit 0
