# 04 - f1 Migration Gap Analysis (deliverable d)

> **Historical report.** This document describes the tree as it was **before the runtime restructure** and is kept as a historical record; its module, project and path references are period evidence, not the current build surface. [07-runtime-restructure-report.md](07-runtime-restructure-report.md) records the current seven-module layout.

Scope: what must be completed before the as-is architecture can migrate to f1
(the reference target tree is reproduced in Appendix A). This is the only deliverable where f1 appears. As-is claims
are taken from code; module research docs were used as an index and re-checked where they drive a
conclusion.

## 1. Executive summary

**Verdict: feasible, but it is not a rename exercise.** f1 is a phase-and-ownership structure: a
PreInit/Init split inside the native library, a fixed managed library list, a render thread with a
submit handoff, a work thread plus a multithreaded physics path, and a RequestAppExit -> AppExit
chain. Six f1 nodes have no as-is mechanism at all (PreInit, InitRenderThread, InitWorkThread,
TryMultiThreadUpdate, SubmitToRenderThread, AppExit) and must be built; two more are data-driven in
a way f1's list is not; one is semantically inverted (physics vs scripts). The rest are renames,
moves or already-equivalent steps.

**No f1 name exists in first-party code.** Grep over Engine/Source returns zero hits for PreInit,
AppExit, RequestAppExit, InitThreadPool, InitWorkThread, InitRenderThread, SubmitToRenderThread,
TryMultiThreadUpdate, LoadEngineManagedLibrary, Assembly-CSharp, LaunchWindows (the only PreInit
hits are in vendored ICU). f1 is target vocabulary, not a partially adopted naming.

| # | f1 expectation | as-is reality | Evidence |
|---|---|---|---|
| M1 | Native library has PreInit and Init phases | One init entry runs paths -> settings -> logging -> platforms -> jobs -> profiler -> GameEngine::Initialize | Host/Engine/Src/EngineHost.cpp:309-456 |
| M2 | A library-list loader function loads the managed DLLs | Shell parses a YAML manifest, calls EngineHost_LoadAssembly per entry; entry 0 is the hostfxr bootstrap, the rest go through bridge slot 8 | Launch/Src/LaunchHost.cpp:676-689; Host/Engine/Src/Engine.cpp:477-504; Host/Dotnet/Src/DotnetHost.cpp:225-247 |
| M3 | IMGUI and Physics are separate managed DLLs | Neither project exists; IMGUI is UI/IMGUI/* inside Engine.Managed.UI, physics wrappers live inside Engine.Managed | glob Managed/**/*.csproj; Engine.Managed.UI/UI/IMGUI/; Engine.Managed/Physics/ |
| M4 | Render has a thread and a submit queue | No render thread; managed recording and native playback run on the frame thread; submit is VspRhi_EndFrame | Engine.cpp:582,676; RHI/Src/Rhi/RenderCore.cpp:19-25 |
| M5 | PhysicsUpdate precedes UpdateScript | Scripts update first, then fixed physics steps | Engine.cpp:580-581,171-196 |
| M6 | Shutdown -> RequestAppExit -> AppExit | Loop stops when Tick returns false (window close / Application::RequestExit bool / maxFrameCount); EngineHost_Shutdown does an ordered teardown | LaunchHost.cpp:697-705; EngineHost.cpp:468-525; Core/Src/Application.cpp:101-109 |

**Approximate scale.** 111 first-party .cpp and 123 .h under Engine/Source/Runtime (excluding
Managed), built as 12 static libraries into one shared library
(Host/Engine/EngineHost.vcxproj:41,75); 193 managed .cs across 6 library projects plus the game
project; 542 C exports (Interop/Src, CSHARP_EXPORT count); a 12-slot managed bridge
(Host/Dotnet/Public/DotnetHost/BridgeFunctions.h:76-102); 17 native + 8 managed projects in
VspEngine.slnx:5-96. Migration shape: roughly six S/M items (renames, phase seam, environment,
loader, exit chain, build choreography) and three L items (managed assembly split, work
thread/multithreaded physics, render thread), with the render thread last.

## 2. Reconciling the five known contradictions

**(a) DOTNET_ROOT is never set; the startup document is right and the managed-runtime document's
"SetEnvironment present" row is wrong.** The one setter, `PlatformMisc::SetEnvironmentVariableValue`
(Platforms/Src/PlatformMisc.cpp:65-71), has no call site in Engine/Source. Two stale comments claim
otherwise: Host/Dotnet/Src/DotnetHost.cpp:115-117 ("DOTNET_ROOT is set by the host") and
Host/Engine/Src/Engine.cpp:380-383 (says `Launch/Windows/LaunchPlatformWindows.cpp` owns it). That
file is absent from the tree; the only trace is a stale object under
Engine/Intermediate/Object/Debug_x64/Launch/ (build output, not architecture). hostfxr is found by
`get_hostfxr_path` with null parameters (DotnetHost.cpp:117), i.e. by nethost default probing after
nethost itself was loaded from the configured .NET root (DotnetHost.cpp:86-100). Consequence:
f1's SetEnvironment must be implemented, not renamed.

**(b) The native UI stack is dead code behind managed UI.** Confirmed, with one nuance.
`Render/UIRenderer`, the native DrawList-to-RHI converter, is compiled (Render/VspRender.vcxproj:79)
but never instantiated: only its own header, implementation and project entries reference the type
(Render/Src/UIRenderer.cpp:22,49; Render/Public/Render/UIRenderer.h:55). Native layout/immediate
frame services (UI/Src/UILayout.cpp:519; UI/Src/UiFrame.cpp:68) are reachable only through
`VspLayout_*`/`VspUI_*` exports (Interop/Src/UiExport.cpp:106-457), declared in managed code
(32 in Engine.Managed/UI/UiNativeApi.cs; 30 in Engine.Managed.UI/UiNativeBridge.cs) but the C#
wrappers `NativeUiLayout`/`NativeUiFrame` (UiNativeBridge.cs:175,202) have no callers outside that
file, and the engine's window pump never calls `PushPointerEvent`. The live UI is fully managed:
Engine.Managed.UI/UI/UiRenderer.cs:46 records geometry through the managed RHI layer. So the native
UI module is not a live backend on either side of the boundary.

