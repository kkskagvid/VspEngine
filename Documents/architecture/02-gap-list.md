# 02 - As-Is Gap List (VspEngine)

> **Historical report.** This document describes the tree as it was **before the runtime restructure** and is kept as a historical record; its module, project and path references are period evidence, not the current build surface. [07-runtime-restructure-report.md](07-runtime-restructure-report.md) records the current seven-module layout.

This is deliverable (b): the normalized gap list for the **as-is** architecture. It merges section 8 of the six module research documents under `docs/architecture/modules/` and keeps every originating gap ID (`G-<MOD>-nn`) inline so evidence stays traceable. The code remains the only authority: every entry cites code locations, and where a module document's claim disagreed with the code that disagreement is resolved in section 5.

Scope rule: this document describes the current repository only. It does not reference or recommend the f1 target structure; migration is deliverable (d).

## 1. Summary statistics

### 1.1 By severity

| Severity | Count | % of 74 | Meaning used here |
|---|---:|---:|---|
| Critical | 6 | 8.1% | Data loss, silent misbehavior, process-killing defect, or an ABI/lifetime fault that forces a fix before any structural change |
| High | 33 | 44.6% | Wrong behavior or a blocked maintenance path; will bite in normal development |
| Medium | 31 | 41.9% | Real but contained weakness or capability gap; scheduling debt |
| Low | 4 | 5.4% | Dead surface, hygiene, cosmetic contract drift |

### 1.2 By class

| Class | Count | Typical meaning in this list |
|---|---:|---|
| contradictory | 14 | Two code paths or a document and the code assert different behavior |
| fragile | 24 | Works today but relies on convention, ordering or an unchecked assumption |
| missing | 11 | No mechanism exists where the surrounding architecture needs one |
| underspecified | 10 | Mechanism exists but its contract, limits or failure mode are implicit |
| dead | 9 | Implemented or declared surface with no reachable production consumer |
| duplicated | 4 | Two independent definitions of one format/contract/model |
| ambiguous | 2 | Contract permits incompatible readings |

### 1.3 By primary module family (multi-module entries counted once)

| Family | Entries | Family | Entries |
|---|---:|---|---:|
| Core | 12 | UI | 7 |
| Host/startup | 9 | Managed | 7 |
| Build | 6 | Tooling | 3 |
| World | 5 | Physics | 5 |
| Resource | 5 | Editor | 5 |
| RHI | 4 | Render | 2 |
| Shader/HLSLCC | 2 | VulkanRHI | 2 |

### 1.4 Source coverage and merge result

| Source document | Raw section-8 IDs | IDs living in multi-ID entries |
|---|---:|---:|
| `00-startup-and-build.md` | 14 (`G-STARTUP-01..14`) | 9 |
| `01-core-and-platform.md` | 15 (`G-CORE-01..15`) | 6 |
| `02-world-physics-resource.md` | 16 (`G-WORLD-01..05`, `G-PHYS-01..06`, `G-RES-01..05`) | 4 |
| `03-render-rhi-ui.md` | 19 (`G-RENDER-01..04`, `G-RHI-01..04`, `G-VK-01..03`, `G-UI-01..04`, `G-SHADER-01..04`) | 7 |
| `04-managed-runtime.md` | 14 (`G-MANAGED-01..14`) | 6 |
| `05-managed-editor-tools-game.md` | 18 (`G-EDITOR-01..06`, `G-MUI-01..03`, `G-TOOLS-01..09`) | 8 |
| **Total** | **96** | **40** |

96 originating IDs were consolidated into 74 entries (22 fewer entries). 18 entries merge two or three IDs of the same root cause (section 5.1) and contain 40 of the 96 IDs; the other 56 entries are one-to-one. No ID is lost and none appears twice. Entry IDs are new and stable within this deliverable; they are not a second naming scheme for the original research.

## 2. Cross-module themes

1. **Dead or declared-but-unreachable surface across every module.** `launch.yaml` (`GAP-02`), the native UI stack and its 31-function ABI (`GAP-51`), `UIRenderer` (`GAP-51`), `ProfilerNative`/profiler zones (`GAP-22`), job-system submitters (`GAP-21`), `launch.yaml` shell helpers (`GAP-07`), stub Core types (`GAP-29`), soft-body/particle paths (`GAP-43`), tab API (`GAP-74`). The repository advertises more capability than it exercises, and dead paths hide which behavior is actually guaranteed.
2. **Two UI implementations, two renderers, one used.** Native retained+immediate UI with `UIRenderer` is complete and uncalled; the live UI is managed `Canvas`/IMGUI/`UiRenderer` over the same RHI (`GAP-51`, `GAP-62`, `GAP-63`, `GAP-64`). Any architecture statement that the native UI renders is false.
3. **Split frame ownership with no render thread.** The native host opens the frame and presents, the managed pipeline records and closes it, the shadow prepass lives only managed-side, and the single global command list has no handoff contract (`GAP-52`, `GAP-53`).
4. **Two build descriptions and three staging implementations.** MSBuild `.slnx` is the only working path, CMake is declared but unconfigurable, and run-directory content depends on which stager ran (`GAP-08`, `GAP-14`, `GAP-15`, `GAP-17`).
5. **Spec-vs-code drift.** The C ABI header documents an init order the code does not implement (`GAP-01`); comments assume `DOTNET_ROOT` is set (`GAP-03`); `ShaderLibrary.h` promises `.shader.json` while the code reads `.vsfo` (`GAP-50`); the editor layout contract is contradicted by a click flag (`GAP-71`); the exception policy is stated in a header but compiled out (`GAP-30`).
6. **Configuration drift and split ownership of configuration.** `engine.yaml`, `render.yaml`, `ui-native.yaml`, `ui.yaml`, `editor.yaml`, `profiler.yaml`, `launch.yaml`, `VspPaths.yaml` and `Project/Config.yaml` are read by different owners, some from constructors, with failure modes ranging from start refusal to zero limits (`GAP-02`, `GAP-27`, `GAP-32`, `GAP-46`, `GAP-73`).
7. **Split ownership of scene components and persistence.** World owns handle tables; Render owns MeshFilter/MeshRenderer semantics via component kinds; Interop creates Script components; Physics keeps persistent body state in World and step caches in PhysicsWorld; managed code owns the only complete scene codec (`GAP-34`, `GAP-35`, `GAP-38`, `GAP-41`, `GAP-65`, `GAP-68`).
8. **Missing lifetime/resource management.** No refcount or generation on RHI handles, no shader destroy, no resource cache, no GCHandle registry, no scene-slot reset, no deferred GPU deletion (`GAP-10`, `GAP-20`, `GAP-34`, `GAP-36`, `GAP-44`, `GAP-54`, `GAP-58`, `GAP-66`).
9. **Single-thread assumptions everywhere.** Services record (but do not enforce) an owner thread; managed facades use static scratch buffers; the command list is one global; physics and the job pool are effectively serial (`GAP-21`, `GAP-33`, `GAP-42`, `GAP-53`).
10. **Unvalidated, unversioned ABI in both directions.** 542 hand-written P/Invokes and a position-indexed bridge table with only a minimum-length check (`GAP-11`, `GAP-06`, `GAP-12`).
11. **Duplicated format/contract definitions.** `.vsfo` header twice (`GAP-28`), three YAML subsets plus parallel `YamlValue`/`JsonValue` (`GAP-27`), two project descriptor models (`GAP-73`), two parent-link models (`GAP-35`).
12. **Error-handling contract contradictions.** Return-empty convention vs `/EHsc`; a fatal path that is unreachable and would bypass teardown; script exceptions that escape into native code (`GAP-05`, `GAP-12`, `GAP-15`, `GAP-30`).
13. **Silent degradation at fixed caps.** Command-list drops (`GAP-53`), physics pair/contact truncation (`GAP-42`), shader metadata/variant truncation (`GAP-47`, `GAP-49`), font-atlas refusal (`GAP-61`), swapchain hard failure (`GAP-57`).
14. **Diagnostics and test surface not wired.** Profiler empty (`GAP-22`), self-tests not staged or not exercised through the harness (`GAP-16`, `GAP-19`, `GAP-64`), acceptance matching not one-to-one (`GAP-19`).

## 3. Top-10 highest-risk gaps (ranked, not all Critical)

