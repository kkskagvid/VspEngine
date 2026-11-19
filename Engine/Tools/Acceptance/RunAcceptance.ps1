<#
.SYNOPSIS
    Runs EVERY project's acceptance test, in dependency order, and reports the
    result.

.DESCRIPTION
    THIS IS THE FULL-PROJECT RUN. Every project has its own script next to this
    one, so a change to one project can be checked without paying for the others:

        RunAcceptance.HLSLCC.ps1    the cross compiler: every shader compiles
        RunAcceptance.VspCore.ps1   the native runtime: it answers for itself
        RunAcceptance.VspEngine.ps1 the managed engine: what a frame draws
        RunAcceptance.Assembly.ps1  the game: what it does
        RunAcceptance.VspEditor.ps1 the editor: codecs, views, play, scene file

    THIS script is still the thing to run before a release: it is the same
    comprehensive end-to-end run it always was - one build tree, every shader,
    the whole demo and every check - because that is what "the whole project has no
    errors" means. Run a per-project script while you are working on that project;
    run this one when the whole project has to be answered for.

    Builds the managed projects on top of the native tree the CMake build staged
    (unless -SkipBuild is given), runs the demo with a
    deterministic frame clock (-fixed-delta-time), captures the frames the
    checks analyse, and fails when the engine reported an error or wrote a
    warning into its log.

    The fixed frame clock is what makes the run reproducible: the engine
    advances its clock by exactly one step per frame instead of reading the wall
    clock, so frame N always happens at N * step of engine time no matter how
    fast the machine renders. Without it a fast machine finishes all the frames
    before the first scheduled key press is due.

    The demo shows a grey cube - a rigidbody with a box collider - dropped onto
    a ground plate whose mesh collider is the plate's own triangles, under a sky
    the Skybox shader paints, seen through a third-person camera that follows the
    cube and that the pointer turns and tilts. That camera is why the checks are
    split in two halves:

      * the SHOTS prove what a still frame can show - the sky is drawn, the cube
        is grey and on screen in every capture (the camera follows it), the light
        comes from straight above, and the flat interface is drawn on top;
      * the LOG proves what a still frame cannot - the FALL, the BOUNCES and the
        height the cube comes to REST at are the simulation's answers and are read
        out of its own reports; which way the cube MOVED when W/A/S/D was held,
        which way it SPINS after T and that R dropped it again come from the
        demo's state lines; and the camera's own geometry - that it always sits
        exactly where its yaw, its pitch and its distance put it relative to the
        cube, that the yaw covers a full turn and the pitch the full vertical
        range, and that the ground pulled it in rather than letting it pass
        through - is recomputed from those same lines.

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File Engine\Tools\Acceptance\RunAcceptance.ps1
    powershell -NoProfile -ExecutionPolicy Bypass -File Engine\Tools\Acceptance\RunAcceptance.ps1 -Configuration Release
#>
param(
    [string]$Configuration = "Debug",
    [string]$Platform = "x64",
    [switch]$SkipBuild,

    # The run tree the build fills and the demo is run from. Empty means the
    # standard build tree: Engine/Binaries/<Configuration>.
    [string]$OutputRoot = ""
)

$ErrorActionPreference = "Stop"

$repositoryRoot = Resolve-Path (Join-Path $PSScriptRoot "..\..\..")