**(c) Managed physics lives inside Engine.Managed.** Confirmed. The managed project set is
Engine.Managed, Engine.Managed.UI, Engine.Managed.Profiler, Editor, Engine.BuildTool, VspTests
(glob Managed/**/*.csproj) plus the game project - there is no Engine.Managed.Physics. Physics
wrappers are Engine.Managed/Physics.cs, Collider.cs, Rigidbody.cs and Physics/Particles.cs,
Physics/SoftBody.cs; the native physics exports are declared inside Engine.Managed. f1's
Engine.Managed.Physics.dll needs a new assembly plus a namespace move.

**(d) f1's Init order is physics-before-scripts; as-is runs scripts-before-physics.** Confirmed:
TickFrame calls `UpdateScripts()` then `UpdatePhysics()` (Engine.cpp:580-581), and the code
documents the choice as deliberate - scripts set velocities/forces that belong to this frame's
steps and the frame draws where bodies ended (Engine.cpp:154-159); `OnPhysicsUpdate` is dispatched
between steps (Engine.cpp:182-195). f1's Loop places PhysicsUpdate -> Update before UpdateScript,
i.e. steps would consume the previous frame's script writes. This is a semantic change (what a
script observes, what the first rendered frame contains), not a line reorder.

**(e) No render thread exists and RenderCore is a global unsynchronized command list.** Confirmed.
`RenderCore::Get()` is an EngineServices registry service (RHI/Src/Rhi/RenderCore.cpp:19-25), one per
process; the registry's contract is that services are not synchronized and a foreign-thread lookup
is only reported (Core/Public/Core/EngineServices.h:69-74). Managed RHI calls record into that one
command list on the frame thread and `IGraphics::RenderFrame()` plays it back and presents on the
same thread (Engine.cpp:676). A render thread must confront the unlocked `RenderCore`
(RHI/Public/RHI/RenderCore.h:27-52) and the EngineServices thread rule before a queue can exist.

## 3. f1 node-by-node mapping

Status: present / partial / renamed / absent. Work: rename-only / restructure / move / implement.
Line numbers are definition or call sites, not comments.