| # | Gap | Severity | Why it is ranked here |
|---:|---|---|---|
| 1 | GAP-10 | Critical | `ScriptHost::Shutdown` leaks roughly half the script instances and their scene objects on every run with more than one script type; it is a deterministic, observable teardown fault, not an edge case. |
| 2 | GAP-11 | Critical | Both ABI directions are hand-maintained and unversioned; a slot reorder or export rename fails at runtime, possibly deep in a frame, and the bridge calling-convention mismatch is invisible on x64. |
| 3 | GAP-12 | Critical | Any script exception in `OnUpdate`/`OnLateUpdate`/`OnPhysicsUpdate` can terminate the process; six entry points have no containment. |
| 4 | GAP-35 | Critical | There is no authoritative scene format: the managed JSON path loses components and hierarchy, and two parent-link models coexist; save/load are public APIs that cannot round-trip. |
| 5 | GAP-54 | Critical | RHI handles have no generation, so a stale handle silently binds a different GPU resource; this is a use-after-destroy that validation layers cannot catch. |
| 6 | GAP-34 | Critical | Recycled scene slots keep the previous occupant's payload, so created objects can inherit hidden/dead state; this is visible game behavior. |
| 7 | GAP-52 | High | Frame lifetime and pass ownership are split with no contract; any render-thread or pass-scheduler work is blocked until ownership is defined, and the shadow pass is already on the wrong side of the line. |
| 8 | GAP-41 | High | Rigidbodies under a parent integrate in the wrong space and contacts cannot torque objects; the API looks general but is correct only for root-level bodies. |
| 9 | GAP-36 | High | Shaders cannot be destroyed and failed loads leak scene slots; long-running editor/game sessions accumulate unremovable GPU/scene objects. |
| 10 | GAP-08 + GAP-09 | High | The build story is incoherent: a second build system that cannot be configured, different static-library output directories for each system, and a stale CMake-era `lib/` in the run directory. |

## 4. Gap catalog

### 4.1 Host, process, initialization and ABI (12 entries)

**GAP-01 · contradictory · High · Host/Launch, Core.** There is no PreInit/Init phase seam, and the documented init order is not what the code does; no component owns 'subsystem X is started'.
- Evidence: `EngineHost.h:114-118` documents Core->Platforms->Jobs->Event->Profiler->RHI->Resource->World->Physics->Render->ScriptBackend->Interop->managed, while `EngineHost_Create` only allocates (`EngineHost.cpp:225-272`), all setup sits in `EngineHost_Initialize` (`309-455`), the Event and Resource steps are log lines only (`399-412`), render init happens inside `GameEngine::Initialize` (`Engine.cpp:444-470`), and the managed bootstrap runs inside `ScriptBackend::Initialize` (`477-491`) before `Interop::Initialize` (`496`).
- Impact: There is no single place that can answer whether a subsystem is up; ordering knowledge is duplicated between header prose, one host function body and GameEngine, so partial init and reordering have no contract to hold.
- Origins: `G-STARTUP-02`, `G-STARTUP-03`
**GAP-02 · dead · Medium · Resource, Host/Launch, Build.** `launch.yaml` is dead configuration: its path key is required and the file is staged, but nothing loads it.
- Evidence: `VspPaths.cpp:215` requires `paths.launchConfigurationFileName`; `StageRuntime.ps1` stages the file; `ResolveLaunchConfigurationPath` exists (`VspPaths.cpp:562-565`) but has no caller; window/frame/automation values come only from CLI and `engine.yaml`.
- Impact: Deployment edits to `launch.yaml` have no effect; run configuration presents two apparent sources with only one real.
- Origins: `G-STARTUP-01`
**GAP-03 · fragile · High · Host/Dotnet, Platforms, Host/Launch.** The private .NET runtime is never exported through the process environment; hostfxr resolution falls back to nethost defaults.
- Evidence: `PlatformMisc::SetEnvironmentVariableValue` has no callers (`Platforms/Src/PlatformMisc.cpp:65-71`); comments in `DotnetHost.cpp:115` and `Engine.cpp:380-383` assume the host sets `DOTNET_ROOT`; `get_hostfxr_path` is called with null parameters (`DotnetHost.cpp:117`) after nethost is loaded from the configured root.
- Impact: A machine-global or mismatched runtime can be selected; using the bundled net10.0 runtime is enforced only by probe order, not by code.
- Origins: `G-STARTUP-04`
**GAP-04 · missing · High · Host/Engine, Core, Interop.** There is no graceful exit contract: exit is a polled bool, with no AppExit callback, reason or teardown-order guarantee.
- Evidence: `VspApplication_RequestExit` -> `Application::RequestExit` sets a static bool (`Core/Src/Application.cpp:106-109`); `EngineHost_Tick` returns false when it clears; `GameEngine::RequestExit` (`Engine.cpp:777-784`) has no caller; teardown is driven only by shell call order (`LaunchHost.cpp:704-707`).
- Impact: Modules cannot request a stop with a reason or learn that teardown started; managed code has no shutdown notification (see GAP-69).
- Origins: `G-STARTUP-05`
**GAP-05 · contradictory · High · Core, Host/Launch.** The fatal-error path is unreachable and would also bypass the ordered teardown everything else relies on.
- Evidence: `ProcessFailedExit` terminates via `TerminateProcess`/`ExitProcess` (`ErrorHandling.cpp:78-133`) and has no production caller; `VSP_FATAL_ERROR` is defined but never used (`ErrorHandling.h:84-85`); real failures return false and the shell skips only its own teardown on false (`LaunchHost.cpp:691-695`).
- Impact: The only documented hard-failure path would skip managed/script teardown, log flush and hostfxr close; a corrupt device/shader cannot end the process through it.
- Origins: `G-STARTUP-06`, `G-CORE-04`
**GAP-06 · ambiguous · Medium · Host/Engine, Host/Launch, Interop.** The host create/load contract is loose: the ABI version guard is unread, one config field is never set, and pre-init assembly loads are deferred and unvalidated.
- Evidence: `EngineHostConfig::structSize` is written (`LaunchHost.cpp:636`) but never read (`EngineHost.cpp:225-272`); `logDirectoryUtf8` is read (`EngineHost.cpp:249`) but never set by the launcher; `EngineHost_LoadAssembly` before Initialize only appends the string (`EngineHost.cpp:274-298`); duplicates are suppressed later by full-path compare in managed code (`NativeBridge.cs:208-214`).
- Impact: ABI evolution is unprotected; a bad manifest surfaces only after native and managed startup; the first manifest entry's failure mode differs from all others.
- Origins: `G-STARTUP-07`, `G-STARTUP-13`
**GAP-07 · fragile · Low · Host/Launch, Platforms.** The launch shell is Win32-only under a platform claim, carries dead surface, and the file the engine names as its platform layer does not exist.
- Evidence: `LaunchHost.cpp` uses `<windows.h>` and Win32 APIs unguarded; `Engine.cpp:380-383` names `Launch/Windows/LaunchPlatformWindows.cpp`, but `Launch/Src/Windows` contains only `LaunchEntry.cpp`; unused `ValueOf` (`LaunchHost.cpp:343-355`); `--silent`/`--no-cursor-lock` feed only the crash-prompt and cursor flags (`EngineHost.cpp:250`; `Engine.cpp:412-414`).
- Impact: A second platform needs a second shell, not a platform file; readers cannot tell supported options from dead ones.
- Origins: `G-STARTUP-08`, `G-STARTUP-14`
**GAP-08 · duplicated · High · Build, Core, Tools.** Two build descriptions exist; CMake cannot be configured from the tracked tree, and the build tool itself describes the native tree as CMake-built.
- Evidence: 16 module `CMakeLists.txt` call undefined `vsp_add_module`/`vsp_add_managed_project`; root `CMakeLists.txt` and `CMake/` are untracked (`git ls-files`); `Core/CMakeLists.txt` is absent although `Platforms/CMakeLists.txt:1` and every `DEPENDS VspCore` need it; compatibility dirs `Runtime/{EngineHost,DotnetHost}` forward into missing trees; `CodeCompiler` runs MSBuild on the `.slnx` (`CodeCompiler.cs:454-541`) while CLI help and acceptance scripts describe CMake (`Program.cs:397`; `RunAcceptance.*`).
- Impact: There is exactly one buildable path (VS/MSBuild) but the repository signals two; the tool that claims to build the engine cannot validate the real native build.
- Origins: `G-STARTUP-09`, `G-CORE-01`, `G-TOOLS-05`
**GAP-09 · contradictory · High · Build.** The two build descriptions place static libraries in different directories, and a stale CMake-era `lib/` remains in the run directory.
- Evidence: `VspEngine.props:112` puts static libs in `Intermediate/Object/<Cfg>_x64/lib`; the last CMake configure put them in `Engine/Binaries/<Cfg>/lib` (leftover `Engine/Intermediate/BuildNative` cache and run-dir `lib/`); `EngineHost`'s whole-archive list is written against the MSBuild path (`EngineHost.vcxproj:75`).
- Impact: A CMake-built library set and an MSBuild link can mix or silently resolve to stale archives; the run directory no longer corresponds to one build.
- Origins: `G-STARTUP-10`
**GAP-10 · missing · Critical · Interop/ScriptHost, Managed.** `ScriptHost::Shutdown` skips roughly half the script instances, leaking `OnDestroy` and managed handles.
- Evidence: `ScriptHost::Shutdown` iterates forward while `DestroyScriptInstance` removes the current element (`Interop/Src/ScriptHost.cpp:267-274`); `ArrayList::RemoveAt` shifts the tail (`ArrayList.h:186-202`); verified directly in code.
- Impact: Every run with more than one script type leaks managed instances, their scene GameObjects and native state before `hostfxr_close`; the managed lifetime contract is broken.
- Origins: `G-STARTUP-11`
**GAP-11 · fragile · Critical · Interop, Managed, Host/Dotnet.** Both directions of the native<->managed ABI are hand-maintained, position-indexed and unversioned, with only weak runtime checks.
- Evidence: The bridge table is 13 pointers filled by index with 12 managed slots (`BridgeFunctions.h:84-101`; `NativeBridge.cs:133-152`); native checks only 'at least `scripting.bridgeFunctionCount`' plus nulls (`DotnetHost.cpp:167-222`; `engine.yaml:98`); managed delegates are declared `StdCall` (`NativeBridge.cs:78-99`) while entry points use `[UnmanagedCallersOnly]`; 542 `[DllImport]` declarations in 24 files each re-declare the library name `EngineHost` (`ApplicationImpl.cs:23`, `SceneImpl.cs:23`) and there is no generated binding, export-list check or `SetDllImportResolver`.
- Impact: A reordered slot or renamed export is found at the first call at runtime, not at build time; calling-convention differences are invisible on x64 and wrong elsewhere.
- Origins: `G-MANAGED-06`, `G-STARTUP-12`, `G-MANAGED-09`
**GAP-12 · contradictory · Critical · Managed/Engine.Managed, Host/Dotnet.** Six lifecycle entry points do not contain managed exceptions; a throwing script hook unwinds into native code.
- Evidence: `CallOnInit/Start/Update/LateUpdate/PhysicsUpdate/DestroyInstance` are bare calls (`NativeBridge.cs:510-560`); `CreateInstance`, `LoadAssembly`, `CallRenderFrame` and `ReleaseRenderPipeline` all catch (`501-506,226-230,569-596`); the lifecycle entry points are `[UnmanagedCallersOnly]`.
- Impact: A user script bug on a per-frame hook can terminate the process instead of being logged, at an arbitrary point inside the frame.
- Origins: `G-MANAGED-04`