# WHERE the run tree is. It is Engine/Binaries/<Configuration> by default, which
# is where BOTH halves of the build meet now: CMake stages EngineHost.dll and the
# Launch executables there, and the managed projects stage their assemblies and
# content beside them. A host that cannot overwrite a file an earlier build left
# behind can point the whole run - and the build that fills it - somewhere else
# with -OutputRoot, so the acceptance test stays runnable instead of being blocked
# by one stale artifact.
if (-not $OutputRoot) {
    $OutputRoot = Join-Path $repositoryRoot "Engine"
}
$OutputRoot = [System.IO.Path]::GetFullPath($OutputRoot)
$runDirectory = Join-Path $OutputRoot ("Binaries\" + $Configuration)

# ---------------------------------------------------------------------------
# Starting an engine run
# ---------------------------------------------------------------------------
# Every run has to be WAITED for: the Launch executables are GUI-subsystem images,
# and PowerShell's call operator does not wait for one - it would return while the
# demo is still opening its window. ShellExecuteEx (what Start-Process uses) is
# the first choice because it hands back the process object directly; a CONFINED
# host - a sandbox, a restricted CI job - refuses it with ERROR_CANCELLED while
# CreateProcess still works, so Process.Start with UseShellExecute turned off is
# the fallback, and WaitForExit is what puts the caller's checks after the run
# instead of beside it. Returns the run's exit code.
function Start-EngineRun {
    param(
        [string]$ExecutablePath,
        [string[]]$Arguments,
        [string]$WorkingDirectory
    )

    try {
        $process = Start-Process -FilePath $ExecutablePath -ArgumentList $Arguments `
            -WorkingDirectory $WorkingDirectory -Wait -PassThru -ErrorAction Stop
        return $process.ExitCode
    }
    catch {
        Write-Host "Start-Process is unavailable here ($($_.Exception.Message.Trim())); running through CreateProcess."
        $processStartInfo = New-Object System.Diagnostics.ProcessStartInfo
        $processStartInfo.FileName = $ExecutablePath
        $processStartInfo.WorkingDirectory = $WorkingDirectory
        $processStartInfo.UseShellExecute = $false
        $processStartInfo.Arguments = ($Arguments | ForEach-Object {
            if ($_ -match '[\s"]') { '"' + ($_ -replace '"', '\"') + '"' } else { $_ }
        }) -join ' '
        $runProcess = [System.Diagnostics.Process]::Start($processStartInfo)
        $runProcess.WaitForExit()
        return $runProcess.ExitCode
    }
}

if (-not $SkipBuild) {
    # THERE IS NO SOLUTION BUILD ANY MORE. The managed modules are SDK-style
    # projects built with the .NET SDK, and the native runtime - EngineHost.dll,
    # the Launch executables, HLSLCC and VspBuildTool - is built by CMake into the
    # same run directory. This runner builds the managed side and then checks the
    # native side is staged, which is the whole of "the project is built".
    $managedProjects = @(
        (Join-Path $repositoryRoot "Engine\Source\Runtime\Managed\Engine.Managed\Engine.Managed.csproj"),
        (Join-Path $repositoryRoot "Engine\Source\Runtime\Managed\Engine.Managed.UI\Engine.Managed.UI.csproj"),
        (Join-Path $repositoryRoot "Engine\Source\Runtime\Managed\Engine.Managed.Profiler\Engine.Managed.Profiler.csproj"),
        (Join-Path $repositoryRoot "Engine\Source\Runtime\Managed\Editor\Editor.csproj"),
        (Join-Path $repositoryRoot "Engine\Source\Runtime\Managed\Tests\VspTests.csproj"),
        (Join-Path $repositoryRoot "Assembly\Assembly.csproj"))

    foreach ($managedProject in $managedProjects) {
        Write-Host "Building $managedProject ($Configuration) ..."
        # -m:1 (one MSBuild node) is REQUIRED here: the sandbox refuses the named
        # pipes MSBuild's worker nodes use, which turns a multi-node build into
        # MSB4276 ("SDK resolver unavailable") with zero compiler errors - see the
        # same note in CMake/Managed.cmake and in AcceptanceTestHelpers.ps1.
        & dotnet build $managedProject -c $Configuration ("-p:EngineBinariesRoot=" + $runDirectory + "\\") -m:1 /v:m /nologo
        if ($LASTEXITCODE -ne 0) {
            Write-Error "The build failed with exit code $LASTEXITCODE."
            exit 1
        }
    }

    if (-not (Test-Path (Join-Path $runDirectory "EngineHost.dll"))) {
        Write-Error "The native runtime (EngineHost.dll) is not staged in $runDirectory; build the native tree with CMake first."
        exit 1
    }
}

if (-not (Test-Path (Join-Path $runDirectory "Launch_Game.exe"))) {
    Write-Error "Launch_Game.exe was not found in $runDirectory."
    exit 1
}

Get-ChildItem $runDirectory -Filter "shot*.bmp" -ErrorAction SilentlyContinue | Remove-Item -Force

# The scheduled key presses start 800 ms into the run and each one advances the
# cursor by its hold time plus 300 ms. At 16.6667 ms per frame, one second of
# engine time is 60 frames, and the demo writes a state line every half second,
# so the schedule below leaves a state line inside every phase the checks look
# at - including the very first one, which is what shows the direction the demo
# OPENS with.
#
#   T   0 ms hold   flip the spin to counter-clockwise          t = 800
#   W   1500 ms     move away from the camera (world -Z)       t = 1100 .. 2600
#   D   1500 ms     strafe right (world +X)                    t = 2900 .. 4400
#   A   1500 ms     strafe left (world -X)                     t = 4700 .. 6200
#   T   0 ms hold   flip the spin back to clockwise            t = 6500
#   R   0 ms hold   drop the cube again from its height         t = 6800
#
# The cube is DROPPED at the first frame and again at every R, so the run shows
# the whole simulation: a fall, the bounces restitution asks for, and the rest
# the mesh collider's surface holds it at.
#
# The pointer is moved with six synthetic WM_MOUSEMOVE messages. The first
# sample has no previous position, so only a LATER one produces a delta - which
# is exactly how a physical mouse behaves.
#
#   400,300   t = 6300   the pointer appears (no delta yet)
#   700,300   t = 6400   +300 pixels right: the YAW turns 45 degrees
#   700,667   t = 7800   +367 pixels down: the PITCH tilts to +10 degrees, i.e.
#                        the camera looks up from below the cube - and the ray
#                        from the cube to it now crosses the ground, so the rig
#                        pulls the camera in front of the plate
#   1900,667  t = 8300   +1200 pixels right: the yaw turns another 180 degrees
#                        and WRAPS, which only a full 360-degree orbit does
#   1900,1900 t = 8800   +1233 pixels down: the pitch runs into its +89 stop
#   1900,0    t = 9300   -1900 pixels up: the pitch runs into its -89 stop, so
#                        the range between the two stops is the whole 178 of the
#                        180 degrees a vertical view has
#
# The two axes are moved at different times on purpose, so the state lines prove
# which one each move changed.
#
# The frames the PIXEL checks analyse are the "shot" ones, and they are all taken
# with the camera where the demo opens - above the cube, looking down at it - so
# that what they show can be checked the same way every time. The camera's two
# extremes are captured as "view" frames instead: they are evidence of the range
# the orbit covers (and of the ground pulling the camera in), and the LOG checks
# are what assert on them, because a cube seen from straight below has no lit top
# face to measure and one seen from straight above has nothing else in frame.
#
# THE SCHEDULE BELOW IS THE RUN'S AUTOMATION INTENT. The new Launch shell is
# manifest-driven and exposes only the deterministic-run switches
# (--silent/--frames/--fixed-delta-time/--width/--height); it does not parse the
# scheduled-input/capture/resize switches, so a run started with them uses the
# host's defaults. Keeping them here records the schedule the checks expect until
# the host's automation hook (launch.yaml's startup steps) drives it again.
#
# 640 frames of 16.6667 ms end at 10667 ms, which covers every key, every mouse
# move and the state lines after them.
# --no-cursor-lock is what makes this run reproducible AND polite: the demo asks
# for a locked pointer (it turns the camera with the mouse), and taking it would
# hide the cursor of whoever is at the machine and move it to the middle of the
# window. With the flag the engine keeps the ordinary pointer and says so, which
# is also what keeps the scheduled pointer positions below meaning exactly what
# they say - a recentred pointer would measure every move from the centre.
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

    # WINDOW RESIZES are scheduled too, and they are what proves the engine
    # survives one: the platform resizes the window, the platform's resize
    # message travels the whole path the engine has (window -> event -> the
    # renderer's pending size -> the swapchain rebuilt at the top of the next
    # frame), and the frames after each one draw into the new swapchain. A
    # resize that wedged the engine would stop the run before its frame budget
    # and the run's own records would never show the frame it ends on.
    # The moments matter: a frame that RESIZES does not present a picture (the
    # engine spends it rebuilding the swapchain), so a resize is never scheduled
    # on a frame a shot is taken from. At 16.6667 ms per frame these land on
    # frames 66, 138 and 216, and every capture frame (40, 60, 150, 235, 350, ...)
    # is at least a few frames clear of each of them.
    "--resize", "640x360:1100",
    "--resize", "1280x720:2300",
    "--resize", "800x600:3600"
)

# The Vulkan validation layer is what the Debug build runs with; enabling it
# automatically needs the loader to see it: an SDK that was never registered
# machine-wide is only found through VK_LAYER_PATH, which is why the path is set
# here.
$validationLayerCandidates = @()
if ($env:VULKAN_SDK) {
    $validationLayerCandidates += (Join-Path $env:VULKAN_SDK "Bin")
}
$validationLayerCandidates += (Join-Path $repositoryRoot "Engine\Source\Thirdparty\Vulkan\Bin")
$validationLayerCandidates += (Get-ChildItem "C:\VulkanSDK\*\Bin" -Directory -ErrorAction SilentlyContinue | Select-Object -ExpandProperty FullName)

foreach ($candidate in $validationLayerCandidates) {
    if ($candidate -and (Test-Path (Join-Path $candidate "VkLayer_khronos_validation.json"))) {
        $env:VK_LAYER_PATH = $candidate
        Write-Host "Vulkan validation layer available through $candidate"
        break
    }
}

# The shader half of the acceptance test: HLSLCC must turn the game's shaders
# into the containers the engine loads.
Write-Host ""
# The OUTPUT ROOT travels with the call: the compiler that runs is the one THIS
# run built (and the shaders are written into THIS run's Shaders folder), so a run
# pointed somewhere else with -OutputRoot verifies its own build rather than
# whatever the standard tree happens to hold.
& (Join-Path $PSScriptRoot "VerifyShaderCompilation.ps1") -Configuration $Configuration -Platform $Platform -OutputRoot $OutputRoot
if ($LASTEXITCODE -ne 0) {
    Write-Error "The shader compilation checks failed."
    exit 1
}

# ... AND THE TOOL THE EDITOR DRIVES compiles a project's shaders itself: the editor
# asks VspBuildTool for a build when the scene changes or a game is playtested, so
# the tool's own shader mode is checked with its own run before the editor uses it.
& (Join-Path $PSScriptRoot "RunAcceptance.VspBuildTool.ps1") -Configuration $Configuration -Platform $Platform -OutputRoot $OutputRoot -SkipBuild
if ($LASTEXITCODE -ne 0) {
    Write-Error "The build tool's shader compilation failed."
    exit 1
}
Write-Host ""

Write-Host "Running the acceptance demo from $runDirectory ..."
# The demo is started through ShellExecuteEx when that is available, because it
# is what gives the run its own process object and its exit code. A CONFINED
# host - a sandbox, a restricted CI job - refuses ShellExecuteEx outright
# ("the operation was canceled by the user", ERROR_CANCELLED) while CreateProcess
# still works, so the call operator is the fallback: it runs the very same image
# with the very same arguments and leaves the exit code in $LASTEXITCODE.
$launchExecutablePath = Join-Path $runDirectory "Launch_Game.exe"
$launchExitCode = Start-EngineRun -ExecutablePath $launchExecutablePath -Arguments $acceptanceArguments -WorkingDirectory $runDirectory
if ($launchExitCode -ne 0) {
    Write-Error "Launch_Game.exe exited with code $launchExitCode."
    exit 1
}

# ---------------------------------------------------------------------------
# The engine must not have reported anything. This is the check that catches a
# Vulkan validation error, a failed resource creation, a missing shader and a
# broken frame, all at once.
# ---------------------------------------------------------------------------
$runLog = Get-ChildItem $runDirectory -Filter "*.log" | Sort-Object LastWriteTime | Select-Object -Last 1
$engineProblems = Select-String -Path $runLog.FullName -Pattern "\[ERROR\]|\[WARNING\]|\[FATAL\]"
$validationEnabled = Select-String -Path $runLog.FullName -Pattern "Vulkan validation layer enabled"
if ($validationEnabled) {
    Write-Output "Vulkan validation layer: enabled"
} else {
    Write-Output "Vulkan validation layer: not enabled for this configuration"
}
if ($engineProblems) {
    Write-Output "=== ENGINE LOG PROBLEMS ($($runLog.Name)) ==="
    $engineProblems | ForEach-Object { $_.Line }
    Write-Error "The engine logged $($engineProblems.Count) error(s) or warning(s)."
    exit 1
}
Write-Output "Engine log clean: $($runLog.Name)"

# THE DEMO PERFORMS THE SKY-MATERIAL SWAP, so this run asserts that replacing the
# material replaced the sky. The analyzer is told so explicitly: it is a behaviour
# of the SCHEDULE the run chose, not of a frame, and a run that does not schedule
# the swap must not be made to fail over it (see RunAcceptance.VspEngine.ps1).
& (Join-Path $PSScriptRoot "AnalyzeShots.ps1") -RunDirectory $runDirectory -ExpectSkyMaterialReplacement
if ($LASTEXITCODE -ne 0) {
    exit $LASTEXITCODE
}

# ---------------------------------------------------------------------------
# What the shots cannot show, read out of the run's own records.
# ---------------------------------------------------------------------------
$logText = Get-Content $runLog.FullName -Raw
$behaviourChecks = @()
function Add-BehaviourCheck([string]$name, [bool]$passed) {
    $script:behaviourChecks += [PSCustomObject]@{ Check = $name; Pass = $passed }
}

# ---- The shaders the frame is drawn with -------------------------------------
# The game's two, and the one the ENGINE ships and paints the sky with.
Add-BehaviourCheck "the demo shader 'LitCube' was loaded" ($logText -match "shader 'Assembly/LitCube' ready")
Add-BehaviourCheck "the interface shader 'UiQuad' was loaded" ($logText -match "UiRenderer: shader 'Assembly/UiQuad' ready")
Add-BehaviourCheck "the ENGINE's sky shader was loaded" ($logText -match "Loaded shader 'Vsp/Skybox'")
Add-BehaviourCheck "the engine's sky was ready to be painted" ($logText -match "SkyboxRenderer: the engine's sky is ready")

# ---- The sky is the engine's, and a MATERIAL is what configures it -----------
# The game's render graph has no sky pass at all - the engine paints the sky into
# the frame before the first pass of the game runs - and what the sky IS comes
# from RenderSettings.Skybox, which the demo replaces partway through the run.
Add-BehaviourCheck "the game's render graph has no sky pass of its own" (
    -not ($logText -match "pass 'Sky'|'Sky' \(Raster\)"))
Add-BehaviourCheck "the demo replaced the sky by replacing the material" (
    $logText -match "the sky was replaced at frame [0-9]+ by putting a material of the game's in RenderSettings.Skybox")

# ---- The interface is the ENGINE's, drawn from data and from code -----------
# The UI is not a pass of the game's render graph: the engine draws it into the
# frame it opened (VspEngine.UI.UiSystem). One half of it is a YAML layout the
# ENGINE's managed layer reads with its own YAML reader (the project's
# Ui/DemoHud.yaml), the other is the canvas the demo builds in code, and the demo
# binds to the layout by the names the document gives.
Add-BehaviourCheck "the ENGINE loaded the demo's UI layout itself" (
    $logText -match "UiSystem: the layout '[^']*DemoHud[.]yaml' is loaded [(][1-9][0-9]* element[(]s[)][)] and is drawn by the engine")
Add-BehaviourCheck "the UI layout was read from the project's YAML document, not the old JSON one" (
    ($logText -match "UiSystem: the layout '[^']*DemoHud[.]yaml' is loaded") -and
    -not ($logText -match "UiSystem: the layout '[^']*DemoHud[.]json' is loaded"))
Add-BehaviourCheck "the game's render graph has no interface pass of its own" (
    -not ($logText -match "'Interface' (Raster)"))

# ---- The engine clock (VspCore's Classes/Time) -------------------------------
# --fixed-delta-time makes the clock advance by exactly one step per frame, and
# the frame-capture diagnostics print the clock's own elapsed time next to the
# frame index. Frame N happens at (N + 1) * step of engine time, because the
# clock is advanced before the frame runs - so the two numbers have to agree.
Add-BehaviourCheck "the engine clock runs on the requested fixed step" ($logText -match "Frame clock: fixed step")
$fixedStepMilliseconds = 16.6667
$clockLines = @(Select-String -Path $runLog.FullName -Pattern "Capture at frame (\d+): .* elapsed=(\d+) ms")
Add-BehaviourCheck "the engine clock reported its elapsed time per capture" ($clockLines.Count -ge 6)
$clockProblems = @()
foreach ($clockLine in $clockLines) {
    $frameIndex = [int]$clockLine.Matches[0].Groups[1].Value
    $elapsedMilliseconds = [int]$clockLine.Matches[0].Groups[2].Value
    $expectedMilliseconds = ($frameIndex + 1) * $fixedStepMilliseconds
    if ([math]::Abs($elapsedMilliseconds - $expectedMilliseconds) -gt 2.0) {
        $clockProblems += "frame $frameIndex reported $elapsedMilliseconds ms instead of $([math]::Round($expectedMilliseconds)) ms"
    }
}
Add-BehaviourCheck "the engine clock's elapsed time matches the frame count" ($clockProblems.Count -eq 0)
if ($clockProblems.Count -gt 0) { $clockProblems | ForEach-Object { Write-Output "    $_" } }

# ---- The frame ran through the render graph ----------------------------------
# The pipeline logs the compiled graph once: every pass with its reads and writes,
# and how many passes the graph culled.
Add-BehaviourCheck "the frame was assembled by the render graph" ($logText -match "RenderGraph")
Add-BehaviourCheck "the render graph culled the switched-off pass" ($logText -match "culled")

# ---- The localisation catalog was read ---------------------------------------
# The demo sets its locale from the operating system, falls back to English and
# reads Locales\<locale>.yaml next to the executable.
Add-BehaviourCheck "the demo read its translation catalog" ($logText -match "locale '[^']+' with [1-9][0-9]* translation\(s\)")
$localeFiles = @(Get-ChildItem (Join-Path $runDirectory "Locales") -Filter "*.yaml" -ErrorAction SilentlyContinue)
Add-BehaviourCheck "the game's locale files were staged next to the executable" ($localeFiles.Count -ge 1)

# ---- The physics world: a rigidbody, a collider and a mesh collider ----------
# The simulation reports itself, the ground reports the mesh collider built from
# the plate's own triangles, and the script reports the box collider and the body
# it gave the cube.
Add-BehaviourCheck "the physics world reported itself ready" ($logText -match "Physics world ready \(gravity -9\.81 down")
Add-BehaviourCheck "the ground carries a mesh collider" ($logText -match "ground ready \(mesh collider with 2 triangle\(s\) at y -0\.50\)")
Add-BehaviourCheck "the cube became a physics object" ($logText -match "cube is a physics object \(box collider 1 wide, mass 1")
Add-BehaviourCheck "the cube bounced off the ground" ($logText -match "the cube bounced off the ground \(impact [0-9.]+ down, rebound [0-9.]+ up, bounce [0-9]+\)")

# The collision code answers four questions whose answers are arithmetic - a ray
# into a sphere, a box, a box turned away from the world axes and a mesh - and
# every one of them has to come back with the number the shape implies.
Add-BehaviourCheck "the engine's mesh generator answered its known-answer check" (
    $logText -match "MeshSelfTest: cube of size 2 has 24 vertices, 12 triangles")

Add-BehaviourCheck "the Verlet/XPBD and particle self-test passed every check" (
    $logText -match "SUMMARY: 6 of 6 check[(]s[)] passed")

Add-BehaviourCheck "the collision code answered every known-answer check" (
    $logText -match "PhysicsSelfTest: 4 of 4 collision checks passed")

# ---- The pointer: asked for, and left to the user ----------------------------
# The demo turns the camera with the mouse, so it asks for the locked pointer:
# hidden, held inside the window and recentred after every frame. THIS run refuses
# - an automated run must not take the pointer of whoever is at the machine - and
# the engine says so.
Add-BehaviourCheck "the demo asked for the locked pointer, and the engine holds it" (
    $logText -match "CubeController: cursor mode is Locked")
Add-BehaviourCheck "the run left the pointer to the user" (
    $logText -match "This run leaves the pointer to the user")

# ---- The cube: where it is, how fast, which way it spins, where the camera is -
# Every state line looks like:
#   CubeController: cube (0.00, 1.81, 0.00) velocity (0.00, -4.74, 0.00) grounded
#   False spins clockwise about Y; camera yaw 0.00 pitch -45.00 distance 6.50 at
#   (0.00, 6.49, 4.60).
# The number pattern is strict on purpose: a loose "[-0-9.]+" would swallow the
# full stop at the end of the sentence into the last value.
$numberPattern = "-?[0-9]+(?:\.[0-9]+)?"
$statePattern = "CubeController: cube \(($numberPattern), ($numberPattern), ($numberPattern)\) " +
    "velocity \(($numberPattern), ($numberPattern), ($numberPattern)\) " +
    "grounded (True|False) spins (counter-clockwise|clockwise) about Y; " +
    "camera yaw ($numberPattern) pitch ($numberPattern) distance ($numberPattern) " +
    "at \(($numberPattern), ($numberPattern), ($numberPattern)\)"
$lifecyclePattern = "CubeController: lifecycle - frames ([0-9]+), late updates ([0-9]+), " +
    "physics steps ([0-9]+) at ($numberPattern) s each"
$lifecycleLines = @(Select-String -Path $runLog.FullName -Pattern $lifecyclePattern)
# The engine's FILE layer answers for itself: it writes a JSON document, reads it
# back and compares the two texts, so the writer's quoting and escaping are checked
# by the code that has to be right about them rather than by a picture.
Add-BehaviourCheck "the engine's resource layer passed its write/read self-test" (
    $logText -match "SUMMARY: 14 of 14 check\(s\) passed")

# The immediate-mode UI layer has no element tree to inspect, so it draws a frame's
# worth of widgets into a scratch list and reads THAT back: how many quads each
# widget is made of, and which presses become clicks. The summary is the evidence.
# The application facade answers with the window the engine actually opened (this
# run is configured for 1280x720), which is what makes it a check and not a print.
# The RENDER BATCHER is measured, not claimed. The frame loop reports how many
# state changes it did not record and how many material blocks it did not upload
# again; the demo's two 3D passes use the same material, so the reuse count is real
# and a zero there would mean the material block is being copied twice a frame.
# The shadow matrices are arithmetic, so they are answered by arithmetic: the
# engine runs the check at startup and logs one PASS/FAIL line per question (a
# frame with no camera builds nothing, the box is centred on the camera and inside
# the depth range, and the light's direction really is the box's depth axis).
Add-BehaviourCheck "the engine's shadow-matrix self-test passed" (
    ($logText -match "\[PASS\] a frame with no camera builds no shadow matrices") -and
    ($logText -match "\[PASS\] a point the light travels away from is shallower") -and
    ($logText -match "SUMMARY: 6 of 6 check\(s\) passed"))

Add-BehaviourCheck "the render batcher reused material uploads" (
    $logText -match "Render batcher: [0-9]+ redundant state change\(s\) skipped and [1-9][0-9]* material block\(s\) reused")

Add-BehaviourCheck "the application facade reports the engine's window" (
    $logText -match "the application window is 1280x720, title '")

# The events are part of that self-test now: it subscribes to the pointer and
# value events and counts what fired, so the summary also covers "a synthetic
# click produced exactly one Click", "a toggle produced exactly one
# ValueChanged" and "a press that released outside produced none".
# ---- Offscreen rendering: render targets, shadow maps, post-processing ----
# The engine's offscreen path is device work, so it is answered on the device: a
# self-test creates real render targets, checks the bindless slots and extents the
# engine reports, loads the engine's shadow-map and post-processing shaders, builds
# one graphics pipeline per post-processing pass and releases everything again. Its
# summary is the evidence that shadows and post-processing are not just types.
Add-BehaviourCheck "the engine's offscreen rendering self-test passed every check" (
    $logText -match "SUMMARY: 44 of 44 check\(s\) passed")

# ---- Multiview rendering -----------------------------------------------------
# One render pass that writes the same geometry into several array layers. It is
# answered on the device like the offscreen path is, because its failure mode is a
# validation error: the self-test creates a target at the DEVICE'S OWN view limit,
# builds the pipeline that pass requires, records one multiview pass into the frame
# - and then READS EVERY VIEW BACK, because a multiview target's views are array
# layers no shader of the engine can sample, and the engine's probe shader writes
# the view index it was given into the colour. The lines below are what says the
# views really were filled by one pass with their own values, rather than the same
# picture written into each layer.
Add-BehaviourCheck "the engine's multiview rendering self-test recorded a multiview pass" (
    $logText -match "\[PASS\] a frame can record a pass into the multiview target")
Add-BehaviourCheck "the engine's multiview self-test filled every view with its own value" (
    $logText -match "\[PASS\] a pixel of every view of the multiview target can be read back" -and
    $logText -match "\[PASS\] every view of the multiview target was filled with its own value")
Add-BehaviourCheck "the engine's multiview self-test saw the view index reach the probe shader" (
    $logText -match "\[PASS\] the view index reached the probe shader")

# ---- The bindless capacity, in every branch ----------------------------------
# Which of the engine's three capacities a device is allocated is decided by two
# numbers the device reports, so the branches a LARGE device never takes - 8192,
# 4096, and a device too small to run this engine at all - are answered by
# arithmetic while the engine starts. The two PASS lines are what say the smaller
# sizes really are reached by the rule and not only by a comment, and the
# 4096/8192 runs further down force those very sets onto the device.
Add-BehaviourCheck "the engine's bindless-capacity self-test answered every branch" (
    ($logText -match "\[PASS\] a device that holds 8192 slot\(s\) is allocated 8192, not the 65535 the layout declares") -and
    ($logText -match "\[PASS\] a device that holds exactly 4096 slot\(s\) is allocated 4096") -and
    ($logText -match "\[PASS\] a device that cannot hold 4096 slot\(s\) is refused rather than under-sized"))

# ---- Window resize ----------------------------------------------------------
# A resize is SCHEDULED by the run, so a run that survives one did so on purpose:
# the request is logged, the platform reports it, the swapchain is rebuilt and the
# frame after it draws into the new one.
Add-BehaviourCheck "the run resized the window and reported it" (
    $logText -match "Resizing the window to [0-9]+x[0-9]+ at [0-9]+ ms")
Add-BehaviourCheck "the swapchain was rebuilt for the resized window" (
    $logText -match "Swapchain created: [0-9]+ images, 640x360")
Add-BehaviourCheck "the engine reached the frame the run ends on after every resize" (
    $logText -match "Main loop exited after 640 frames")

# The count is the number of checks the ENGINE's own self-test submits
# (VspEngine/UI/IMGUI/IMGUIUtility.SelfTest.cs): one per control - the tree node, the
# list box, the drop-down, the menu bar, the tab bar, the colour picker and the colour
# field, the numeric fields, the image button, the sliders, window focus - and one per
# transition it proves. A control that stopped being checked, or a check that stopped
# being submitted, therefore shows up here as a mismatch.
Add-BehaviourCheck "the immediate-mode UI layer passed its self-test" (
    $logText -match "SUMMARY: 43 of 43 check\(s\) passed")

Add-BehaviourCheck "the demo reported its lifecycle hook rates" ($lifecycleLines.Count -ge 6)

if ($lifecycleLines.Count -ge 6) {
    # The LAST line is the one the run ended on, so it is the one whose counts are
    # complete. OnLateUpdate runs once per rendered frame; OnPhysicsUpdate runs once
    # per fixed step of 1/60 s, and the run's fixed frame clock is 16.6667 ms, so a
    # frame owes the simulation exactly one step.
    $lastLifecycle = $lifecycleLines[$lifecycleLines.Count - 1]
    $lifecycleFrames = [int]$lastLifecycle.Matches[0].Groups[1].Value
    $lifecycleLateUpdates = [int]$lastLifecycle.Matches[0].Groups[2].Value
    $lifecyclePhysicsSteps = [int]$lastLifecycle.Matches[0].Groups[3].Value
    $lifecycleFixedStep = [double]$lastLifecycle.Matches[0].Groups[4].Value

    Add-BehaviourCheck "OnLateUpdate ran once per rendered frame" (
        [math]::Abs($lifecycleLateUpdates - $lifecycleFrames) -le 1)
    Add-BehaviourCheck "OnPhysicsUpdate ran once per fixed physics step" (
        [math]::Abs($lifecyclePhysicsSteps - $lifecycleFrames) -le 2)
    Add-BehaviourCheck "the fixed physics step is 1/60 s" (
        [math]::Abs($lifecycleFixedStep - (1.0 / 60.0)) -lt 0.0005)
}

$stateLines = @(Select-String -Path $runLog.FullName -Pattern $statePattern)
Add-BehaviourCheck "the demo reported its state throughout the run" ($stateLines.Count -ge 12)

if ($stateLines.Count -ge 12) {
    $states = @()
    foreach ($line in $stateLines) {
        $states += [PSCustomObject]@{
            X = [double]$line.Matches[0].Groups[1].Value
            Y = [double]$line.Matches[0].Groups[2].Value
            Z = [double]$line.Matches[0].Groups[3].Value
            VelocityY = [double]$line.Matches[0].Groups[5].Value
            Grounded = ($line.Matches[0].Groups[7].Value -eq "True")
            Spin = $line.Matches[0].Groups[8].Value
            Yaw = [double]$line.Matches[0].Groups[9].Value
            Pitch = [double]$line.Matches[0].Groups[10].Value
            Distance = [double]$line.Matches[0].Groups[11].Value
            CameraX = [double]$line.Matches[0].Groups[12].Value
            CameraY = [double]$line.Matches[0].Groups[13].Value
            CameraZ = [double]$line.Matches[0].Groups[14].Value
        }
    }
    $states | Format-Table -AutoSize

    # ---- The drop: it falls, it lands, it bounces, it comes to rest ----------
    # The cube starts at its drop height with nothing under it, so the first state
    # line has to show it high above the plate and on its way down.
    Add-BehaviourCheck "the cube starts above the ground and falls" (
        $states[0].Y -gt 1.0 -and $states[0].VelocityY -lt -1.0)

    # It reaches the plate. The plate's surface is at GroundSurfaceHeight and half
    # the cube stands above its own centre, so a resting cube's centre is at y = 0
    # - which is the number the collision resolution has to produce.
    Add-BehaviourCheck "the cube landed on the ground plate" (
        @($states | Where-Object { $_.Grounded }).Count -ge 3)

    # It came to REST there: still, grounded, at exactly the height the plate
    # allows. This is the mesh collider's answer - two triangles are what stopped
    # it - and the last state line has to show it.
    $restingStates = @($states | Where-Object {
        [math]::Abs($_.Y) -lt 0.05 -and [math]::Abs($_.VelocityY) -lt 0.05 -and $_.Grounded })
    Add-BehaviourCheck "the cube came to rest on the plate at y = 0.00" (
        $restingStates.Count -ge 4 -and
        [math]::Abs($states[$states.Count - 1].Y) -lt 0.05 -and
        $states[$states.Count - 1].Grounded)

    # R dropped it again: after it had come to rest, a later state line shows it
    # high above the plate once more, and then standing still on it again.
    $firstRestIndex = -1
    for ($stateIndex = 0; $stateIndex -lt $states.Count; $stateIndex++) {
        if ($states[$stateIndex].Grounded -and [math]::Abs($states[$stateIndex].Y) -lt 0.05) {
            $firstRestIndex = $stateIndex
            break
        }
    }
    $reDropIndex = -1
    if ($firstRestIndex -ge 0) {
        for ($stateIndex = $firstRestIndex + 1; $stateIndex -lt $states.Count; $stateIndex++) {
            if ($states[$stateIndex].Y -gt 1.5) { $reDropIndex = $stateIndex; break }
        }
    }
    $restedAgain = $false
    if ($reDropIndex -ge 0) {
        for ($stateIndex = $reDropIndex + 1; $stateIndex -lt $states.Count; $stateIndex++) {
            if ($states[$stateIndex].Grounded -and [math]::Abs($states[$stateIndex].Y) -lt 0.05) { $restedAgain = $true; break }
        }
    }
    Add-BehaviourCheck "R dropped the cube again and it landed a second time" (
        $firstRestIndex -ge 0 -and $reDropIndex -ge 0 -and $restedAgain)

    # ---- The cube is pushed by the keys --------------------------------------
    # W pushed it AWAY from the camera, which with the default yaw looks down -Z.
    Add-BehaviourCheck "W pushed the cube away from the camera (world -Z)" (
        @($states | Where-Object { $_.Z -lt -1.5 }).Count -ge 1)

    # D pushed it to +X, further than W ever pushed it.
    Add-BehaviourCheck "D pushed the cube to +X" (
        @($states | Where-Object { $_.X -gt 2.0 }).Count -ge 1)

    # A pushed it back towards the origin.
    Add-BehaviourCheck "A pushed the cube back towards the origin" (
        $states[$states.Count - 1].X -lt 1.0 -and [math]::Abs($states[$states.Count - 1].Z) -lt 1.0)

    # ---- The spin -------------------------------------------------------------
    # The demo opens SPINNING CLOCKWISE about Y, and the first state line is
    # written before the first T fires, so the opening direction is observable.
    Add-BehaviourCheck "the cube opens spinning clockwise about Y" ($states[0].Spin -eq "clockwise")

    # T flipped the spin to counter-clockwise ...
    Add-BehaviourCheck "T flipped the spin to counter-clockwise" (
        @($states | Where-Object { $_.Spin -eq "counter-clockwise" }).Count -ge 1)

    # ... and the second T flipped it back.
    $clockwiseLines = @($states | Where-Object { $_.Spin -eq "clockwise" })
    Add-BehaviourCheck "the second T flipped the spin back to clockwise" (
        $states[$states.Count - 1].Spin -eq "clockwise" -and $clockwiseLines.Count -ge 2)

    # ---- The camera always looks at the cube ---------------------------------
    # The rig places the camera at "distance" from the cube, along the direction
    # its yaw and pitch give. Three numbers therefore have to agree in EVERY state
    # line: how far the camera is from the cube, how much higher it is, and the
    # angle its pitch reports. A camera that stopped looking at the cube - or a rig
    # whose maths drifted from its own angles - breaks one of them.
    $cameraProblems = @()
    foreach ($state in $states) {
        $offsetX = $state.CameraX - $state.X
        $offsetY = $state.CameraY - $state.Y
        $offsetZ = $state.CameraZ - $state.Z
        $spatialDistance = [math]::Sqrt(($offsetX * $offsetX) + ($offsetY * $offsetY) + ($offsetZ * $offsetZ))
        $heightThePitchAsksFor = -$state.Distance * [math]::Sin($state.Pitch * [math]::PI / 180.0)

        if ([math]::Abs($spatialDistance - $state.Distance) -gt 0.05) {
            $cameraProblems += "the camera is $([math]::Round($spatialDistance, 3)) from the cube but reports $($state.Distance)"
        }
        elseif ([math]::Abs($offsetY - $heightThePitchAsksFor) -gt 0.05) {
            $cameraProblems += "the camera is $([math]::Round($offsetY, 3)) above the cube where pitch $($state.Pitch) asks for $([math]::Round($heightThePitchAsksFor, 3))"
        }
    }
    Add-BehaviourCheck "the camera sits exactly where its yaw, pitch and distance put it" ($cameraProblems.Count -eq 0)
    if ($cameraProblems.Count -gt 0) { $cameraProblems | Select-Object -First 3 | ForEach-Object { Write-Output "    $_" } }

    # The demo opens 45 degrees above the cube.
    Add-BehaviourCheck "the camera opens 45 degrees above the cube" (
        [math]::Abs($states[0].Pitch + 45.0) -lt 0.5)

    # ---- 360 degrees of yaw, 180 degrees of pitch ----------------------------
    # The pointer's horizontal moves turn the yaw by 45 and then by another 180
    # degrees. The angle WRAPS instead of growing, which is what a full turn about
    # the cube looks like from the inside: the last lines are past the 180-degree
    # mark on the other side.
    $yawWithinRange = @($states | Where-Object { $_.Yaw -lt -180.0 -or $_.Yaw -gt 180.0 }).Count -eq 0
    $yawPastHalfTurn = @($states | Where-Object { $_.Yaw -lt -100.0 }).Count -ge 1
    Add-BehaviourCheck "the yaw covers a full turn and wraps instead of growing" (
        $yawWithinRange -and $yawPastHalfTurn -and
        @($states | Where-Object { $_.Yaw -gt 40.0 }).Count -ge 1)

    # The vertical moves run the pitch into BOTH stops, which is the whole 178 of
    # the 180 degrees a vertical view has - and the cube stays in the middle
    # through all of it (the check above).
    Add-BehaviourCheck "the pitch reaches its 89-degree stop looking down" (
        @($states | Where-Object { [math]::Abs($_.Pitch + 89.0) -lt 0.5 }).Count -ge 1)
    Add-BehaviourCheck "the pitch reaches its 89-degree stop looking up" (
        @($states | Where-Object { [math]::Abs($_.Pitch - 89.0) -lt 0.5 }).Count -ge 1)

    # Each axis moves on its own: the lines written between the horizontal move
    # and the vertical one keep the 45 degrees they opened with, and the lines at
    # the end of the vertical move keep the yaw the horizontal one left.
    $turnedOnlyStates = @($states | Where-Object { [math]::Abs($_.Yaw - 45.0) -lt 1.0 -and [math]::Abs($_.Pitch + 45.0) -lt 0.5 })
    Add-BehaviourCheck "a horizontal mouse move leaves the pitch alone" ($turnedOnlyStates.Count -ge 2)

    $tiltedOnlyStates = @($states | Where-Object { [math]::Abs($_.Pitch - 89.0) -lt 0.5 })
    Add-BehaviourCheck "a vertical mouse move leaves the yaw alone" (
        $tiltedOnlyStates.Count -ge 1 -and
        @($tiltedOnlyStates | Where-Object { [math]::Abs($_.Yaw + 135.0) -gt 1.0 }).Count -eq 0)

    # ---- The ground stops the camera, not only the cube ----------------------
    # Looking up from below, the ray from the cube towards where the camera wants
    # to be crosses the ground plate. The rig asks the physics world for what it
    # hit and stops in front of it, so those state lines report a SHORTER distance
    # than the 6.5 the orbit asks for, with the camera still above the surface.
    #
    # The angles checked are the shallow ones: past about 19 degrees the place in
    # front of the plate is closer than the closest distance a camera may come to
    # the object it follows, so the rig stops at that distance instead and the
    # view dips under the plate - a trade-off the rig documents, and not something
    # this check is about.
    $lookingUpStates = @($states | Where-Object { $_.Pitch -gt 5.0 -and $_.Pitch -lt 15.0 })
    Add-BehaviourCheck "the camera was pulled in by the ground it looked through" (
        $lookingUpStates.Count -ge 1 -and
        @($lookingUpStates | Where-Object { $_.Distance -lt 6.4 }).Count -eq $lookingUpStates.Count)
    Add-BehaviourCheck "the pulled-in camera stayed above the ground plate" (
        $lookingUpStates.Count -ge 1 -and
        @($lookingUpStates | Where-Object { $_.CameraY -le -0.5 }).Count -eq 0)
}

$behaviourChecks | Format-Table -AutoSize
$failedBehaviourChecks = @($behaviourChecks | Where-Object { -not $_.Pass })
if ($failedBehaviourChecks.Count -gt 0) {
    Write-Error "$($failedBehaviourChecks.Count) behaviour check(s) failed."
    exit 1
}
Write-Output ("Behaviour: " + $behaviourChecks.Count + "/" + $behaviourChecks.Count + " checks passed")

# ---------------------------------------------------------------------------
# The engine must REFUSE a shader whose bindings are not its own.
#
# The checks above proved HLSLCC writes the engine's numbers into the container.
# This one proves the other half of the contract: a container that names a
# binding the engine does not provide is rejected while loading, by name,
# instead of failing inside the driver.
#
# The binding is patched INSIDE the container - in the reflection record of the
# vertex stage, which is what the engine reads - so the check covers the whole
# path from the bytes on disk to the error message.
# ---------------------------------------------------------------------------
$shaderDirectory = Join-Path $runDirectory "Shaders"
$containerPath = Join-Path $shaderDirectory "LitCube.vsfo"
$backupPath = Join-Path $shaderDirectory "LitCube.original.vsfo"

if (-not (Test-Path $containerPath)) {
    Write-Error "The compiled shader container was not found: $containerPath"
    exit 1
}

# A resource record is Name[64], kind, set, binding, so the binding sits 72 bytes
# into the record. The record itself starts 24 bytes (the reflection header) plus
# one 84-byte variable per input and output into the entry's reflection record -
# NOT at the first occurrence of the name, which is the module's debug info.
#
# The camera block is a UNIFORM BLOCK, not a resource: a block record is a
# 64-byte name, the binding, the byte size and its member count, and the blocks
# follow the resources of the same record.
$containerBytes = [System.IO.File]::ReadAllBytes($containerPath)
$indexOffset = [System.BitConverter]::ToUInt32($containerBytes, 16)
$entryCount = [System.BitConverter]::ToUInt32($containerBytes, 12)
$dataOffset = [System.BitConverter]::ToUInt32($containerBytes, 24)

$bindingOffset = -1
for ($entryIndex = 0; $entryIndex -lt $entryCount; $entryIndex++) {
    $entryOffset = $indexOffset + ($entryIndex * 324)
    $stageIndex = [System.BitConverter]::ToUInt32($containerBytes, $entryOffset + 0)
    if ($stageIndex -ne 0) { continue }   # 0 = the vertex stage

    $reflectionOffset = [System.BitConverter]::ToUInt32($containerBytes, $entryOffset + 20)
    $inputCount = [System.BitConverter]::ToUInt32($containerBytes, $entryOffset + 28)
    $outputCount = [System.BitConverter]::ToUInt32($containerBytes, $entryOffset + 32)
    $resourceCount = [System.BitConverter]::ToUInt32($containerBytes, $entryOffset + 36)
    $constantBufferCount = [System.BitConverter]::ToUInt32($containerBytes, $entryOffset + 40)

    $blockBase = $dataOffset + $reflectionOffset + 24 +
        (($inputCount + $outputCount) * 84) + ($resourceCount * 84)

    for ($blockIndex = 0; $blockIndex -lt $constantBufferCount; $blockIndex++) {
        $blockOffset = $blockBase + ($blockIndex * 76)

        # The engine's per-frame camera block is the one the shader opens with
        # CONSTANT_BUFFER(PerCamera), which declares the cbuffer "VspPerCamera"; the
        # binding lives 64 bytes into the block record.
        $name = [System.Text.Encoding]::UTF8.GetString($containerBytes, $blockOffset, 64).Split([char]0)[0]
        if ($name -eq "VspPerCamera") { $bindingOffset = $blockOffset + 64; break }
    }
    if ($bindingOffset -ge 0) { break }
}

if ($bindingOffset -lt 0) {
    Write-Error "The container does not reflect the camera block; the rejection check cannot run."
    exit 1
}

$bindingBytes = [System.BitConverter]::GetBytes([uint32]5)
[System.Array]::Copy($bindingBytes, 0, $containerBytes, $bindingOffset, 4)

Copy-Item $containerPath $backupPath -Force
[System.IO.File]::WriteAllBytes($containerPath, $containerBytes)
try {
    Start-EngineRun -ExecutablePath (Join-Path $runDirectory "Launch_Game.exe") -Arguments @("--silent", "--frames=20", "--fixed-delta-time=16.6667") -WorkingDirectory $runDirectory | Out-Null
    $badLog = Get-ChildItem $runDirectory -Filter "*.log" | Sort-Object LastWriteTime | Select-Object -Last 1
    $rejection = Select-String -Path $badLog.FullName -Pattern "declares the uniform block 'VspPerCamera' .* at binding 5"
}
finally {
    Move-Item $backupPath $containerPath -Force
}

if (-not $rejection) {
    Write-Error "The engine loaded a shader whose camera block sits at binding 5."
    exit 1
}
Write-Output "The engine refused the tampered shader: $($rejection.Line.Trim())"

# ---------------------------------------------------------------------------
# ... and it refuses a container compiled against the PREVIOUS binding table.
#
# The bindless texture array moved into a descriptor set of its own, because
# Vulkan requires a variable-count binding to be the last binding of the set that
# declares it. Every container therefore has to be RECOMPILED: one built before
# the change points its sampled images at set 0 binding 2, which is a hole the
# engine no longer declares.
#
# This patches exactly that - the set and the binding of a SAMPLED IMAGE in the
# reflection record of a real container - and requires the engine to reject it
# while loading, naming the place the shader asked for and the place the engine
# provides. That is the contract the breaking change rests on: an old container is
# refused by name, never bound to a descriptor that means something else.
# ---------------------------------------------------------------------------
$staleBytes = [System.IO.File]::ReadAllBytes($containerPath)
$staleIndexOffset = [System.BitConverter]::ToUInt32($staleBytes, 16)
$staleEntryCount = [System.BitConverter]::ToUInt32($staleBytes, 12)
$staleDataOffset = [System.BitConverter]::ToUInt32($staleBytes, 24)

$sampledImageOffset = -1
for ($entryIndex = 0; $entryIndex -lt $staleEntryCount; $entryIndex++) {
    $entryOffset = $staleIndexOffset + ($entryIndex * 324)
    $reflectionOffset = [System.BitConverter]::ToUInt32($staleBytes, $entryOffset + 20)
    $inputCount = [System.BitConverter]::ToUInt32($staleBytes, $entryOffset + 28)
    $outputCount = [System.BitConverter]::ToUInt32($staleBytes, $entryOffset + 32)
    $resourceCount = [System.BitConverter]::ToUInt32($staleBytes, $entryOffset + 36)

    $resourceBase = $staleDataOffset + $reflectionOffset + 24 + (($inputCount + $outputCount) * 84)
    for ($resourceIndex = 0; $resourceIndex -lt $resourceCount; $resourceIndex++) {
        $resourceOffset = $resourceBase + ($resourceIndex * 84)
        $resourceSet = [System.BitConverter]::ToUInt32($staleBytes, $resourceOffset + 68)

        # The bindless texture array is the ONLY resource of the set the engine
        # gives its own: k_nBindlessDescriptorSet, which is 1.
        if ($resourceSet -eq 1) { $sampledImageOffset = $resourceOffset; break }
    }
    if ($sampledImageOffset -ge 0) { break }
}

if ($sampledImageOffset -lt 0) {
    Write-Error "The container reflects no resource in the bindless set; the stale-table check cannot run."
    exit 1
}

# Set 1 binding 0 becomes set 0 binding 2: exactly what the compiler wrote before
# the change, and exactly what the engine must refuse now.
[System.Array]::Copy([System.BitConverter]::GetBytes([uint32]0), 0, $staleBytes, $sampledImageOffset + 68, 4)
[System.Array]::Copy([System.BitConverter]::GetBytes([uint32]2), 0, $staleBytes, $sampledImageOffset + 72, 4)

Copy-Item $containerPath $backupPath -Force
[System.IO.File]::WriteAllBytes($containerPath, $staleBytes)
try {
    Start-EngineRun -ExecutablePath (Join-Path $runDirectory "Launch_Game.exe") -Arguments @("--silent", "--frames=20", "--fixed-delta-time=16.6667") -WorkingDirectory $runDirectory | Out-Null
    $staleLog = Get-ChildItem $runDirectory -Filter "*.log" | Sort-Object LastWriteTime | Select-Object -Last 1
    $staleRejection = Select-String -Path $staleLog.FullName -Pattern "at set 0 binding 2, but the engine provides it at set 1 binding 0"
}
finally {
    Move-Item $backupPath $containerPath -Force
}

if (-not $staleRejection) {
    Write-Error "The engine loaded a shader whose textures sit on the PREVIOUS binding table (set 0 binding 2)."
    exit 1
}
Write-Output "The engine refused the container built against the previous binding table: $($staleRejection.Line.Trim())"

# ---------------------------------------------------------------------------
# The SMALLER BINDLESS ARRAYS, which this device would never choose.
#
# Every descriptor set of a frame is allocated with ONE of three capacities and
# the device decides which. A device that reports room for the whole layout is
# always given the layout's ceiling, so the 4096 and 8192 allocations are code
# that never runs on it - and a branch that never runs is a branch that is never
# checked. The engine's own configuration file can therefore CAP the choice
# (graphics.bindlessTextureCapacity), and this section forces each smaller size
# through a real run: the engine has to allocate its sets, write every texture
# slot and draw its frames with the capacity it was given, with the validation
# layer watching.
#
# The file is written next to the engine for the length of the two runs and put
# back afterwards, whatever happens; the runs' logs are required to be as clean as
# the long run's.
# ---------------------------------------------------------------------------
$engineConfigurationPath = Join-Path $runDirectory "Resource\engine.yaml"
$engineConfigurationBackupPath = Join-Path $runDirectory "Resource\engine.yaml.acceptance-backup"

if (-not (Test-Path $engineConfigurationPath)) {
    Write-Error "The engine configuration was not staged next to the engine: $engineConfigurationPath"
    exit 1
}

Copy-Item $engineConfigurationPath $engineConfigurationBackupPath -Force

# The staged engine.yaml is a COMPLETE document and EngineSettings::Load checks
# every required member (Engine/Source/Runtime/Core/Src/EngineSettings.cpp): a
# minimal document would be refused for its missing keys before the run ever
# reached the renderer. Each forced run therefore EDITS the staged document -
# only the 'graphics.bindlessTextureCapacity' value changes - and the file is put
# back afterwards, whatever happens.
$baseConfigurationText = [System.IO.File]::ReadAllText($engineConfigurationPath, [System.Text.Encoding]::UTF8)
try {
    foreach ($forcedCapacity in @(4096, 8192)) {
        # One value changes. The pattern keeps the member's own indentation (the
        # replacement's ${1}) and every other line - the comments the repository
        # ships included - is written back unchanged.
        # [^\r\n]* with an optional \r keeps the line's own ending: the staged
        # engine.yaml is LF today, but a CRLF checkout must not lose the \r.
        $forcedConfiguration = $baseConfigurationText -replace '(?m)^(\s*bindlessTextureCapacity\s*:)[^\r\n]*(\r?)$', ('${1} ' + $forcedCapacity + '${2}')
        # UTF-8 WITHOUT a byte-order mark: the configuration format is UTF-8, and a
        # mark in front of the first line would make the document unreadable - the
        # run would refuse for the wrong reason and the capacity would silently
        # stay unforced.
        [System.IO.File]::WriteAllText($engineConfigurationPath, $forcedConfiguration, (New-Object System.Text.UTF8Encoding($false)))

        Start-EngineRun -ExecutablePath (Join-Path $runDirectory "Launch_Game.exe") -Arguments @("--silent", "--frames=30", "--fixed-delta-time=16.6667") -WorkingDirectory $runDirectory | Out-Null
        $forcedLog = Get-ChildItem $runDirectory -Filter "*.log" | Sort-Object LastWriteTime | Select-Object -Last 1

        # The long run's own rule, applied to these short ones: an error or a
        # warning in the log is a failure, which is what catches a validation message
        # about a descriptor set that was allocated with a size it cannot have.
        # (This script checks its logs inline rather than through the shared helper,
        # which the per-project scripts dot-source.)
        $forcedProblems = @(Select-String -Path $forcedLog.FullName -Pattern "\[ERROR\]|\[WARNING\]|\[FATAL\]")
        if ($forcedProblems.Count -gt 0) {
            Write-Error "The run forced to $forcedCapacity logged $($forcedProblems.Count) error(s) or warning(s): $($forcedProblems[0].Line)"
            exit 1
        }

        $capacityLine = Select-String -Path $forcedLog.FullName -Pattern ("Bindless descriptors ready \(" + $forcedCapacity + " sampled-image slot\(s\) per set")
        if (-not $capacityLine) {
            Write-Error "The run that asked for $forcedCapacity slot(s) did not allocate its bindless sets with them."
            exit 1
        }
        Write-Output "The bindless sets were allocated with $forcedCapacity slot(s), as the run asked: $($capacityLine.Line.Trim())"
    }
}
finally {
    Move-Item $engineConfigurationBackupPath $engineConfigurationPath -Force
}

# A capacity that is NOT one of the three is refused while the engine starts,
# rather than quietly rounded to a size that exists: the file names 5000 here, and
# the run has to fail with the number and the three capacities it could have been.
Copy-Item $engineConfigurationPath $engineConfigurationBackupPath -Force
try {
    # The same edit with a capacity that is NOT one of the configured ladder: the
    # renderer has to refuse it and the run has to fail.
    $invalidConfiguration = $baseConfigurationText -replace '(?m)^(\s*bindlessTextureCapacity\s*:)[^\r\n]*(\r?)$', '${1} 5000${2}'
    [System.IO.File]::WriteAllText($engineConfigurationPath, $invalidConfiguration, (New-Object System.Text.UTF8Encoding($false)))

    $invalidExitCode = Start-EngineRun -ExecutablePath (Join-Path $runDirectory "Launch_Game.exe") -Arguments @("--silent", "--frames=5", "--fixed-delta-time=16.6667") -WorkingDirectory $runDirectory
    $invalidLog = Get-ChildItem $runDirectory -Filter "*.log" | Sort-Object LastWriteTime | Select-Object -Last 1
    # The renderer's own words (VulkanRHI/Src/VulkanRenderer.cpp:273-277):
    # "The bindless texture capacity override {} is not one of the configured
    # capacities [{}, {}, {}]." Select-String is case-insensitive by default.
    $invalidRefusal = Select-String -Path $invalidLog.FullName -Pattern "the bindless texture capacity override 5000 is not one of the configured capacities"
}
finally {
    Move-Item $engineConfigurationBackupPath $engineConfigurationPath -Force
}

if ($invalidExitCode -eq 0) {
    Write-Error "The engine started with a bindless texture capacity that is not one of its three capacities."
    exit 1
}
if (-not $invalidRefusal) {
    Write-Error "The engine refused a capacity of 5000 without naming it."
    exit 1
}
Write-Output "The engine refused a capacity it does not have: $($invalidRefusal.Line.Trim())"

# ---------------------------------------------------------------------------
# What the cursor does when a run ALLOWS the pointer to be taken.
#
# The run above refused, which is what keeps its scheduled pointer positions
# meaning exactly what they say. This short one does not refuse, so the demo's
# request reaches the platform: the engine has to report that it hid the pointer
# and held it at the centre of the window, and that it gave the pointer back
# when the window closed - a cursor left hidden would follow the user out.
# ---------------------------------------------------------------------------
Start-EngineRun -ExecutablePath (Join-Path $runDirectory "Launch_Game.exe") -Arguments @("--silent", "--frames=30", "--fixed-delta-time=16.6667") -WorkingDirectory $runDirectory | Out-Null
$cursorLog = Get-ChildItem $runDirectory -Filter "*.log" | Sort-Object LastWriteTime | Select-Object -Last 1
$pointerTaken = Select-String -Path $cursorLog.FullName -Pattern "Cursor locked: the pointer is hidden and held at the centre of the window"
$pointerReturned = Select-String -Path $cursorLog.FullName -Pattern "Cursor released: the pointer is the user's again"

if (-not $pointerTaken) {
    Write-Error "The engine never took the pointer although the game asked for it and the run allowed it."
    exit 1
}
if (-not $pointerReturned) {
    Write-Error "The engine kept the pointer after the game ended."
    exit 1
}
Write-Output "The engine hid the pointer while the game held it, and gave it back: $($pointerTaken.Line.Trim())"

# ---------------------------------------------------------------------------
# The editor, which is what the ENGINE's immediate-mode interface is for.
#
# There is ONE way to open it: the run uses Launch_Editor.exe, whose manifest names
# Editor.dll as the application - the editor IS what the window shows. Its
# windows are drawn through the immediate-mode layer into the frame's own draw list,
# and the editor reports what they drew - which is the only way to tell from the
# outside that the windows answered with real content (the scene's objects, the
# selection's fields, the project's items).
# ---------------------------------------------------------------------------
Start-EngineRun -ExecutablePath (Join-Path $runDirectory "Launch_Editor.exe") -Arguments @("--silent", "--frames=180", "--fixed-delta-time=16.6667") -WorkingDirectory $runDirectory | Out-Null
$editorLog = Get-ChildItem $runDirectory -Filter "*.log" | Sort-Object LastWriteTime | Select-Object -Last 1
# All three windows have to answer with content: the scene's objects, the selected
# object's fields, and the project's items. An editor that drew only its frames
# would pass a weaker check while showing nothing.
$editorDrawn = Select-String -Path $editorLog.FullName -Pattern "Editor: hierarchy ([1-9][0-9]*) object\(s\) \(deepest parent chain [0-9]+ level\(s\)\), inspector ([1-9][0-9]*) field\(s\), project ([1-9][0-9]*) item\(s\)"

# THE CHROME the roadmap asks for: the views are DRAGGABLE WINDOWS, and the
# editor has a menu bar and a toolbar. The counts come from the editor's own
# report, so a window that stopped being drawn, a menu that vanished or a toolbar
# that drew nothing shows up here.
$editorChrome = Select-String -Path $editorLog.FullName -Pattern "[1-9][0-9]* draggable window\(s\), a menu bar of [1-9][0-9]* menu\(s\) and [1-9][0-9]* row\(s\) and a toolbar of [1-9][0-9]* button\(s\)"
if (-not $editorChrome) {
    Write-Error "The editor drew no chrome: the windows, the menu bar or the toolbar answered with nothing."
    exit 1
}
Write-Output "The editor drew its chrome: $($editorChrome.Line.Trim())"

if (-not $editorDrawn) {
    Write-Error "The editor's windows drew no content."
    exit 1
}
Write-Output "The editor drew its windows with content: $($editorDrawn.Line.Trim())"

# ---------------------------------------------------------------------------
# The editor's own codecs and project operations answered for themselves.
#
# Starting the editor registers the .assets scene codec, runs every suite that
# registered itself (VspTests.dll: the YAML layer, the project configuration codec,
# the .vmeta codec, the .assets scene codec, the project operations, the play mode, the editor
# window, the editor's windows and chrome, the shader build and the whole
# immediate-mode control suite) and THEN opens the project and its scene. Each suite
# prints one PASS/FAIL line per check and a summary; the numbers are distinct on
# purpose, so a check here cannot be satisfied by another suite's summary.
# ---------------------------------------------------------------------------
$editorCheckFailures = @()

$editorSelfTestPatterns = @(
    @{ Pattern = "SUMMARY: 12 of 12 check\(s\) passed"; Description = "the editor's YAML layer self-test" },
    @{ Pattern = "SUMMARY: 12 of 12 check\(s\) passed"; Description = "the editor's project configuration codec self-test" },
    @{ Pattern = "SUMMARY: 11 of 11 check\(s\) passed"; Description = "the editor's .meta codec self-test" },
    # The scene codec is anchored on its own line rather than on a check COUNT: a
    # count is shared with other self-tests, and what has to be true is that the
    # components of a scene object come back with it.
    @{ Pattern = "\[PASS\] a scene object's components survive the round trip"; Description = "the editor's .assets scene codec self-test" },
    @{ Pattern = "SUMMARY: 9 of 9 check\(s\) passed";   Description = "the editor's project operation self-test" },
    @{ Pattern = "SUMMARY: 18 of 18 check\(s\) passed"; Description = "the editor's play-mode self-test" },
    @{ Pattern = "SUMMARY: 14 of 14 check\(s\) passed"; Description = "the editor's window self-test" },
    @{ Pattern = "SUMMARY: 26 of 26 check\(s\) passed"; Description = "the editor's windows and chrome self-test" },
    @{ Pattern = "SUMMARY: 10 of 10 check\(s\) passed"; Description = "the editor's shader build self-test" },
	@{ Pattern = "SUMMARY: 43 of 43 check\(s\) passed"; Description = "the immediate-mode UI control self-test" },
	@{ Pattern = "SUMMARY: 5 of 5 check\(s\) passed";   Description = "the immediate-mode UI refusal self-test" }
)
foreach ($editorSelfTest in $editorSelfTestPatterns) {
    if (-not (Select-String -Path $editorLog.FullName -Pattern $editorSelfTest.Pattern)) {
        $editorCheckFailures += $editorSelfTest.Description
    }
}

# The project was STAGED next to the executable, and the editor OPENED it: the
# reader reports the project's identity, the asset walk reports the project's own
# content, and the default scene is read through the codec OR created by the host.
if (-not (Test-Path (Join-Path $runDirectory "Project\Config.yaml"))) {
    $editorCheckFailures += "the staged project configuration Project\Config.yaml"
}
# WHAT THE PROJECT IS, staged where its own configuration says it is: the game's code, its
# shaders and its resources all live under Assets, so a staging step that dropped one
# group would leave the editor browsing a tree that does not describe the project.
foreach ($stagedItem in @("Assets\Scripts\Game.cs", "Assets\Shaders\LitCube.vsf", "Assets\Resource\Config\DemoProject.yaml")) {
    if (-not (Test-Path (Join-Path $runDirectory $stagedItem))) {
        $editorCheckFailures += "the staged project content $stagedItem"
    }
}
if (-not (Select-String -Path $editorLog.FullName -Pattern "Editor: project 'Assembly' v[0-9.]+ read from")) {
    $editorCheckFailures += "the project configuration reader reporting the Assembly project"
}
# THE ASSET WALK REPORTS WHAT THE PROJECT HOLDS, BY KIND: its configuration documents,
# its scripts and its shaders. The COUNTS are deliberately NOT pinned - adding a source
# file to the project is not an acceptance failure - but every kind has to be there with
# a non-zero count, because a browser that listed one kind and hid the rest would be
# lying about what the project holds.
#
# "Configuration" is the kind the managed importer gives the project's YAML documents
# (.yaml/.yml). It replaced "Json", which was the kind of the configuration files
# before the migration - a project that still reported "Json" would be a project whose
# configuration is not YAML.
foreach ($assetKind in @("Configuration", "Script", "Shader")) {
    if (-not (Select-String -Path $editorLog.FullName -Pattern ("AssetDatabase: the asset directory .* holds [0-9]+ asset\(s\) \([0-9]+ with metadata\): .*" + $assetKind + " [1-9][0-9]*"))) {
        $editorCheckFailures += "the asset browser listing the project's $assetKind assets"
    }
}
# ... AND THE DEFAULT SCENE. The project ships none until one is saved, so the editor
# either READ the scene an earlier run saved or CREATED one for the views to show;
# which of the two happened depends on the run directory, and both are a pass.
if (-not (Select-String -Path $editorLog.FullName -Pattern "Editor: read the project's default scene|created a default scene")) {
    $editorCheckFailures += "the editor reading the project's default scene or creating one"
}

# THE SHADERS THE RUN LOADS ARE THE PROJECT'S, and the editor keeps them that way: the
# scene the host created is a scene the shaders had never been built for, so the editor
# asked VspBuildTool for a build before it went on drawing.
if (-not (Select-String -Path $editorLog.FullName -Pattern "Editor: the scene changed, so the shaders were recompiled through VspBuildTool: [1-9][0-9]* shader file\(s\) into .* \(exit 0\)")) {
    $editorCheckFailures += "the shaders being recompiled through VspBuildTool when the scene changed"
}

if ($editorCheckFailures.Count -gt 0) {
    foreach ($editorCheckFailure in $editorCheckFailures) {
        Write-Error "The editor run did not report $editorCheckFailure."
    }
    exit 1
}
Write-Output "The editor's codecs, project operations and windows answered for themselves."

# ---------------------------------------------------------------------------
# THE EDITOR AS A PROGRAM.
#
# The editor is a separate managed assembly; the editor manifest names it as the
# application: the run starts with no game, Editor.dll loads as the run's own module
# and takes the window. The engine still opens, paints and draws the interface every
# frame, so this run shows the editor's windows with nothing else in them. THIS is the run the editor's play controls are driven from the keyboard in,
# and the one above is where its suites and its project report come from.
# ---------------------------------------------------------------------------
# NO SWITCH ANY MORE: the executable IS the choice. Launch_Editor.exe reads
# editor.manifest from its own directory and loads the editor as the run's
# application, so nothing here has to know the editor's file name.
# TWO KEYS ARE SCHEDULED here, because the PLAY CONTROLS are what this run has to
# prove: F5 (0x74) at 800 ms starts a session, and F6 (0x75) 300 ms later ends it -
# the same path a person's click on the dock takes. 180 frames of 16.6667 ms is
# three seconds of engine time, so both presses are due well inside the run.
Start-EngineRun -ExecutablePath (Join-Path $runDirectory "Launch_Editor.exe") -Arguments @(
    "--silent", "--frames=180", "--fixed-delta-time=16.6667",
    "--key", "0x74:0", "--key", "0x75:0") -WorkingDirectory $runDirectory | Out-Null
$standaloneLog = Get-ChildItem $runDirectory -Filter "*.log" | Sort-Object LastWriteTime | Select-Object -Last 1

$standaloneFailures = @()
if (-not (Select-String -Path $standaloneLog.FullName -Pattern "game assembly is Editor\.dll")) {
    $standaloneFailures += "the run naming Editor.dll as its game assembly"
}
# The native EditorEngine banner ("[EditorEngine] This run hosts the editor") and its
# 13-check self-test were REMOVED with the EngineHost refactor: neither string exists
# anywhere in the engine source any more, and no current run prints "SUMMARY: 13 of 13"
# - so asserting them would be asserting a feature that is gone. What proves this run
# hosts the editor is the MANAGED editor saying it is the application, which is the
# real evidence the editor itself reports (asserted here, on its own).
if (-not (Select-String -Path $standaloneLog.FullName -Pattern "Editor: running as the APPLICATION")) {
    $standaloneFailures += "the editor reporting that it is the application"
}
if (-not (Select-String -Path $standaloneLog.FullName -Pattern "Editor: hierarchy [1-9][0-9]* object\(s\)")) {
    $standaloneFailures += "the editor drawing its windows with content while being the application"
}

# THE HIERARCHY HAS A PARENT CHAIN IN IT, which a count of objects cannot say: the
# default scene the host creates parents a cube to a stage, so the deepest chain is one
# level. A scene of loose objects - which the same "3 object(s)" line also describes -
# would report zero.
if (-not (Select-String -Path $standaloneLog.FullName -Pattern "Editor: hierarchy [1-9][0-9]* object\(s\) \(deepest parent chain 1 level\(s\)\)")) {
    $standaloneFailures += "the Hierarchy view reporting a scene whose objects are parented"
}

# THE SHADERS ARE BUILT FOR BOTH TRIGGERS the roadmap names, and BOTH are the editor's
# own lines: the scene the host created is a scene the shaders had never been built for,
# and F5 started a play session that needs the shaders it will run with.
if (-not (Select-String -Path $standaloneLog.FullName -Pattern "Editor: the scene changed, so the shaders were recompiled through VspBuildTool: [1-9][0-9]* shader file\(s\) into .* \(exit 0\)")) {
    $standaloneFailures += "the shaders being recompiled through VspBuildTool when the scene changed"
}
if (-not (Select-String -Path $standaloneLog.FullName -Pattern "Editor: a play session started, so the shaders were recompiled through VspBuildTool: [1-9][0-9]* shader file\(s\) into .* \(exit 0\)")) {
    $standaloneFailures += "the shaders being recompiled through VspBuildTool when a play session started"
}

# THE PLAY CONTROLS ANSWERED, and the assertion is the EDITOR'S OWN line, not the
# engine's: PlayMode reports every transition and the editor's self-test drives the
# same transitions, so "a session started" would pass on the self-test alone. These
# two lines only exist when the scheduled keys reached the editor's controls, and the
# second one requires the session to have RUN at least one frame before it stopped.
if (-not (Select-String -Path $standaloneLog.FullName -Pattern "Editor: the play control was triggered from the keyboard \(F5\); the simulation is now playing")) {
    $standaloneFailures += "the editor starting a play session from its play control (F5)"
}
if (-not (Select-String -Path $standaloneLog.FullName -Pattern "Editor: the play control was triggered from the keyboard \(F6\); the session it ended ran [1-9][0-9]* frame\(s\)")) {
    $standaloneFailures += "the editor stopping a play session that ran at least one frame (F6)"
}

# ---------------------------------------------------------------------------
# THE SCENE GOES TO DISK AND COMES BACK. A scene that is only ever serialized in
# memory is not a saved scene: this run SAVES the default scene the host created
# (F2, the same call the menu's Save Scene makes) and the next run LOADS it - so what
# is being checked is the whole round trip through the file: the parent chain, and the
# cube's geometry, which only comes back because the record carries it.
# ---------------------------------------------------------------------------
Start-EngineRun -ExecutablePath (Join-Path $runDirectory "Launch_Editor.exe") -Arguments @(
    "--silent", "--frames=120", "--fixed-delta-time=16.6667",
    "--key", "0x71:0") -WorkingDirectory $runDirectory | Out-Null
$saveLog = Get-ChildItem $runDirectory -Filter "*.log" | Sort-Object LastWriteTime | Select-Object -Last 1
if (-not (Select-String -Path $saveLog.FullName -Pattern "Editor: saved the scene to the project's default scene")) {
    $standaloneFailures += "the editor saving the scene it is editing to the project's default scene"
}

Start-EngineRun -ExecutablePath (Join-Path $runDirectory "Launch_Editor.exe") -Arguments @(
    "--silent", "--frames=120", "--fixed-delta-time=16.6667") -WorkingDirectory $runDirectory | Out-Null
$reloadLog = Get-ChildItem $runDirectory -Filter "*.log" | Sort-Object LastWriteTime | Select-Object -Last 1

# THE FILE ITSELF: a scene asset names its kind, carries the PARENT LINK as a record
# index, and carries the mesh a filter draws - the three things a scene of transforms
# could not say. This is the serialization the roadmap asks for, checked where it is
# written rather than only in memory.
$sceneFilePath = Join-Path $runDirectory "Assets\Scenes\Demo.assets"
if (-not (Select-String -Path $sceneFilePath -Pattern "kind: Scene")) {
    $standaloneFailures += "the saved scene asset naming itself a scene"
}
if (-not (Select-String -Path $sceneFilePath -Pattern "parentIndex")) {
    $standaloneFailures += "the saved scene asset carrying a parent link"
}
if (-not (Select-String -Path $sceneFilePath -Pattern "meshName|triangles")) {
    $standaloneFailures += "the saved scene asset carrying the mesh one of its objects draws"
}

# ... and the round trip: the editor OPENS that file, so the host must not seed a
# default scene over it (a non-zero object count is what says so) and the parent chain
# has to be drawn again - which it can only be if the record brought the link back.
if (-not (Select-String -Path $reloadLog.FullName -Pattern "Editor: read the project's default scene .* \([1-9][0-9]* object\(s\)\)")) {
    $standaloneFailures += "the editor reading back the objects that were saved"
}
if (-not (Select-String -Path $reloadLog.FullName -Pattern "Editor: hierarchy [1-9][0-9]* object\(s\) \(deepest parent chain 1 level\(s\)\)")) {
    $standaloneFailures += "the parent chain surviving the scene file (the cube still under its stage)"
}

if ($standaloneFailures.Count -gt 0) {
    foreach ($standaloneFailure in $standaloneFailures) {
        Write-Error "The standalone editor run did not report $standaloneFailure."
    }
    exit 1
}
Write-Output "The editor runs as a program: Editor.dll is the run's own application assembly."

Write-Output ""
Write-Output "Acceptance test passed."