| f1 node | as-is equivalent (file:line) | status | concrete gap | required work |
|---|---|---|---|---|
| Launch.exe | Launch_Game.exe / Launch_Editor.exe; entry Launch/Src/Windows/LaunchEntry.cpp:31; manifest name compiled in (Launch_Game.vcxproj:70, Launch_Editor.vcxproj:70) | renamed | Two executables from one source set; f1 names one artifact | rename-only |
| LaunchWindows | Launch::RunLaunchHost, Launch/Src/LaunchHost.cpp:581 | partial | No platform seam; Win32 used directly and unguarded (LaunchHost.cpp:547,595,599) | rename-only, or extract a Windows entry |
| PreInit | absent as a phase; pre-work at LaunchHost.cpp:583-621 then EngineHost_Create (Host/Engine/Src/EngineHost.cpp:225-272) | absent | Create only copies POD config; no early phase boundary | implement |
| SetEnvironment | absent; setter exists with no callers (Platforms/Src/PlatformMisc.cpp:65-71) | absent | No environment is ever written (2a) | implement |
| LoadNativeLibrary | LaunchHost::LoadEngineHost, Launch/Src/LaunchHost.cpp:547-578: exe-adjacent probe, fallback search, six exports by name, abort if incomplete (564-576) | present | Hard-wired to "EngineHost.dll" and six symbol names | rename-only |
| Engine.Native.dll | Engine/Binaries/<cfg>/EngineHost.dll, the only DynamicLibrary (Host/Engine/EngineHost.vcxproj:41) | renamed | One DLL aggregates 12 static libs via an explicit link line (:75), Interop whole-archived (:78); no module DLL boundary (RUNTIME_API empty, Core/Public/Core/Defines.h:16) | rename-only if aggregation is kept; restructure if per-module DLLs are meant |
| Engine.Native.dll PreInit | absent; EngineHost_Create is context+config only (EngineHost.cpp:225-272); all setup in EngineHost_Initialize (309-456) | absent | Host cannot load the runtime and start subsystems later | implement |
| InitProfiler | Profiler::Get().Initialize(), EngineHost.cpp:403-406 (step 5, before RHI) | present | In Init, not PreInit; only allocates tables, publishes no zones (no profile-scope call sites; service at Profiler.cpp:182) | move (plus optional instrumentation) |
| PreInitRender | absent; render init is Engine.cpp:444-470 inside GameEngine::Initialize (factory, bindless override, Initialize, SetActiveBackend, extent publish) | absent | No pre-init; the renderer needs the window created at Engine.cpp:387 | implement (or drop the node) |
| PreInitPhysics | absent; PhysicsWorld is a lazy service (Physics/Src/PhysicsWorld.cpp:68-74) with engine.yaml policy read in its constructor (76-86); first touch Engine.cpp:373-378 | absent | No init function and nothing to pre-initialise | implement (explicit service construction) |
| LoadEngineManagedLibraryFromLibraryList | no such API; shell parses "assemblies:" (LaunchHost.cpp:125-244), queues EngineHost_LoadAssembly (EngineHost.cpp:274-306), hostfxr loads entry 0 (DotnetHost.cpp:164-223), slot 8 loads the rest (DotnetHost.cpp:225-247; NativeBridge.cs:168-231) | partial | List is data, not a loader function | restructure (native list API fed by the manifest) or rename-only (map the node onto the manifest loader) |
| Engine.Managed.dll | bootstrap assembly; type/method from engine.yaml (DotnetHost.cpp:181-192,257-263) | present | Loaded by hostfxr as entry 0, before Interop::Initialize | move |
| Engine.Managed.UI.dll | manifest entry (Launch/Manifests/game.manifest:5; editor.manifest:5) loaded via slot 8 | present | Order is data-driven; module bootstrap is IManagedModule.OnLoad (NativeBridge.cs:252) | move |
| Engine.Managed.IMGUI.dll | absent as an assembly; IMGUI is Engine.Managed.UI/UI/IMGUI/* (24 .cs files) | absent | No project, artifact or manifest entry | restructure (split assembly) |
| Engine.Managed.Physics.dll | absent as an assembly; wrappers in Engine.Managed (Physics.cs, Collider.cs, Rigidbody.cs, Physics/Particles.cs, Physics/SoftBody.cs) | absent | Same | restructure + move |
| Engine.Managed.Profiler.dll | present; editor.manifest:6 only | partial | Not loaded in the game run, which f1's list implies | restructure (unconditional) or document |
| LoadAssembly | hostfxr single-call bootstrap load (DotnetHost.cpp:257-263) plus AssemblyLoadContext.LoadFromAssemblyPath per entry (NativeBridge.cs:192-231) | renamed | No other host-callable assembly load than EngineHost_LoadAssembly per manifest path | rename-only |
| Assembly-CSharp.dll | GameAssembly.dll (Assembly/Assembly.csproj:12; game.manifest:6; VspPaths.yaml:29 gameAssemblyFileName) | renamed | Name is load-bearing in config and artifact lists | rename-only (choreography) |
| Init | EngineHost_Initialize, EngineHost.cpp:309-456 | partial | One combined phase; no split from PreInit, no named sub-steps | restructure |
| Engine.Native.dll Init | same function; no per-phase exported entry | absent | f1's second Init level has no ABI | implement (export or internal split) |
| InitInputAndRawInput | absent; InputManager first touched at Engine.cpp:412-420 (window handle, cursor lock policy, scripted mouse); raw input only from managed Input.SetRawInputEnabled (Interop/Src/Input.cpp:104-106; NativeExport.cpp:161-163) | absent | No input init; raw input capability only probed and logged (Engine.cpp:425-428) | implement |
| InitThreadPool | JobSystem::Get().Initialize(jobs.workerCount), EngineHost.cpp:392-398; workers at Core/Src/Jobs.cpp:245 | present | In Init (step 3), not PreInit; nothing is ever submitted (Submit/WaitForAll have no callers) | move (plus wire clients in S7) |
| InitWorkThread | absent; only std::thread uses in the runtime are job workers (Jobs.cpp:59,245); main-thread queue pumped in TickFrame (Engine.cpp:556) | absent | No work thread and nothing for it to do | implement |
| InitRender | partial: renderer created and initialized inside GameEngine::Initialize (Engine.cpp:444-470) | partial | No named init step in the host sequence | move |
| InitRenderThread | absent; no thread creation outside Core/Src/Jobs.cpp:59,245 (grep over Engine/Source/Runtime) | absent | No render thread, queue or fences | implement (largest item) |
| InitPhysics | absent; lazy singleton (PhysicsWorld.cpp:68-74) with engine.yaml policy (76-86) | absent | Nothing to call; construction happens inside GameEngine::Initialize logging (Engine.cpp:373-378) | implement |
| InitEngineManagedAndAssembly | partial: ScriptBackend::Initialize (Engine.cpp:483-491), Interop::Initialize (496), remaining assemblies in order (498-504), CreateAllScriptInstances (509-513), CallScriptInit/OnInit loop (521-534); OnStart deferred to first update (ScriptHost.cpp:208-221); IGameModule.OnGameLoad lazy on first script-type query (NativeBridge.cs:346-394) | partial | No single named step; game init is a side effect of a type-count query | restructure |
| Loop | shell loop `while (api.Tick(host))`, LaunchHost.cpp:697-702 -> EngineHost_Tick EngineHost.cpp:458-466 -> GameEngine::TickFrame Engine.cpp:544-756 | present | Loop lives in Launch.exe; f1 draws it under LaunchWindows, which matches | rename-only |
| Tick | GameEngine::TickFrame, Engine.cpp:544-756; returns IsRunning (755) | present | Tick mixes frame open, input, time, scripts, physics, render, capture, late update | restructure |
| ProcessInputAndRawInput | partial: BeginFrame opens the input window (Engine.cpp:92), WindowHost::Update pumps messages (Engine.cpp:569; Host/Engine/Src/WindowHost.cpp:64-82), raw events handled at Platforms/Src/Windows/WindowsWindow.cpp:844-894, edges cleared in EndFrame (Engine.cpp:108) | partial | No named step; input accumulates implicitly | rename-only/restructure |
| UpdateTime | present but fused: `Time::Get().AdvanceFrame(TickFrameTimer())` inside UpdateScripts, Engine.cpp:148 | partial | Not a top-level loop step; owned by script update | move |
| PhysicsUpdate | present: Engine.cpp:171-196, called at 581; fixed-step accumulator with per-step AdvanceFixedStep (188) and UpdateAllScriptsPhysics (193) | present | After scripts (2d); single-threaded | restructure (order) |
| Update | absent as a node; nearest is UpdateScripts/UpdatePhysics | absent | f1 nests Update under PhysicsUpdate (physics-owned game update); no such layer | implement or re-map |
| TryMultiThreadUpdate | absent; plain while loop (Engine.cpp:182-195); no job ever submitted | absent | Needs a job client and body partitioning | implement |
| UpdateScript | ScriptHost::UpdateAllScripts, Interop/Src/ScriptHost.cpp:208-221, called Engine.cpp:580; also UpdateAllScriptsLate (223-238; Engine.cpp:685) | present | Extra OnLateUpdate hook not in f1; order changes if physics moves first | restructure |
| Start | CallScriptStart guarded once per instance (ScriptHost.cpp:153-172) from UpdateAllScripts:218 | present | None | rename-only |
| Tick (script) | CallScriptUpdate ScriptHost.cpp:174-181 via UpdateAllScripts:219 | present | None | rename-only |
| PhysicsTick | UpdateAllScriptsPhysics ScriptHost.cpp:240-255, per fixed step Engine.cpp:193-194 | present | Dispatch order changes with 2d | restructure |
| Render | RunRenderFrame Engine.cpp:203-206 -> ScriptHost::CallRenderFrame (ScriptHost.cpp:257-260) -> bridge slot 7 (DotnetHost.cpp:211); then IGraphics::RenderFrame (Engine.cpp:676) presents | present | Recording and playback fused on one thread | restructure |
| SubmitToRenderThread | absent as a handoff: managed Submit() is VspRhi_EndFrame; playback is same-thread RenderFrame (Engine.cpp:676) | absent | No queue, fence handoff or wake-up | implement |
| Shutdown | shell Shutdown+Destroy (LaunchHost.cpp:704-705); EngineHost_Shutdown EngineHost.cpp:468-525; Destroy 527-539 | present | No exit-notification phase; fixed reverse teardown | restructure |
| RequestAppExit | partial: Application::RequestExit clears a static bool (Core/Src/Application.cpp:106-109); GameEngine::RequestExit sets bExitRequested and forwards (Engine.cpp:777-784) but has no caller in the tree | partial | No request object/reason; no guarantee shutdown runs before process exit | implement |
| AppExit | absent; no symbol/string in Engine/Source; no shutdown slot in the 12-slot bridge (BridgeFunctions.h:76-102); OnGameUnload reached through ReleaseRenderPipeline inside the destructor (Engine.cpp:240; NativeBridge.cs:585-596) | absent | No AppExit contract | implement |

## 4. Gap analysis by migration theme

**4.1 Artifact, module naming and boundaries.** Exists: one native shared library + 12 static
libraries; flat run directory; names are configuration in one file (VspPaths.yaml:21-134,
`engineAssemblyFileName`:28, `gameAssemblyFileName`:29, `stageFiles`:107-134) and asserted again by
the verifier (Engine/Tools/Build/VerifyVisualStudioBuild.ps1:510-535); managed outputs are flat with
no TFM/RID/configuration suffix (Engine/Source/Runtime/Managed/Managed.Build.props:37-58). Missing:
any per-module native DLL boundary - `RUNTIME_API` is empty (Core/Public/Core/Defines.h:16), the only
exports are six `EngineHost_*` plus 542 `Vsp*_*`, and Interop is whole-archived because nothing
inside the DLL references its exports (EngineHost.vcxproj:78). Read literally, f1's children of
Engine.Native.dll are phases, not DLLs, so the cheapest honest target is one native image with an
internal phase split (decision B1). Blockers: the name is load-bearing in LaunchHost.cpp:547-578,
EngineHost.vcxproj:74-78, VspPaths.yaml stageFiles, StageRuntime.ps1, the verifier list, and the
`DllImport("EngineHost")` literal in 24 managed files - one missed site yields a run directory that
builds but does not launch.

**4.2 PreInit vs Init phase split.** Exists: one init entry doing everything including constructing
GameEngine (EngineHost.cpp:309-456), and a pre-init-ish Create that only allocates and copies config
(225-272); managed runtime creation happens inside GameEngine::Initialize (Engine.cpp:483-534), so it
cannot be a PreInit concern today. Missing: any seam separating "runtime is loaded" from
"subsystems are running". The header documents a dependency order
(Host/Engine/Public/EngineHost/EngineHost.h:114-117) the code does not follow: "Event" is a log line
(EngineHost.cpp:400-401), "Resource" is a log line (408-412), and RHI/World/Physics/Render have no
init call (lazy EngineServices singletons). Blockers: lazy construction means phases are either
explicit constructors (ordering and cost become observable) or documented no-ops; f1 does not say
which.

**4.3 Managed library-list loader vs manifest.** Exists: a data-driven list - private YAML subset
(LaunchHost.cpp:125-244), entry 0 bootstrap (DotnetHost.cpp:164-223), entries 1..n via slot 8 in
order into one AssemblyLoadContext with dedup and one Resolving handler (DotnetHost.cpp:225-247;
NativeBridge.cs:192-321), per-assembly `IManagedModule.OnLoad` reflection-discovered
(NativeBridge.cs:239-260). Missing: a loader function in the native library, a fixed code list, and
the two f1 assemblies that do not exist. Also no list validation before the runtimes are up
(EngineHost_LoadAssembly only queues pre-init: EngineHost.cpp:274-306). Blockers: the list is also
the load-order contract and the bootstrap identity is configuration (engine.yaml scripting.*); the
honest option is a list-loader API fed by the manifest, not a hard-coded list.

**4.4 Render thread and submit queue.** Exists: single-threaded record-then-play. Managed code
records into the process-wide `RenderCore` (RHI/Src/Rhi/RenderCore.cpp:19-25,93-128,155-176) on the
frame thread; `Submit()` is `VspRhi_EndFrame`; the backend then runs `IGraphics::RenderFrame()`
and presents on the same thread (Engine.cpp:676); frame open is Engine.cpp:91-92. Missing: thread,
queue, handoff, fences, and thread safety for `RenderCore`, which is shared with other producers and
whose registry does not synchronize services (Core/Public/Core/EngineServices.h:69-74). Blockers:
no double-buffer or ownership protocol in `RenderCore`; managed recording is immediate so a queue
would have to own command storage across frames; present/swapchain policy is same-thread; no
thread-affinity contract for the 542 P/Invoke calls that touch graphics. Largest and riskiest stage;
the only f1 node that is genuinely a new subsystem.

**4.5 Thread pool / work thread and multithreaded physics.** Exists: a real pool with N workers
(Core/Src/Jobs.cpp:59,245; count from engine.yaml at EngineHost.cpp:392-398) and a main-thread queue
drained in TickFrame (Engine.cpp:556). It has no clients: Submit/SubmitMainThread/WaitForAll are
never called. Missing: a work thread, TryMultiThreadUpdate, partitioning of bodies or script
instances, a determinism story; the physics step is serial (Engine.cpp:182-195). Blockers: parallel
physics needs island/partition support and a deterministic merge order; parallel script update is
unsafe because the managed layer has no frame-thread assertion and uses shared static scratch
buffers. The unused pool is both an advantage (no behaviour to preserve) and a risk (its first real
client is also its first validation).

**4.6 Input / init ownership.** Exists: lazy input service; window handle and cursor policy injected
at Engine.cpp:412-420; raw-input availability logged (425-428); managed code enables raw input on
demand (Interop/Src/Input.cpp:104-106). Per-frame input is the Win32 pump inside the frame
(WindowHost.cpp:64-82), edges cleared in EndFrame (Engine.cpp:108). Missing: an InitInputAndRawInput
step and a startup raw-input policy; also synthetic acceptance input posts real window messages into
the same pump (Engine.cpp:584-671) and is a second producer any reordering must preserve. Blockers:
registration is per window and currently on demand (Platforms/Src/PlatformMisc.cpp:600-640);
enabling it at init changes the input capability every run observes before any script runs - a
behaviour change needing sign-off, not a silent phase move.

**4.7 Shutdown / AppExit chain.** Exists: deterministic reverse teardown in one function
(EngineHost.cpp:468-525: GameEngine dtor -> ScriptBackend::Shutdown -> Profiler/JobSystem -> logging
-> EngineServices::ShutdownAll -> Platforms::Unregister), idempotence flag (471-475), shell
Shutdown+Destroy+FreeLibrary (LaunchHost.cpp:704-706). Stop is a bool (Application.cpp:106-109) plus
the uncalled GameEngine::RequestExit (Engine.cpp:777-784). Missing: RequestAppExit -> AppExit - no
reason, ordering guarantee, or managed notification beyond `OnGameUnload` reached through
ReleaseRenderPipeline (Engine.cpp:240; NativeBridge.cs:585-596), and no shutdown slot in the bridge.
Blockers: the bridge is position-indexed with only a ">= 12 slots" check (DotnetHost.cpp:167-171)
while managed always writes 12 (NativeBridge.cs:133-152); extending it means bumping
scripting.bridgeFunctionCount in engine.yaml and both writers, which must happen before, not during,
f1 node renaming.

**4.8 Editor path (f1 has no editor node).** Exists: a second executable and manifest
(Launch/Manifests/editor.manifest:3-7) loading Engine.Managed.Profiler.dll and Editor.dll last; the
editor assembly provides the `IGameModule` implementation (Engine/Source/Runtime/Managed/Editor/EditorGameModule.cs:27)
and calls `Application.RequestExit()` from its menu (EditorApplication.cs:1000-1004); it also triggers
managed self-tests a game run never runs. Missing: any f1 home for this; read literally f1 collapses
the editor into the game path. Blockers: the editor is the only consumer of several managed seams
(IEditorPanel, ISceneAssetCodec, self-test loading), so retiring its node means a third load list or
moving those responsibilities - a decision required before the build graph is finalized.

**4.9 Build-system coherence.** Exists: a working VS solution (VspEngine.slnx:5-96), one props file
owning output layout (MSBuild/VspEngine.props:61,79,112-113), a de-facto build/verify entry that
builds, asserts the run directory and smoke-runs Launch_Game.exe
(VerifyVisualStudioBuild.ps1:510-535,609-655), and a staging script invoked from EngineHost
(EngineHost.vcxproj:85-87). Missing: a coherent second build description - every module has a
CMakeLists.txt but the top-level CMakeLists.txt and CMake/ directory are absent, `vsp_add_module` /
`vsp_add_managed_project` are undefined, and Core has no CMakeLists.txt, so CMake cannot configure
from the tracked tree. The two descriptions also disagree on the static-library output directory
(VspEngine.props:112 vs the leftover Engine/Binaries/<cfg>/lib from the last CMake configure).
Blockers: f1 renames touch the build graph in five places (project TargetName, props OutDir,
stageFiles, StageRuntime.ps1, verifier list); until one story is authoritative every rename is a
multi-file change with no single source of truth.

## 5. Preconditions / blockers (ranked)

Severity C = blocks the migration from starting or makes it unverifiable; H = wrong behaviour or an
unmaintainable half-migration; M = choreography that must not be forgotten.

- **B1 (C) Decide whether Engine.Native.dll keeps internal static aggregation.** f1's children are
  phases, not modules, but the name change invites a per-module split. If skipped: the team either
  spends the budget creating 12 DLL boundaries (needs `RUNTIME_API` exports, redistribution of 542 C
  exports, load order, removal of /WHOLEARCHIVE) for no f1 node, or renames and later discovers the
  implied boundaries. Evidence: EngineHost.vcxproj:75,78; Defines.h:16.
- **B2 (C) Introduce the PreInit/Init seam before renaming.** All init is in one function
  (EngineHost.cpp:309-456) and the documented order already lies (EngineHost.h:114-117 vs
  EngineHost.cpp:400-412). If skipped: PreInit is faked by comments and every later stage piles into
  a function that maps to no node.
- **B3 (C) Build the render-thread/queue subsystem, or explicitly drop that f1 node.** No render
  thread; `RenderCore` is an unsynchronized process-global command list (RenderCore.cpp:19-25;
  EngineServices.h:69-74). If skipped while claiming f1: the target diagram is false and a later
  thread will race the command list. If attempted too early: no phase seam or teardown fix exists to
  recover from a hung frame.
- **B4 (C) Fix script teardown and handle lifetime before a long-lived branch.**
  `ScriptHost::Shutdown` iterates forward while `DestroyScriptInstance` removes the current element
  (Interop/Src/ScriptHost.cpp:267-274 with 183-206), so with N>1 instances roughly half never get
  `OnDestroy`/`GCHandle.Free`; `GetInstanceFromHandle` accepts any pointer and double-destroy is
  guarded only by the native table (NativeBridge.cs:643-650). If skipped: repeated editor sessions
  and reload work leak managed and native state and the leak is misattributed to the new phases.
- **B5 (H) Split the managed assemblies f1 names.** Create Engine.Managed.Physics (move
  Physics.cs/Collider.cs/Rigidbody.cs/Physics/*, same P/Invoke surface) and Engine.Managed.IMGUI (move
  UI/IMGUI/*). If skipped: the library list cannot contain five real assemblies and two names are
  invented.
- **B6 (H) Add the library-list loader without breaking order/bootstrap.** The manifest is the
  ordering contract and bootstrap identity is config (engine.yaml scripting.*). If skipped and a
  hard-coded list is introduced: the editor path and the bootstrap rules break and load order
  becomes a code change.
- **B7 (H) Implement SetEnvironment instead of renaming it.** DOTNET_ROOT is never set
  (PlatformMisc.cpp:65-71) and the stale comments point at a deleted file. If skipped: f1's first
  PreInit step is empty and the shipped runtime is not actually enforced.
- **B8 (H) Decide the physics/script order change as semantics.** scripts-then-physics is deliberate
  (Engine.cpp:154-159,580-581). If skipped: a script that sets velocity on frame N is simulated on
  frame N today and on frame N+1 after migration, and the first rendered frame changes.
- **B9 (H) Make one build story authoritative and enumerate rename touch-points.** CMake cannot
  configure while the verifier asserts hard-coded artifact names
  (VerifyVisualStudioBuild.ps1:510-535). If skipped: renames break the build or verifier silently,
  and no stage can prove "the run directory is complete".
- **B10 (H) Validate the job system before adding the work thread.** The pool is initialised but
  never submitted to (Core/Src/Jobs.cpp:349-511 have no callers; Engine.cpp:556 only pumps). If
  skipped: InitWorkThread/TryMultiThreadUpdate sit on an unvalidated scheduler and partition bugs
  are diagnosed against a pool that has never run a workload.
- **B11 (M) Extend or wrap the 12-slot bridge for AppExit.** Position-indexed, ">= 12" check
  (DotnetHost.cpp:167-171), managed writes 12 (NativeBridge.cs:133-152). If skipped: AppExit becomes
  a side-channel flag, exactly what f1's chain replaces.
- **B12 (M) Decide and encode the editor's fate.** Second manifest, second executable, own module
  (editor.manifest:3-7; EditorGameModule.cs:27). If skipped: the migration deletes the editor by
  accident or leaves an unmapped node.
- **B13 (M) Quarantine the dead native UI stack before the module split.** `Render/UIRenderer` is
  never instantiated and the `VspUI_*`/`VspLayout_*` exports have no live consumer (UIRenderer.cpp:22;
  UiExport.cpp:106-457; UiNativeBridge.cs:175,202). If skipped: a future module split treats VspUI as
  a module with a consumer it does not have, and an IMGUI assembly split is built on dead plumbing.

## 6. Ordered migration plan

Each stage: change, verification gate, rollback risk. Gates are static checks plus the existing
smoke run; no new test infrastructure is assumed.

- **S0 - Characterize and freeze (S, low).** Capture the run-directory artifact list, the load
  sequence, one frame's call order and the script lifecycle order; write the section-7 "do not
  change" list. Gate: baseline reproducible via VerifyVisualStudioBuild.ps1:609-655. Rollback: none.
- **S1 - Rename artifacts and update every touch-point in one change (M, medium).** Launch_Game.exe ->
  Launch.exe (name the editor artifact at the same time), EngineHost.dll -> Engine.Native.dll,
  GameAssembly.dll -> Assembly-CSharp.dll. Touch list: vcxproj TargetName/ImportLibrary/MapFileName
  (EngineHost.vcxproj:74-77), LaunchHost.cpp:547-578 name and six symbols, EngineHost.h:105-129,
  VspPaths.yaml:107-134, StageRuntime.ps1, VerifyVisualStudioBuild.ps1:510-535, the 24
  `DllImport("EngineHost")` copies, both manifests. Gate: build + verifier + smoke run. Rollback:
  medium - wide blast radius, must be one commit.
- **S2 - Introduce the native PreInit/Init seam (M, medium, depends S1).** Split
  EngineHost_Initialize: PreInit = paths + engine.yaml + logging + platforms + profiler; Init = jobs +
  renderer + script backend + interop + assemblies + script instances. Keep the current order and
  behaviour; only the boundary is new. Gate: identical startup log sequence and smoke frames; header
  order corrected (EngineHost.h:114-117). Rollback: low - behaviour unchanged.
- **S3 - Implement SetEnvironment (S, low, depends S2).** Decide variables (at minimum DOTNET_ROOT to
  the configured runtime root), call PlatformMisc.cpp:65-71, delete the stale comments
  (DotnetHost.cpp:115-117; Engine.cpp:380-383). Gate: a machine without DOTNET_ROOT still loads the
  shipped runtime; log the resolved root. Rollback: low.
- **S4 - Add the library-list loader (M, medium, depends S2).** A native
  LoadEngineManagedLibraryFromLibraryList entry consuming the accepted list while keeping entry-0
  hostfxr bootstrap and slot-8 ordering; manifest remains the input. Gate: same assemblies, order
  and IManagedModule.OnLoad counts. Rollback: medium - bootstrap identity is config-driven; keep a
  fallback path.
- **S5 - Split Engine.Managed.Physics and Engine.Managed.IMGUI (L, high, depends S4).** New projects
  with the same P/Invoke surface, namespaces moved, solution + manifests + staged/verified artifact
  lists extended. Gate: managed self-tests load; the list has five assemblies in f1 order; game and
  editor manifests both list them. Rollback: high - assembly identity and order are load-bearing.
- **S6 - Move PhysicsUpdate before UpdateScript (M, high, depends S2).** Reorder the fixed-step
  accumulator ahead of script update, keep OnPhysicsUpdate between steps and OnLateUpdate after
  present. Gate: fixed-delta runs are deterministic and a capture with no physics-dependent script
  is unchanged. Rollback: high - semantic change; keep a config switch for one release if possible.
- **S7 - Wire the work thread and TryMultiThreadUpdate (L, high, depends S5, S6, B10).** Give the
  pool its first client: partition physics substeps (or script instances), add the f1
  TryMultiThreadUpdate gate with a serial fallback. Gate: serial and multithreaded runs agree on a
  deterministic fixed-delta scene; the profile shows pool usage. Rollback: high.
- **S8 - Implement RequestAppExit -> AppExit (M, medium, depends S2, B11).** A request carrying a
  reason and exit code, delivered to managed code through a bridge extension; the loop stops only
  after AppExit returns; window-close and maxFrameCount paths stay. Gate: managed code can stop a run
  and the full teardown (EngineHost.cpp:468-525) and OnGameUnload still execute. Rollback: medium -
  bridge contract changes.
- **S9 - Render thread and submit queue (L, very high, depends S2, S4, S8, B3).** Give RenderCore a
  per-frame owned command store with a handoff, make SubmitToRenderThread the only cross-thread call,
  keep present on the render thread with the existing swapchain/frame-in-flight discipline, and
  preserve OnLateUpdate ordering relative to present. Gate: identical pixels against the S6 capture;
  no EngineServices foreign-thread reports; clean shutdown with the thread idle. Rollback: very high
  - last stage, behind a configuration switch.
- **S10 - Decide and encode the editor path (M, medium, depends S1, S4, S5).** Either add an editor
  entry to the target or retire the second executable and move its seams. Gate: both (or the single)
  application path builds, stages and runs. Rollback: medium.
- **S11 - Build-graph and documentation closure (M, low, depends all).** One build story (remove or
  restore CMake - a decision, not a build), update the verifier artifact list, record the final load
  order. Gate: fresh clone builds; verifier passes. Rollback: low.

Dependency spine: S1 -> S2 -> {S3, S4, S6, S8} -> {S5 -> S7} -> S9. S8 precedes S9 because the render
thread needs the shutdown path AppExit defines.

## 7. Invariants to preserve

1. **C ABI.** Exactly six EngineHost_* exports, POD-only parameters, UTF-8 caller-owned strings read
   only for the call, no STL/classes/exceptions across the boundary
   (Host/Engine/Public/EngineHost/EngineHost.h:17-26,105-129). The 542 CSHARP_EXPORT names and their
   `__cdecl` signatures are a binary contract with 24 managed DllImport files (InteropExport.h:7).
2. **12-slot managed bridge.** Slot order and meaning (BridgeFunctions.h:76-102;
   DotnetHost.cpp:194-215; NativeBridge.cs:133-152), the ">=12 slots and all non-null" check
   (DotnetHost.cpp:167-171,217-221), and config-driven bootstrap identity (engine.yaml scripting.*).
3. **Manifest format and load order.** YAML subset, required `assemblies:` sequence, exe-directory
   resolution, entry 0 as hostfxr bootstrap, entries 1..n in order into one AssemblyLoadContext,
   path dedup (LaunchHost.cpp:125-244,676-689; DotnetHost.cpp:225-247; NativeBridge.cs:192-231).
4. **Config files and the no-defaults rule.** VspPaths.yaml required keys
   (Resource/Src/VspPaths.cpp:190-208, artifact names :196-197), engine.yaml typed settings, render.yaml
   policy, the hard-coded VspPaths.yaml bootstrap name. No built-in path defaults may return.
5. **One service instance per process and reverse teardown.** EngineServices owns creation,
   destruction and thread ownership (Core/Public/Core/EngineServices.h:79-145); ShutdownAll destroys
   in reverse creation order at the host's chosen point (EngineHost.cpp:506-524).
6. **Frame order (until S6 changes it explicitly).** BeginFrame opens command list + input window;
   window pump; Time::AdvanceFrame; scripts (Start then Update); fixed physics steps with
   OnPhysicsUpdate; managed render recording; native RenderFrame present; OnLateUpdate after present;
   EndFrame clears input edges (Engine.cpp:79-109,138-215,544-756). Synthetic input is injected into
   the real message pump (Engine.cpp:584-671).
7. **Script lifecycle order.** IManagedModule.OnLoad per assembly at load; IGameModule.OnGameLoad
   lazily at the first script-type query; CreateInstance; OnInit after the whole scene exists; OnStart
   once before the first OnUpdate; OnUpdate per frame; OnPhysicsUpdate per fixed step; OnLateUpdate
   after present; OnDestroy + GCHandle.Free on destroy (NativeBridge.cs:239-260,346-394,463-560;
   ScriptHost.cpp:153-221,240-255; Engine.cpp:509-534).
8. **Input edge semantics.** Per-frame pressed/released edges cleared once in EndInputFrame; mouse
   delta/wheel cleared with them; bounded typed-character ring; raw input only for relative mouse
   deltas; cursor recentre after readers; resize coalescing on WM_ENTERSIZEMOVE/WM_EXITSIZEMOVE
   (Engine.cpp:79-109; Core/Public/Core/Input/InputManager.h:139,240; WindowsWindow.cpp:660-671,844-894).
9. **One-image static linking.** All runtime static libs link into the single native image with
   LinkLibraryDependencies=false and Interop whole-archived (EngineHost.vcxproj:75,78,103-174); the
   "one image, one service table, one AssemblyLoadContext, one managed bridge copy" property
   (NativeBridge.cs:115-152) must hold whatever the artifact is called.
10. **Flat run directory.** Managed outputs keep no TFM/RID/configuration suffix
    (Managed.Build.props:37-58) and land beside the executables; the verifier's required files remain
    the definition of a complete run (VerifyVisualStudioBuild.ps1:510-535).
11. **Shutdown idempotence and order.** `bShutdown` guards double shutdown; Destroy calls Shutdown
    when needed; log backends unregister before the output-device registry dies
    (EngineHost.cpp:468-539).

## 8. What f1 does NOT specify (decisions still needed)

1. **Engine.Native.dll internal aggregation.** f1 lists phases, not module DLLs; keep one image
   (recommended - preserves invariant 9) or split. This is B1.
2. **Where the loop lives.** f1 draws Loop under LaunchWindows (shell) but Init under the native
   library; as-is the loop is in the shell and the frame in the library. Keep the shell loop and map
   Loop to it, or add a native run loop (new ABI).
3. **PreInit vs Init content.** f1 names profiler/render/physics for PreInit and
   input/threadpool/workthread/render/physics for Init - render and physics appear on both sides.
   What PreInitRender/PreInitPhysics do that InitRender/InitPhysics do not is undefined.
4. **What SetEnvironment sets.** DOTNET_ROOT is the obvious candidate; also whether it sets path
   variables for the run directory.
5. **The list/assembly-load split.** f1 puts the five-library load in PreInit and
   InitEngineManagedAndAssembly in Init, but the bootstrap assembly is the hostfxr root and cannot be
   loaded before the runtime init it belongs to; which node owns it is undefined.
6. **Launchers and the editor.** f1 names one Launch.exe and no editor; as-is has two executables and
   an editor module.
7. **AppExit shape.** Callback, event or return value; who calls it; whether RequestAppExit is
   synchronous or deferred to the loop.
8. **TryMultiThreadUpdate scope.** Physics, scripts, or both; and how determinism is guaranteed.
9. **The Update node.** f1 nests Update under PhysicsUpdate; as-is has no such layer. Map Update to
   the script update (accepting the order question) or introduce a physics-owned update.
10. **The omissions.** f1 says steps are omitted. The as-is omissions are window creation,
    device/renderer creation, scene construction by the game assembly, self-tests and acceptance
    automation; where they belong (PreInit, Init or loop) must be decided.

## 9. Rejected migration options

**R1 - Rename-only (rename artifacts, declare f1 satisfied).** Rejected: renaming cannot create
PreInit/Init (B2), the render thread (B3), the work thread (S7), AppExit (B11) or the two missing
assemblies (B5); it leaves physics/scripts inverted relative to f1 (2d) and the managed list
data-driven (B6), and it makes the migration's own documentation false. Renaming remains required -
as S1, not as the migration.

**R2 - Big-bang.** Rejected: the changes interact (the render thread needs the phase seam and the
exit chain; the assembly split needs the loader; the physics reorder needs teardown fixed), so a
single landing has no verification gate between structures. The test surface is a smoke run plus
static assertions (VerifyVisualStudioBuild.ps1:609-655), which cannot distinguish a hung render
thread from a slow frame; and the ScriptHost/GCHandle defects (B4) would surface only under repeated
long runs, after the big-bang has already landed.

**R3 - Per-module native DLL split first.** Rejected: it needs an export/ABI perimeter that does not
exist (`RUNTIME_API` empty, Defines.h:16), repartitions 542 C exports, changes link/WHOLEARCHIVE
behaviour, and delivers no f1 node - f1's children are phases. Highest cost, least target fit.

**R4 - Move the loop into the native library.** Rejected for now: it inverts the current ownership
(the shell owns the lifecycle, LaunchHost.cpp:664-707) and needs a new tick/exit ABI; f1 does not
clearly require it. Revisit after AppExit exists.

**R5 - Keep data-driven loading and just document it as f1's loader node.** Rejected as the end
state (the node is a loader function) but acceptable as the mechanism: the manifest can remain the
input to a list loader (S4), preserving invariant 3.

**R6 - Delete the editor to match f1.** Rejected without an explicit product decision: the editor is
the only consumer of several managed seams and of the profiler assembly, and dropping it removes
capability f1 merely does not draw.

## 10. What must be completed before migration is done

In dependency order: (1) artifact/load-order naming lands as one controlled change with a single
source of truth (S1, B9); (2) the native library exposes a real PreInit/Init seam and the header's
documented order matches the code (S2, B2); (3) SetEnvironment actually establishes the shipped
runtime environment (S3, B7); (4) the managed library list is loaded by a native list-loader that
still honours manifest order and bootstrap identity (S4, B6); (5) Engine.Managed.Physics.dll and
Engine.Managed.IMGUI.dll exist as real assemblies in that list (S5, B5, B13); (6) the loop order
matches f1 with the physics/script reorder decided and documented (S6, B8); (7) the job system has a
real client and the f1 work-thread/multithreaded update path exists with a serial fallback (S7,
B10); (8) RequestAppExit/AppExit exists as a contract with the full teardown and managed unload
still executed (S8, B11); (9) the render thread and submit queue exist as the only cross-thread
graphics boundary with RenderCore made thread-safe (S9, B3); (10) the lifetime defects that a
long-lived migration would expose are fixed - the ScriptHost teardown skip, the freed-GCHandle path,
and unguarded managed lifecycle entry points - because otherwise every stage's verification is
polluted by leaks (B4); and (11) the editor path is mapped into the target or explicitly retired
(S10, B12).

Until (1)-(11) hold, the repository is "as-is with f1 vocabulary" at best. After only S1-S2 the
honest statement is "renamed artifacts and an init seam", which is exactly what R1 rejects. The
migration is complete only when the f1 tree is true node by node as a *behavioural* structure, not
as a naming convention.


## Appendix A - f1 reference target structure (verbatim)

```
Launch.exe
|- LaunchWindows
    |- PreInit
        |- SetEnvironment
        |- LoadNativeLibrary
            |- Engine.Native.dll
                |- PreInit
                    |- InitProfiler
                    |- PreInitRender
                    |- PreInitPhysics
        |- LoadEngineManagedLibraryFromLibraryList
            |- Engine.Managed.dll
            |- Engine.Managed.UI.dll
            |- Engine.Managed.IMGUI.dll
            |- Engine.Managed.Physics.dll
            |- Engine.Managed.Profiler.dll
        |- LoadAssembly
            |- Assembly-CSharp.dll
    |- Init
        |- Engine.Native.dll
            |- Init
                |- InitInputAndRawInput
                |- InitThreadPool
                |- InitWorkThread
                |- InitRender
                    |- InitRenderThread
                |- InitPhysics
        |- InitEngineManagedAndAssembly
    |- Loop
    |- Shutdown
        |- RequestAppExit
            |- AppExit

Loop Phase Detail:
|- Tick
    |- ProcessInputAndRawInput
    |- UpdateTime
    |- PhysicsUpdate
        |- Update
            |- TryMultiThreadUpdate
    |- UpdateScript
        |- Start
        |- Tick
        |- PhysicsTick
    |- Render
        |- SubmitToRenderThread
```

The note accompanying the reference states that the diagram summarizes the startup sequence only and
that some steps are omitted; section 8 records the steps the reference leaves underspecified.