### 4.2 Build, tooling and packaging (7 entries)

**GAP-13 · dead · High · Tools, Build.** The documented five-step build pipeline has no production caller, its `all` command omits shaders, and `--dry-run` does not stop compilation.
- Evidence: `BuildPipeline.Run` has no caller under `Engine/Source` (its only caller is a build artifact under `Engine/Intermediate`); the CLI dispatches library calls (`Program.cs:135-158`) and `RunEverything` runs import->compile->stage->pack without a shader step (`BuildToolRunner.cs:179-197`); `--dry-run` exists only in import/stage/pack (`SourceImporter.cs:35`; `Stager.cs:65`; `Packager.cs:41`) while `CodeCompiler` has no dry-run path.
- Impact: The tool's advertised end-to-end path never runs; a 'dry' invocation can still run `dotnet build`/MSBuild.
- Origins: `G-TOOLS-01`, `G-TOOLS-06`
**GAP-14 · contradictory · High · Build, Tools.** Three staging implementations describe the run directory differently; a normal stage can omit engine config/locales or inherit project-created files.
- Evidence: `StageRuntime.ps1` (native post-build), `Assembly.csproj` targets (project-only copy) and `Stager` (`Stager.cs:297-347`, one source per destination preferring the flat run tree) disagree; a flat run tree already holds project-created `Config/DemoProject.yaml` and `Locales/<project>.yaml`, so staging into a fresh directory can copy those and skip `Config/VspPaths.yaml` and engine locales.
- Impact: Run directories built by different paths differ in content; a stage can produce a run that fails at startup for missing bootstrap config.
- Origins: `G-TOOLS-03`
**GAP-15 · fragile · High · Build, Managed.** Shader compilation cannot fail the build; a successful build can ship with no shader containers.
- Evidence: `Engine.Managed.csproj:45-48` and `Assembly.csproj:48-51` run `CompileShaders.ps1` with `ContinueOnError=true`; the engine loads shaders only from `<run>/Shaders` (`Shader.cs:98-122` via `VspShaderAsset_Load`).
- Impact: The failure appears as an empty window at run time, after the build reported success.
- Origins: `G-MANAGED-14`
**GAP-16 · dead · Medium · Build, Tools, Tests.** Test wiring is inconsistent: normal staging omits `VspTests.dll`, a declared test reference is unused, and the CMake test dependency is wrong.
- Evidence: `VspPaths.yaml:107-134` `stageFiles` does not list `VspTests.dll`; `SelfTestRegistry` silently disables suites when it is missing (`SelfTestRegistry.cs:107-113`); `VspTests.csproj:27` references `Engine.BuildTool` but no test uses its namespace; `Managed/CMakeLists.txt:47` declares a dependency on `ManagedGameAssembly` that `VspTests.csproj` does not have.
- Impact: A staged run silently has no managed self-tests; the dependency graph claims coverage that does not exist.
- Origins: `G-TOOLS-04`, `G-TOOLS-08`
**GAP-17 · underspecified · Medium · Tools.** The build tool cannot rebuild the tool chain it belongs to.
- Evidence: `CollectManagedProjectPaths` enumerates `Managed/**/*.csproj` but skips `Engine.BuildTool.csproj` because the running tool has it loaded and never builds `VspBuildTool.Managed` (`CodeCompiler.cs:409-445,423-431`).
- Impact: `compile` can produce a run whose build tool is older than the sources it just built; repeated tool changes are not self-hosting.
- Origins: `G-TOOLS-02`
**GAP-18 · fragile · Medium · Tools.** Packaging ships editor binaries, omits the build tool, and embeds a timestamp that makes manifests non-reproducible.
- Evidence: `Assembly/Project/Config.yaml:39-42` lists `Editor.dll` and the profiler but not `VspBuildTool.exe`/`Engine.BuildTool.dll` (`:31-42`); `Packager.cs:345-351` writes `generatedAtUtc` into the manifest.
- Impact: A packaged editor loses its shader-build capability; identical payloads hash differently, defeating reproducible packaging checks.
- Origins: `G-TOOLS-07`
**GAP-19 · fragile · Medium · Tools, Tests.** Acceptance suite matching is not one-to-one.
- Evidence: `RunAcceptance.VspEditor.ps1:126,130` expects the identical string `SUMMARY: 12 of 12 check(s) passed` twice, so one passing suite satisfies both entries.
- Impact: A suite that never ran while its sibling passed is not detected; acceptance can over-report coverage.
- Origins: `G-TOOLS-09`

### 4.3 Core runtime, platform and configuration (14 entries)

**GAP-20 · fragile · High · Core.** The service registry cannot shrink and silently resurrects services after shutdown.
- Evidence: `EnsureServiceEntry` always allocates and appends (`EngineServices.cpp:62-89`); entries are never freed or addressable by name; after `ShutdownAll` a lookup constructs a fresh service while `HasShutDown` stays true (`91-106,208-211`); a service whose construction failed is retried on every lookup.
- Impact: Use-after-shutdown is hidden instead of reported; late services leak past the documented teardown and race process exit.
- Origins: `G-CORE-05`
**GAP-21 · dead · Medium · Core, Host/Engine.** The job system creates workers that never receive work.
- Evidence: Only `Initialize` (`EngineHost.cpp:393`) and `PumpMainThread` (`Engine.cpp:556`) are called; `Submit`, `SubmitMainThread`, `WaitForAll` and the observer counters have no call sites outside `Jobs.cpp`/`Jobs.h` (verified).
- Impact: Threads and synchronization are carried for no behavior; there is no parallel workload and no threading validation of the pool.
- Origins: `G-CORE-02`
**GAP-22 · dead · High · Core, Managed/Profiler.** The profiler is never instrumented; every published frame has zero zones.
- Evidence: No `ProfileScope`/`VSP_PROFILE_SCOPE`/`BeginZone` call site exists outside `Profiler.h`/`Profiler.cpp` (verified grep over `Engine/Source/Runtime`); only `BeginFrame`/`EndFrame` (`Engine.cpp:555,753`) and snapshot reads; the managed `ProfilerNative` reader is declared and never called (`Engine.Managed/UI/ProfilerNative.cs`).
- Impact: The profiler panel and interop snapshot can only show an empty frame; `ENGINE_ENABLE_PROFILER=1` buys nothing.
- Origins: `G-CORE-03`
**GAP-23 · fragile · Medium · Core, Host/Engine, Platforms.** Window geometry is stored in four unsynchronized places.
- Evidence: `WindowHost` keeps size/position/focus (`Host/Engine/Src/WindowHost.cpp:84-122`); `GameEngine::Impl` keeps width/height (`Engine.cpp:48-49`); `Application` and `Viewport` keep static mirrors (`Application.cpp:12-57`; `Viewport.cpp:9-12`); `Application::PublishWindowSize` is called only from the per-frame poll (`Engine.cpp:731-733`), not from `WindowHost::OnWindowResize`.
- Impact: Code reading `Application`/`Viewport` from an event handler sees stale values; resize handling has no single source of truth.
- Origins: `G-CORE-06`
**GAP-24 · contradictory · High · Platforms, Host/Engine.** The Win32 close/destroy path is internally inconsistent.
- Evidence: `WM_DESTROY`/`WM_QUIT` call `CloseWindow` on a window already being destroyed and fire `WindowCloseEvent`; `WM_QUIT` is never dispatched to a window procedure; `WM_CLOSE` only calls `PostQuitMessage(0)` and does not emit the event (`WindowsWindow.cpp:644-658`); `WindowHost` clears its run flag from `WM_DESTROY` (`WindowHost.cpp:119-122`).
- Impact: Close semantics depend on destroy order; one case label is dead; the documented `WindowCloseEvent` is not the reliable notification.
- Origins: `G-CORE-07`
**GAP-25 · contradictory · Medium · Platforms, Core.** Input capability and focus semantics contradict each other.
- Evidence: Raw input registers a keyboard device (`PlatformMisc.cpp:613-633`) but the message handler drops all non-mouse raw events (`WindowsWindow.cpp:869-894`); `IsWindowFocused` (active+focus, `PlatformMisc.cpp:454-479`) and `CentreCursorInWindow` (foreground, `521-539`) disagree and `InputManager` uses both in one lock decision (`InputManager.cpp:140-141,73-87`).
- Impact: Advertised raw keyboard input cannot work; the pointer can report locked while recentring refuses, accumulating a delta that is never reset.
- Origins: `G-CORE-08`, `G-CORE-09`
**GAP-26 · underspecified · Low · Core.** Math helpers are time-coupled and numerically surprising.
- Evidence: `SmoothDamp`/`SmoothDampAngle` default-delta overloads call `Time::Get()` (`Mathf.cpp:195-237`); `Mathf::Epsilon` is the smallest normal float (`11-12`) so `Approximately` near zero collapses to the 1e-6 relative term (`262-265`).
- Impact: A stateless math header can instantiate or revive an engine service (see GAP-20); callers get framework-dependent results.
- Origins: `G-CORE-10`
**GAP-27 · duplicated · High · Core, Managed, Tools.** One config subset has three independent implementations and two parallel value trees; typed validation is bypassed from managed code.
- Evidence: `YamlValue` and `JsonValue` are parallel near-copies (`YamlValue.h:33-117` vs `JsonReader.h:30-99`); `Engine.Managed.Serialization` ships its own `YamlReader`/`YamlWriter`/`YamlValue`, and `Engine.BuildTool/Internal/YamlSubset.cs` is a third; `EngineSettings::Load` requires `physics.collider.defaultShape` three times into one field (`EngineSettings.cpp:119-121`); `Config::LoadFile` is exported (`ConfigExport.cpp:81`) so post-startup documents bypass typed validation.
- Impact: One format has three quoting/error behaviours; missing-key reports duplicate; runtime-loaded configs never passed the startup schema.
- Origins: `G-CORE-11`, `G-MANAGED-08`
**GAP-28 · duplicated · High · Core, World, HLSLCC.** The `.vsfo` container format header exists twice; writer and reader each compile their own copy.
- Evidence: `Core/Public/Core/VsfoFormat.h` and `Programs/HLSLCC/VsfoFormat.h` differ only in one comment (verified by diff); the Core copy is included by `World/ShaderContainer.h:10`, the tool copy by `VsfoWriter.cpp:7`; `static_assert`s guard sizes, not field drift.
- Impact: The one hard writer/reader contract is maintained by editing two files in sync; a one-sided change is caught only at load time.
- Origins: `G-CORE-12`, `G-SHADER-02`
**GAP-29 · dead · Low · Core, Build.** Core's public surface advertises capabilities that do not exist.
- Evidence: `Templates/Memory.h:7-19` declares empty `ScopedPtr`/`RefPtr`; `String/StringConv.h` and its `.cpp` are empty yet compiled (`VspCore.vcxproj:93,140`); `VspObject` has no user in Core; the crash-prompt toggle, device `SaveToFile` and non-Windows timer branch have no first-party callers.
- Impact: Review and link surface is larger than the capability; readers cannot distinguish stubs from APIs.
- Origins: `G-CORE-13`
**GAP-30 · contradictory · High · Core, Build.** The build's exception contract contradicts the code's exception assumptions.
- Evidence: `ErrorHandling.h:8-42` describes a runtime built without exceptions and `_HAS_EXCEPTIONS=0`; `VspEngine.props:136` sets `ExceptionHandling Sync` (`/EHsc`) for every native project; `Jobs.cpp:243-253` catches `std::system_error`; `VspCore` keeps ICU/fmt include dirs that no Core source includes (`VspCore.vcxproj:71` vs `RuntimePCH.h:1-11`).
- Impact: 'Never throws' is convention without compiler enforcement; a stray throw unwinds through code written as if it cannot.
- Origins: `G-CORE-14`
**GAP-31 · fragile · Medium · Core, Platforms.** Core has an undeclared link dependency on Platforms (layering inversion).
- Evidence: `Core/Public/Core/PlatformMisc.h` declares the OS facade and Core calls it (e.g. `EngineServices.cpp:78,119`; `FileSystem.cpp:23,117`; `InputManager.cpp:77`); the only implementation is `Platforms/Src/PlatformMisc.cpp`; `VspCore.vcxproj` has no project reference to `VspPlatforms`; the cycle resolves only because `EngineHost.vcxproj:75` links both.
- Impact: `VspCore` cannot be linked or tested standalone; the module boundary exists in the include graph, not in the build graph.
- Origins: `G-CORE-15`
**GAP-32 · fragile · High · Render, RHI, VulkanRHI, UI.** Render configuration is split across three files, read from constructors, with failure modes from refused start to silently zero limits.
- Evidence: Clear colour and shadow distance via `EngineSettings` from `engine.yaml` (`RenderCore.cpp:75-87`); command/block/builder/swapchain/device limits via `Config` in four constructors (`RenderCore.cpp:35-69`; `GraphicsSystem.cpp:24-51`; `UIRenderer.cpp:22-47`; `VulkanSwapChain.cpp:112-138`; `VulkanDevice.cpp:125-140`); UI metrics from `ui-native.yaml` (`UILayout.cpp:485-511`); a missing or failed file either refuses the run (`VulkanRenderer.cpp:135-140`) or yields limits that silently disable rendering (`RenderCore.cpp:54-58`).
- Impact: There is no single validated render configuration; a deployment can half-initialize the graphics stack.
- Origins: `G-RENDER-04`
**GAP-33 · fragile · High · Managed/Engine.Managed.** Single-frame-thread assumptions are implicit and unenforced in the managed layer.
- Evidence: Static scratch buffers in `EngineConfiguration.cs:79` and `I18N.cs:128-129` and per-facade scratch arrays (`Transform.cs:28-29`) make facades non-reentrant; nothing asserts frame-thread affinity; the native job pool exists but is unused (GAP-21).
- Impact: A second-thread call to `I18N.Translate` or `EngineConfiguration.GetString` corrupts interleaved results; the contract exists only in comments.
- Origins: `G-MANAGED-10`

### 4.4 World, physics, resource and shader data (17 entries)

**GAP-34 · fragile · Critical · World.** Recycled scene slots keep the previous occupant's payload; only cross-links are reset.
- Evidence: `AcquireObjectSlot` reuses the first invalid slot, calls `UnbindFromSlot` then `BindToSlot`, and sets only the name (`Scene.cpp:24-47`); destroy paths clear links only: `GameObject.cpp:42-46` leaves active/layer, `Scene.cpp:169-181` leaves local TRS, `563-574` leaves body velocity/mass/sleep, `607-618` leaves collider shape/surface, `448-464` leaves camera lens; constructors run only when a table grows (`Scene.cpp:43`).
- Impact: A newly created object can inherit a destroyed object's hidden/active state, motion or shape: observable game behaviour, not a theoretical case.
- Origins: `G-WORLD-01`
**GAP-35 · contradictory · Critical · World, Managed, Editor.** Scene persistence has no native owner; the managed JSON path is lossy and two incompatible parent-link models coexist.
- Evidence: World has no serializer (`Scene.cpp:1-5`; `Scene.h` has no serialize member); `SceneSerializer.ToJson` writes name/active/layer/`parentGameObjectHandle` and transforms but no components and no `parentRecordIndex` (`SceneSerializer.cs:449-488`); `TryParseScene` reads the run-local handle and never components (`:537-557`); `RestoreScene` restores only from `ParentRecordIndex`/`Components` (`:772-800`); the `.assets` YAML codec is the only complete path and still emits both `parent` and `parentIndex` (`SceneAssetCodec.cs:80-104,151-172`); no format covers lights, rigidbodies, colliders, materials or scripts.
- Impact: `SaveScene`/`TryLoadScene` are lossy public APIs; a JSON scene cannot restore hierarchy in another run; two encodings claim one document type.
- Origins: `G-WORLD-02`, `G-MANAGED-01`, `G-MANAGED-07`
**GAP-36 · missing · High · World, Resource, Managed.** Shaders have no destroy path; failed loads leak scene slots, and managed code cannot release a Shader.
- Evidence: `Scene` has no `DestroyShader` (`Scene.h:184-189`); `ShaderLibrary::LoadShader` creates the scene shader before validating modules (`ShaderLibrary.cpp:248-254`) and several failure paths return invalid without destroying (`406-410,461-471`); `ClearCache` clears only the name map (`ShaderLibrary.h:55-56`); managed `Shader.cs` has no `Destroy`/`Dispose` (verified).
- Impact: A game that repeatedly loads a bad shader leaks slots; a long-running editor can never unload shaders.
- Origins: `G-WORLD-03`, `G-MANAGED-03`
**GAP-37 · dead · Medium · World, Interop.** Transform dirty flags have no native consumer and dirtying is recursive and unbounded.
- Evidence: Every local setter sets `m_bIsDirty` and calls `MarkWorldDirty` (`Transform.cpp:63-102`); children are marked recursively with no depth cap (`185-198`); the only readers of `IsDirty`/`ClearDirtyFlag` are interop exports (`SceneExport.cpp:207-213,352-357`); world matrices are recomputed lazily on read (`Transform.cpp:200-236`).
- Impact: The flag pays a recursive cost with no consumer; a parent change can force repeated ancestry walks.
- Origins: `G-WORLD-04`
**GAP-38 · underspecified · Medium · World.** The object model is closed: four component kinds, fat union payloads, and attached concepts stored as sibling tables.
- Evidence: `ComponentKind` is a closed 4-value enum (`Component.h:13-20`); `Component` carries the union of every kind's payload (`Component.h:91-108`); cameras, rigidbodies and colliders are sibling tables (`Scene.h:260-268`) with special-case ownership cleanup (`Scene.cpp:159-167,630-651`); exactly one transform per GameObject (`Scene.cpp:127-137`).
- Impact: A new object type means a new table, handle kind and export set; serializers and tools must know every type by name.
- Origins: `G-WORLD-05`
**GAP-39 · missing · Medium · Physics, World, Host/Engine.** No interpolation between fixed physics steps; the rendered transform is the last step's transform.
- Evidence: `BodyState` and time state are step-local and cleared each step (`PhysicsWorld.cpp:222-235`); no previous pose or alpha is stored; `IntegrateBodies` writes the integrated local transform immediately (`327-348`); fixed step is 1/60 while frame deltas are rarely multiples (`engine.yaml:37`; `Engine.cpp:179-195`).
- Impact: Motion visibly steps at the fixed rate; there is no render-side interpolated pose without new state.
- Origins: `G-PHYS-02`
**GAP-40 · missing · High · Physics, World, Interop.** No collision callbacks, triggers, layer/filter masks or overlap/shape-cast queries; queries are pull-only.
- Evidence: Step outputs are a contact list plus grounded/sleeping flags (`PhysicsWorld.h:166-170`; `PhysicsWorld.cpp:793-798`); no callback/trigger/mask construct exists; `GameObject::layer` is stored and exported but never read by Physics or Render (only `SceneExport.cpp:106`); the only query is one `Raycast` (`Physics.h:57-74`) with one ignored handle.
- Impact: Games must poll contacts after the step; layer filtering and triggers cannot be expressed; there is no overlap or shape cast for placement/character logic.
- Origins: `G-PHYS-03`
**GAP-41 · contradictory · High · Physics, World.** A body integrates its local transform while colliders are placed in world space; rotation write-back from contacts is partial.
- Evidence: `GatherBodies` reads local position/rotation (`PhysicsWorld.cpp:281-285`) and `IntegrateBodies` writes local values (`337-348`), but collider shapes use the full parent-chain world matrix (`Collider.cpp:168-217`; `PhysicsWorld.cpp:379-385,404-431`); positional correction writes position only (`745-754`); the code itself labels parented bodies unsolved (`281-284`).
- Impact: A rigidbody under a translated/rotated/scaled parent simulates in the wrong space; contacts cannot torque bodies; APIs look general but are correct only for root-level bodies.
- Origins: `G-PHYS-04`
**GAP-42 · underspecified · Medium · Physics.** The solver is single-threaded, O(n^2) with linear scans, and silently truncates at fixed caps; there is no multithreaded entry point.
- Evidence: No thread/mutex/atomic/`JobSystem` use in Physics; `Step` is one sequential function (`PhysicsWorld.cpp:104-128`); broadphase is all pairs (`468-499`), capped at 16,384 pairs/4,096 contacts with silent truncation (`PhysicsTypes.h:97-101`; `PhysicsWorld.cpp:478-481,567-570`); linear `FindBodyIndex`/`FindColliderState` (`433-447,587-596`); mesh/mesh pairs skipped (`504-510`); contacts are linear-only (`610-710`).
- Impact: Cost grows quadratically and large scenes degrade silently; scaling needs a new API and algorithm order, not a flag.
- Origins: `G-PHYS-01`, `G-PHYS-05`
**GAP-43 · dead · Medium · Physics, Game.** Soft bodies and particles are dead-end subsystems with no frame or scene integration.
- Evidence: `SoftBody`/`Particles` own fixed 64-entry tables of heap-allocated systems (`SoftBody.cpp:18-33`; `Particles.cpp:14-35`); `PhysicsWorld` never references them; only interop self-test exports call `Step` (`SoftBodyExport.cpp:134-292`); the game runs that self-test (`LitCubeRenderPipeline.cs:469`).
- Impact: Heap allocation and fixed constants escape project conventions; the only consumer is a test path, so the subsystem is neither maintained nor removable without a decision.
- Origins: `G-PHYS-06`
**GAP-44 · missing · High · Resource, World.** Resource has no cache, refcount, handle or unload model; loads are whole-file and synchronous on the frame thread.
- Evidence: `Resource` holds only a root string and forwards (`Resource.cpp:28-76,98-162`); `ShaderLibrary` is a name->handle list with no unload and no dedupe in `LoadShader` (`ShaderLibrary.cpp:229-244,473-476`); reads are whole-file synchronous (`ShaderContainer.cpp:42`; `Resource.cpp:103,120`); no World/Physics/Resource code uses `JobSystem`.
- Impact: A large shader or document blocks the frame; nothing can be streamed, hot-reloaded or released while running.
- Origins: `G-RES-01`
**GAP-45 · fragile · High · Resource, World, RHI.** Resource mixes four responsibilities and depends upward on the scene model and the graphics binding model.
- Evidence: The module contains the path service, the shader asset loader that creates World `Shader` objects and validates against `RHI/ShaderBindings` (`ShaderLibrary.cpp:6,13-15,248-254`), generic IO, and ICU i18n; `VspResource.vcxproj:90-107` references `VspWorld` and `VspRHI`; there is no loader interface.
- Impact: Adding a second asset type extends this module or adds another upward dependency; asset loading cannot be tested or mocked independently.
- Origins: `G-RES-02`
**GAP-46 · ambiguous · Medium · Resource, Host/Engine.** The path service is all-or-nothing at startup but partly hard-coded at lookup.
- Evidence: `VspPaths::Initialize` fails if any required member is missing and the host refuses to run (`VspPaths.cpp:133-185`; `EngineHost.cpp:327-340`); `GetNamedPath` is a hand-written if-chain over fixed names (`363-430`); bootstrap file name and search depth are constants (`VspPaths.h:54-64`); a forgotten name returns an empty string at runtime.
- Impact: Every path is a deployment contract; adding one touches header, reader and dispatch; typos fail late and silently.
- Origins: `G-RES-03`
**GAP-47 · fragile · Medium · Resource, World, Interop.** Shader metadata loading silently truncates or drops what does not fit, and one reflection export hardcodes pass 0.
- Evidence: `strncpy_s(...,_TRUNCATE)` into fixed buffers (`ShaderLibrary.cpp:272-275,299-315`); duplicate properties dropped without a log (`289`; `Shader.cpp:31-40`); more than 8 keyword groups or 16 states dropped (`Shader.h:30-31`; `ShaderLibrary.cpp:308-315`); variants beyond `k_nMaxVariantCount` truncated with one warning (`329-335`); missing pass metadata becomes LightMode Forward (`356-369,396`); unknown property type becomes Float (`277-281`); `VspShaderAsset_GetPassStageReflectionSummary` uses `Variant->Passes[0]` (`AssetExport.cpp:171`) while the SPIR-V/pass exports resolve `uPassIndex` (`331-432`).
- Impact: Tooling cannot distinguish a shader that lost data from one that never had it; the reflection summary silently describes pass 0 for multi-pass shaders.
- Origins: `G-RES-04`
**GAP-48 · fragile · Medium · Resource, World.** The shader cache can diverge from the shader's own name and has no invalidation.
- Evidence: `FindOrLoadShader` matches the caller's name but the scene object is named from container metadata (`ShaderLibrary.cpp:249,473-476,491-495`); `LoadShader` does not consult the cache (`229-244`); `FindEntry` returns the first matching name and only strict `LoadShader` appends (`169-179`); `ClearCache` does not destroy scene shaders (`ShaderLibrary.h:55-56`) and has no caller.
- Impact: A second direct load creates a second shader object; after `Scene::Clear` the cache can silently reload and keep stale entries; nothing can invalidate a changed asset.
- Origins: `G-RES-05`
**GAP-49 · underspecified · High · HLSLCC, Tools, Resource.** Variant stripping is not driven by actual usage, so normal builds contain only the default state of every strippable keyword group.
- Evidence: HLSLCC accepts repeatable `--used-variant` and collapses strippable groups to reported or first state (`ShaderDefinition.h:30-52`; `CommandLine.cpp:143-147`); VspBuildTool invokes HLSLCC with no `--used-variant` (`CodeCompiler.cs:313-316`); the shipped `Engine/ShaderVariants/{Default,AllStates,Used__UNLIT}` come from an acceptance script (`VerifyShaderCompilation.ps1:933,1550`), not the build.
- Impact: A material selecting a global keyword variant (e.g. `_UNLIT`) has no compiled module in a normal build; checked-in artifacts do not represent build output.
- Origins: `G-SHADER-01`
**GAP-50 · contradictory · Medium · HLSLCC, Resource, Build.** Shader tooling/config and the runtime header disagree about what is read and what is linked.
- Evidence: `EngineHost` links no HLSLCC and `Compiler::CompileSource` has no caller (`Compiler.h:170-178`; `EngineHost.vcxproj:75`); `hlslcc.yaml` documents `spirvCrossRoot` (`hlslcc.yaml:23`; `PathConfiguration.h:75-79`) but SPIR-V work is done by first-party `SpirvReflectionReader`/`SpirvBindingAssigner` and no SPIRV-Cross dependency is declared; `ShaderLibrary.h:45-47` says the runtime reads `<Name>.shader.json` while `ShaderLibrary.cpp:233-244` reads only `<Name>.vsfo`; `.shader.json`/`.reflection.json` are written but unconsumed and embed absolute build paths (`Engine/ShaderVariants/LitCube/Default/LitCube.shader.json:4`).
- Impact: Runtime asset expectations, tool config and artifacts tell three different stories; staged artifacts are not relocatable and advertised dependencies do not exist.
- Origins: `G-SHADER-03`, `G-SHADER-04`

### 4.5 Graphics stack: Render, RHI, VulkanRHI, UI (14 entries)

**GAP-51 · dead · High · UI, Render, Interop, Managed.UI.** A complete native UI stack, its renderer and a 31-function ABI are implemented and never called; the shipped UI is the managed one.
- Evidence: `UILayout`/`UiFrame`/`DrawList`/`WidgetCommandBuffer` are implemented and exported via 31 `VspLayout_`/`VspUI_` functions (`UiExport.cpp:104-459`); `UIRenderer` has no instantiation or call (verified grep); managed `UiNativeBridge.cs` wraps the ABI and is never referenced outside itself; the live path is `Engine.Managed.UI` Canvas/IMGUI/`UiRenderer` (`UiRenderer.cs:210-273`); `UIRenderer` additionally needs caller-supplied SPIR-V and ignores the draw list's corner radius (`UIRenderer.h:87-96`; `UIRenderer.cpp:205-265`).
- Impact: Two retained-mode implementations and two renderers exist with one used; roughly 4k lines plus an ABI are maintenance and migration surface with no runtime behavior.
- Origins: `G-RENDER-01`, `G-RENDER-03`, `G-MUI-01`
**GAP-52 · contradictory · High · Host/Engine, Render, RHI, Managed.** Frame ownership is split across the native host and the managed pipeline with no contract, and the shadow prepass is managed while its frame data is native.
- Evidence: Native opens the command list and presents (`Engine.cpp:79-93,676`); managed records and closes it (`RenderPipelineManager.cs:122-214`; `CommandBuffer.Submit` -> `VspRhi_EndFrame`, `RhiExport.cpp:168`); `RenderCore` falls back to a clear pass if the list is malformed (`VulkanRenderer.cpp:1595-1617`); native builds light-space matrices and the shadow slot (`VulkanRenderer.cpp:1080-1192`; `RenderCore.cpp:463-581`) but the depth-only shadow pass is managed (`ShadowMapRenderer.cs`, invoked at `RenderPipelineManager.cs:151-166`).
- Impact: The layer named Render is a forwarder; ownership of frame lifetime and pass ordering is implicit, blocking any render-thread or pass-scheduler change.
- Origins: `G-RENDER-02`, `G-VK-03`
**GAP-53 · fragile · High · RHI, VulkanRHI, Managed.** There is one global mutable command list, no concurrency design, and silent command loss at the limit.
- Evidence: `RenderCore` is a process singleton with one command array mutated from the frame thread (`RenderCore.h:27-284`); commands past the configured cap are dropped with one warning (`RenderCore.cpp:155-175`); no locks, double buffering or ownership handoff; the backend plays it into one command buffer per frame-in-flight slot (`VulkanRenderer.cpp:836-953`).
- Impact: The design cannot support a render thread as-is; dropped commands degrade visuals silently; a command-list handoff contract does not exist.
- Origins: `G-RHI-01`
**GAP-54 · fragile · Critical · VulkanRHI, RHI.** RHI resource handles are recyclable slot indices without generations; a stale handle can address a different resource.
- Evidence: `FindResource` checks only bounds and `bIsActive` (`VulkanRenderer.cpp:69-83`); creation recycles the first inactive slot (`508-519,645-655,713-723,799-809`); only `GpuAllocationHandle` carries a generation (`VulkanGpuAllocator.h:115-132`); UI layout handles also carry one, RHI handles do not.
- Impact: Use-after-destroy silently rebinds to a new resource instead of failing; validation layers cannot catch it because the handle is legal.
- Origins: `G-RHI-02`
**GAP-55 · missing · High · RHI, VulkanRHI.** The RHI has no resource-state or barrier API; transitions are expressed only through render-pass declarations.
- Evidence: `IGraphics.h` has no barrier/state method; the swapchain and offscreen render pass families must declare identical attachments and subpass dependencies by hand (`VulkanSwapChain.cpp:251-295` vs `VulkanRenderer.cpp:1895-1924`); explicit transitions exist only in three hard-coded helpers (`VulkanImage.cpp:222-280`; `VulkanRenderer.cpp:2355-2395,2685-2720`).
- Impact: Adding a pass type or reusing a target between arbitrary passes has no supported way to express dependencies; correctness is convention-based and driver-dependent.
- Origins: `G-RHI-03`
**GAP-56 · fragile · High · VulkanRHI, RHI.** GPU synchronization is device-wide and per operation; there is no deferred deletion, staging ring or per-resource fences.
- Evidence: Every destroy, texture create, swapchain recreation, readback, capture and static upload blocks on `vkDeviceWaitIdle`/`vkQueueWaitIdle` (`VulkanRenderer.cpp:530-535,561-608,666,704-711,820,2330,2638`; `VulkanDevice.cpp:486-505`; `VulkanSwapChain.cpp:68`); `UpdateBuffer` allocates and destroys a staging buffer and submits a one-time command buffer per call.
- Impact: Resource churn (loads, UI atlas growth, editor viewports) serializes CPU against GPU; frame-in-flight is used only to reuse command buffers, not to hide latency.
- Origins: `G-RHI-04`
**GAP-57 · underspecified · Medium · VulkanRHI.** Presentation and format policy are hard-coded, and a surface with more than 8 images refuses to start.
- Evidence: MAILBOX else FIFO; `B8G8R8A8_UNORM`+`SRGB_NONLINEAR` else `formats[0]`; OPAQUE composite alpha (`VulkanSwapChain.cpp:599-634`); image count is clamped to surface min/max but the renderer hard-fails beyond 8 (`VulkanSwapChain.cpp:112-138`; `VulkanRenderer.cpp:854-859`).
- Impact: Vsync/tearing and HDR-ish output are not expressible; some surfaces make the engine refuse to run instead of clamping.
- Origins: `G-VK-01`
**GAP-58 · fragile · High · VulkanRHI.** Bindless descriptor writes drain the device on texture creation, and destroyed textures leave stale descriptors.
- Evidence: `CreateTexture` takes `vkDeviceWaitIdle` before writing the slot into every per-frame set (`VulkanRenderer.cpp:704-711`); `DestroyTexture` frees the slot but never clears the descriptor (`726-737`); slots are re-acquired by scanning for the lowest unused index (`1994-2048`).
- Impact: Texture churn stalls the device; a stale slot can name a destroyed image view until overwritten (validation-layer and undefined-behavior hazard).
- Origins: `G-VK-02`
**GAP-59 · missing · Medium · UI, Thirdparty.** Text has no OpenType shaper or bidi; HarfBuzz is vendored but never referenced or linked.
- Evidence: `Font` uses `FT_Get_Char_Index` and legacy `FT_Get_Kerning` only (`Font.cpp:237-311`); no first-party `hb_*` symbol or HarfBuzz header use and no project links HarfBuzz; `VspUI.vcxproj` only adds FreeType2.
- Impact: Complex scripts, ligatures, mark positioning and bidi are absent; the vendored HarfBuzz tree is dead weight.
- Origins: `G-UI-01`
**GAP-60 · missing · Medium · UI.** Text layout has no wrapping, alignment or constraints.
- Evidence: `LayoutText` breaks on newline and advances one pen (`Font.cpp:237-311`); `UILayout` has no alignment, wrapping or constraint solving (`UILayout.h:89-98`); a Label's Auto size is the single-run measured text.
- Impact: Text cannot flow to a width; a text-heavy editor panel must pre-wrap outside the engine.
- Origins: `G-UI-02`
**GAP-61 · fragile · Medium · UI, Managed.UI.** The font atlas is fixed-size with no eviction; overflow permanently drops glyphs and each new glyph re-uploads the whole atlas.
- Evidence: One shelf-packed atlas per `Font` at the configured size (`Font.cpp:717-766`); on overflow the packer reports once and refuses new glyphs (`768-804`); each rasterized glyph bumps the atlas version and managed UI re-uploads the full atlas and rebuilds the draw list (`UiRenderer.cs:218-241`).
- Impact: Large scripts and locales can exhaust the atlas invisibly; per-glyph full-atlas upload is O(atlas).
- Origins: `G-UI-03`
**GAP-62 · underspecified · Medium · UI, Interop.** Native UI state is process-global and its input routing is unreachable.
- Evidence: One `UILayout` tree, one `UiFrame`, one `TextSystem` for the process (`UILayout.h:120-121`; `UiFrame.h:85-87`; `TextSystem.h:29-58`); `PushPointerEvent`/`RoutePointerEvent` implement hover/pressed/click but nothing feeds them (`UiFrame.cpp:207-298`; no caller outside Interop).
- Impact: Editor multi-viewport cannot be expressed natively, and the entire native event-routing code is dead.
- Origins: `G-UI-04`
**GAP-63 · fragile · High · Managed.UI, Resource, Game.** The engine's UI shader is project content, not engine content.
- Evidence: `UiRenderer` loads shader `UiQuad` (`UiRenderer.cs:49,105-109`; `ui.yaml:119`) but `Engine/Resources/Shaders/Runtime` has no `UiQuad.vsf`; the only source is `Assembly/Assets/Shaders/UiQuad.vsf` (verified); a project without it gets no interface.
- Impact: The editor overlay depends on the game's content; an alternative project silently loses all UI.
- Origins: `G-MUI-02`
**GAP-64 · underspecified · Low · Managed.UI, Managed.** Test code ships inside runtime assemblies through a second execution path.
- Evidence: `IMGUIUtility` carries a 755-line self-test partial inside `Engine.Managed.UI` (`IMGUIUtility.SelfTest.cs:26-755`); the game render pipeline executes it plus engine self-tests inline (`LitCubeRenderPipeline.cs:432-528`); `Engine.Managed` also carries rendering self-test files.
- Impact: Shipped binaries carry test logic; one test path is distinct from the registered-suite harness and cannot be disabled.
- Origins: `G-MUI-03`

### 4.6 Managed object model and binding (5 entries)

**GAP-65 · fragile · High · Managed/Engine.Managed, Interop.** Managed wrapper validity is not native validity; stale wrappers forward calls that the scene silently drops.
- Evidence: `Object.IsValid` is `NativeHandle != 0` (`Object.cs:23`); `VspObject_IsValid` is declared but never called (`SceneImpl.cs:26`); `GameObject.Destroy` zeroes only its own wrapper (`GameObject.cs:105-110`); native resolve validates kind and generation and returns null for stale handles (`Object.h:34-61`; `Scene.cpp:58-80`), and interop reports failure only by return code.
- Impact: Selections, saved scenes and handle-keyed dictionaries hold handles across frames; a wrapper can look valid while every operation is a no-op, with no diagnostics.
- Origins: `G-MANAGED-02`
**GAP-66 · fragile · High · Managed/Engine.Managed, Interop.** Freed `GCHandle` values are never invalidated or tracked.
- Evidence: `DestroyInstance` frees the handle (`NativeBridge.cs:554-559`); `GetInstanceFromHandle` calls `GCHandle.FromIntPtr` on whatever pointer arrives (`643-650`); the only guard is the native instance table, removed in the same call (`ScriptHost.cpp:19-29,198-205`).
- Impact: A double destroy or late callback operates on a freed handle, which is undefined behavior in the CLR; no managed registry can validate identity.
- Origins: `G-MANAGED-05`
**GAP-67 · fragile · Medium · Managed/Engine.Managed, World.** The only scene walk is an un-snapshotted count/handle enumeration.
- Evidence: `GetLiveCount()` then `Get...Handle(index)` is used in every walk (`SceneSerializer.cs:210-213`; `RenderPipelineManager.cs:453-456`; `Mesh.All:201-214`; `Rigidbody.All:44-57`); mutation between loops shifts indices, so `DirectionalLight.All` trims while `Mesh.All`/`Rigidbody.All` do not; `Rigidbody.Get` builds the whole array for one lookup (`Rigidbody.cs:62-70`).
- Impact: Callers must defend individually; one missing defense silently skips or duplicates objects.
- Origins: `G-MANAGED-11`
**GAP-68 · contradictory · Medium · Managed/Engine.Managed, World.** The managed type hierarchy does not mirror the native component model.
- Evidence: `Camera`, `Collider` and `Rigidbody` derive from `Object` (`Camera.cs:32`; `Collider.cs:41`; `Rigidbody.cs:22`) although the scene stores them as their own object kinds, while `DirectionalLight` derives from `Component` (`DirectionalLight.cs:33`); `Renderer.GetMaterial` takes `Component` (`Renderer.cs:18`); `Component.OnHandlesAssigned` is called only for `ScriptBehaviour` (`NativeBridge.cs:498`).
- Impact: Component-generic helpers cannot accept the attached types; the wrapper hierarchy encodes a model the native scene does not have.
- Origins: `G-MANAGED-12`
**GAP-69 · missing · Medium · Managed/Engine.Managed.** There is no managed shutdown hook; bridge statics are never reset, and game unload is a side effect of render-pipeline release.
- Evidence: The bridge table has no shutdown slot (`NativeBridge.cs:115-152`); `loadedAssemblies`, `cachedScriptTypes`, `gameModule`, `hasDiscoveredGameModules` and `hasHookedDependencyResolver` are process-lifetime statics with no reset (`58-67`); `IGameModule.OnGameUnload` is reached from `ReleaseRenderPipeline` (`585-596`); the runtime is closed only by `hostfxr_close` (`DotnetHost.cpp:290-318`).
- Impact: A second initialization or managed reload would see stale state; scripts cannot be enumerated or closed from managed code.
- Origins: `G-MANAGED-13`

### 4.7 Editor and game application (5 entries)

**GAP-70 · missing · Medium · Editor, Host/Launch.** The editor is reachable only as the whole process application.
- Evidence: `EditorApplication.Start` is called only by `EditorGameModule.OnGameLoad` (`EditorGameModule.cs:48`); `game.manifest` never loads `Editor.dll`; the 'game opened the editor over its own run' branches (`EditorApplication.cs:209-218,263-268`) have no entry point.
- Impact: Editor-over-game mode is dead; the editor cannot be hosted as a module by another application.
- Origins: `G-EDITOR-01`
**GAP-71 · contradictory · Medium · Editor.** Editor layout freezes after the first click, and docking is state without a layout engine.
- Evidence: Any press inside any window sets `hasMovedAWindow` (`EditorApplication.cs:361-371`) and `LayoutWindows` returns before assigning rectangles (`383-393`); after the first interaction only `ClampToViewport` bounds windows; the flag is set by a click, not a move; `DockSide`/`DockedBounds`/`DockTo`/`Undock` exist (`EditorDockWindow.cs:44-90`) but no code lays windows out by dock side and only self-tests call `DockTo`.
- Impact: The editor never re-lays-out after the first interaction; a dragged-out window cannot be docked back except by API call.
- Origins: `G-EDITOR-02`, `G-EDITOR-03`
**GAP-72 · underspecified · Medium · Editor, Managed.Profiler.** The plugin model supports exactly one hard-coded plugin.
- Evidence: The editor searches the literal assembly name `Engine.Managed.Profiler` (`EditorApplication.cs:556`) and returns the first `IEditorPanel` (`593-609`); a second plugin assembly or a second panel is ignored; `profiler.yaml` `panel.*` is read even when the plugin is absent (`80-83`).
- Impact: The extension point is nominal; third-party panels and multiple panels require code changes.
- Origins: `G-EDITOR-04`
**GAP-73 · duplicated · High · Editor, Tools.** The project model is embedded in the project window and re-declared, divergently, in the build tool.
- Evidence: `ProjectWindow.cs` (971 lines) contains `Project`, `ProjectFile`, `ProjectAssets` and the window; `Engine.BuildTool.ProjectDescriptor` re-declares the descriptor with divergent key sets (`ProjectDescriptor.cs:8` vs `ProjectWindow.cs:60`); the editor reads `project.{name,version,gameAssembly,defaultScene}` plus `paths.{shaderSourceDirectory,assetDirectory,sourceDirectory,outputDirectory}` and `resources.saveFormat`, while the build tool reads a different subset and never `gameAssembly/sourceDirectory/outputDirectory/saveFormat`.
- Impact: A descriptor member's effect depends on which tool reads it; project I/O cannot be reused or validated once.
- Origins: `G-EDITOR-05`
**GAP-74 · underspecified · Medium · Editor, Tools.** The editor's shader-build trigger ignores content that affects shaders.
- Evidence: The signature hashes handles, parent handles, names and component type names (`EditorApplication.cs:1252-1269`); material colours/keywords, lights and stored shader names cannot trigger a rebuild; `VspBuildTool.exe`/`HLSLCC.exe` must sit beside the executable and are only logged when missing (`1129-1143`); `AddTab`/`TabCount`/`ActiveTabIndex` (`EditorWindow.cs:195-208`) have no caller, so the tab-bar branch (`370-383`) is never exercised.
- Impact: A shader-affecting edit can be missed until a different change triggers a rebuild; dead tab API hides untested layout.
- Origins: `G-EDITOR-06`

## 5. Merge and contradiction log

### 5.1 How IDs were merged

These 18 entries absorb more than one originating ID because the module documents describe one root cause from two sides. All other 56 entries map one-to-one.

| Entry | Absorbed IDs | Merge rationale |
|---|---|---|
| GAP-01 | G-STARTUP-02, G-STARTUP-03 | One root cause: no init-phase ownership; the missing PreInit/Init split and the drift between documented and code order are the same absence. |
| GAP-05 | G-STARTUP-06, G-CORE-04 | The fatal path's unreachability and its teardown bypass are two consequences of one error-propagation contract that was never wired. |
| GAP-06 | G-STARTUP-07, G-STARTUP-13 | One loose host ABI contract: unused version guard, unset config field, deferred assembly validation. |
| GAP-07 | G-STARTUP-08, G-STARTUP-14 | One launch-shell story: Win32-only implementation plus unreachable surface/options. |
| GAP-08 | G-STARTUP-09, G-CORE-01, G-TOOLS-05 | One build-system incoherence: CMake unconfigurable, Core target missing, build tool describing CMake while running MSBuild. |
| GAP-11 | G-MANAGED-06, G-STARTUP-12, G-MANAGED-09 | One ABI-maintenance root cause seen from bridge table, DllImport duplication and hand-maintained binding. |
| GAP-13 | G-TOOLS-01, G-TOOLS-06 | One build-pipeline orchestration defect: no production caller and no end-to-end dry-run. |
| GAP-16 | G-TOOLS-04, G-TOOLS-08 | One test-wiring problem: VspTests not staged and declared dependencies that do not match use. |
| GAP-25 | G-CORE-08, G-CORE-09 | One input-semantics contradiction: capability advertised but dropped, focus defined twice. |
| GAP-27 | G-CORE-11, G-MANAGED-08 | Duplicate config layers: parallel value trees and three YAML subsets are the same ownership failure. |
| GAP-28 | G-CORE-12, G-SHADER-02 | The duplicated `.vsfo` header is reported by both the Core and shader analyses; it is one file pair. |
| GAP-35 | G-WORLD-02, G-MANAGED-01, G-MANAGED-07 | One persistence root cause: native serializer absent, managed JSON lossy, two parent-link models. |
| GAP-36 | G-WORLD-03, G-MANAGED-03 | One lifetime problem: no native shader destroy and no managed release path. |
| GAP-42 | G-PHYS-01, G-PHYS-05 | One solver-scaling story: single-threaded, quadratic and capped are aspects of the same absent scaling design. |
| GAP-50 | G-SHADER-03, G-SHADER-04 | One tooling/runtime drift: absent runtime compile path, advertised SPIRV-Cross, stale header and non-relocatable artifacts. |
| GAP-51 | G-RENDER-01, G-RENDER-03, G-MUI-01 | One dead-stack root cause: native UI + renderer + ABI implemented and unused, with the UIRenderer contract gap as a detail. |
| GAP-52 | G-RENDER-02, G-VK-03 | One ownership split: native frame data vs managed pass execution is the same boundary problem seen from Render and Vulkan. |
| GAP-71 | G-EDITOR-02, G-EDITOR-03 | One editor-layout subsystem defect: freeze flag and state-only docking share the absent layout engine. |

### 5.2 Contradictions resolved by reading the code

1. **Scene handles do have generations (module 04 is wrong).** `G-MANAGED-02` in `04-managed-runtime.md` states that scene handles have no generation field. The code contradicts it: `Object.h:34-41` defines an 8-bit generation at bit 20 and `Scene::ResolveHandle` compares the full handle (`Scene.cpp:58-80`), so a recycled slot rejects a stale handle. What remains valid from that gap is the managed-wrapper side: `Object.IsValid` only checks the local non-zero handle and `VspObject_IsValid` is never called (`Object.cs:23`; `SceneImpl.cs:26`). GAP-65 therefore keeps the managed-validity claim and drops the native-generation claim; the generation-free statement belongs to RHI handles only (GAP-54).
2. **Shader SPIR-V export is not hardcoded to pass 0 (module 02 overstates).** `G-RES-04` says the interop export for per-stage reflection and SPIR-V always reads pass 0. Only `VspShaderAsset_GetPassStageReflectionSummary` hardcodes `Variant->Passes[0]` (`AssetExport.cpp:171`); the SPIR-V and per-pass reflection exports resolve the requested pass through `ResolvePass(uShaderHandle, uVariantIndex, uPassIndex)` (`AssetExport.cpp:331-432`). GAP-47 is scoped to the reflection-summary export.
3. **`VulkanRenderer.cpp` is at `VulkanRHI/Src/`, not `VulkanRHI/Internal/VulkanRHI/`.** Module 03 cites the internal directory; `find` shows `Engine/Source/Runtime/VulkanRHI/Src/VulkanRenderer.cpp` and no such file under `Internal/`. All GAP-52/54/56/58 citations use the real path.
4. **The `ScriptHost` teardown bug is reported twice.** Module 00 (`G-STARTUP-11`) and module 04's closing note describe the same forward-loop/`RemoveAt` bug. GAP-10 is the single entry; it is the most consequential cross-module duplicate in the source set.
5. **Module 05's file counts disagree with the brief, not with the code.** The brief's nominal counts (48 UI files, 11 editor files, 23 build-tool files, 15 test files) do not match the working tree (44, 7, 19, 11 `.cs`). The module document is correct; the discrepancy is an evidence caveat, not an architecture gap and is not catalogued.
6. **Fatal path, service registry, and init order are consistent across modules.** Modules 00/01 agree that no subsystem owns init and that the fatal path is unwired; the merged entries preserve both original IDs rather than arbitrating between them.

## 6. Derivation method, confidence and limits

**Method.** (1) Every section 8 of the six module documents was extracted verbatim into an ID inventory (96 IDs). (2) IDs with the same root cause were grouped into a single cross-module entry listing all IDs; entries with distinct causes were kept separate. (3) Each entry was re-expressed as statement, evidence (`path:line`), impact, class, severity and affected modules. (4) Representative claims were spot-verified directly in the working tree before publication: `ScriptHost::Shutdown`/`ArrayList::RemoveAt`; the six uncaught lifecycle entry points; `BridgeFunctions.h` table shape and `engine.yaml:98`; `Scene::ResolveHandle` and the handle bit layout; the RHI `FindResource` lookup and recycle loops; `RenderCore::AddCommand` limit behavior; scene-slot recycle code; the empty `ScriptHost` shutdown guard; `SceneSerializer::ToJson`; `Shader.cs` having no destroy; `ShaderLibrary.h:45-47` vs the `.vsfo` reader; the 542 `CSHARP_EXPORT` count; the absent root `CMakeLists.txt`/`CMake/` and absent `LaunchPlatformWindows.cpp`; `StageRuntime`/`EngineHost` outputs; `SetEnvironmentVariableValue` having no callers; the duplicated `VsfoFormat.h` (diff: one comment); the duplicated `defaultShape` require; `UIRenderer` having no call site; `UiQuad.vsf` existing only under `Assembly/`; `ProfilerNative` being uncalled; the profiler having no instrumentation call sites; `JobSystem` submit methods having no callers; `EngineHost.h` init-order comment vs `Engine.cpp`; and the bridge delegate `StdCall` attributes. That is 20+ independent verifications across all six source areas.

**Confidence.** Entries whose primary claim was re-read in code are high confidence; entries carrying a behavioural conclusion that would need a run (for example the visible stepping from fixed-step physics, GPU stall impact, or acceptance over-reporting) are medium confidence even though their mechanism is cited. Line numbers come from the working tree as read during analysis; they can drift with edits, so the cited file and symbol name are the durable part of the evidence.

**Limits.** This is static analysis: no build and no run were performed, so nothing here measures runtime impact, and no gap is ranked by exploitability. The module documents' line citations were trusted where not re-verified; a stale offset would not change an entry's conclusion. Third-party code, `Engine/Binaries`, `Engine/Intermediate`, generated files and git history are out of scope. The f1 reference structure is deliberately not used anywhere in this deliverable.

**What this list is not.** It is not a work plan: it does not rank effort, propose fixes or chain ordering. That is deliverable (c), which consumes the GAP IDs above. It is also not a statement that every entry must be fixed; several (soft bodies, native UI, `launch.yaml`) are candidates for deletion rather than repair, and the improvement proposal makes those calls explicitly.