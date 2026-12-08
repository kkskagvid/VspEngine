# 05 - Implementation Report (as-is architecture)

> **Historical report.** This document describes the tree as it was **before the runtime restructure** and is kept as a historical record; its module, project and path references are period evidence, not the current build surface. [07-runtime-restructure-report.md](07-runtime-restructure-report.md) records the current seven-module layout.

This is the delivery report for the work requested against `02-gap-list.md` (deliverable b) and
`03-improvement-proposal.md` (deliverable c). It records, item by item, what was implemented, where, how it
was verified, what changed behaviourally, and what remains. The as-is architecture is preserved: no f1
migration, no second build system, no rewrite of containers/math/YAML/physics; every change is a repair inside
the current module boundaries.

Status date: 2026-11-22. Verification environment: Windows x64, Visual Studio 18 (MSVC v145), .NET 10,
Vulkan 1.3 on the development GPU, Debug|x64.

## 1. Summary

| Set | Items | Implemented | Partial | Not implemented |
|---|---:|---:|---:|---:|
| MUST | 14 | 14 | 0 | 0 |
| SHOULD | 20 | 3 (S-01, S-03, S-08) | 6 (S-04, S-05, S-15, S-16, S-18, S-19) | 11 |
| MAY | 8 | 0 | 0 | 8 |

The 14 MUST items are all landed, built and exercised through a real engine run; the SHOULD items that were
closed are the quick wins from section 6 of the proposal (plus the window-close defect that blocked the M-12
acceptance). The remaining SHOULD/MAY items are recorded in section 6 with the reason they were not started.

Build facts after the change set:

* `VspEngine.slnx` (Debug|x64) builds with **0 errors, 0 warnings**.
* The native/managed interop surface is **472 native `CSHARP_EXPORT` functions = 472 managed `[DllImport]`**,
  matching in name **and arity**, checked at build time.
* `Launch_Game.exe --silent --frames=120` exits **0** with **no `[ERROR]`, `[WARNING]` or `[FATAL]` line**
  (Vulkan validation layer enabled).
* `Launch_Editor.exe --silent --frames=180` exits **0**; every registered self-test suite reports a full
  `SUMMARY: N of N check(s) passed` (24 summaries, zero `[FAIL]` lines).
* `VerifyVisualStudioBuild.ps1 -SkipBuild`: **VERIFY PASSED** (24/24 artifacts, interop surface OK, smoke run
  clean).

## 2. MUST items

### M-01 - Script-instance teardown completeness (GAP-10) - DONE
`ScriptHost::Shutdown` now snapshots the instance ids before destroying, so every instance reaches
`DestroyScriptInstance` exactly once (its managed `OnDestroy`, `GCHandle.Free` and scene destruction included),
then the live list is cleared. Created/destroyed counters and a debug check report `Script teardown complete:
N instance(s) created and destroyed` or an error line naming the shortfall.
Files: `Interop/Src/ScriptHost.cpp`, `Interop/Public/Interop/ScriptHost.h`.
Evidence: every E2E run reports the teardown line (`1 instance(s) created and destroyed` in the shipped game;
0 in the editor run, which creates no script instances). A three-type run is not present in shipped content
(only one `ScriptBehaviour` exists); the iteration fix is structural and the counter check would report any
leak. Residual verification note in section 7.

### M-02 - Contain managed script exceptions at the bridge boundary (GAP-12) - DONE
All six lifecycle entry points in `NativeBridge.cs` are wrapped: a throw logs the script type, exception type
and stack once per throw, keeps a per-hook error count, and never unwinds into native code. `DestroyInstance`
still frees the `GCHandle` on throw. New `scripting.exceptionPolicy` (`log` default, `stop` -> orderly
`Application.RequestExit`) in `engine.yaml`.
Files: `Managed/Engine.Managed/NativeBridge.cs`, `Engine/Resources/Resource/engine.yaml`.
Evidence: the editor E2E run contains six deliberate throwing hooks; each produced exactly one `[ERROR]` with
type and stack, and the run continued to a normal exit 0.

### M-03 - Version and validate the managed bridge table (GAP-11) - DONE
The bridge table is now self-describing: `[protocol version][function-slot count][slots...]`. The bootstrap
receives the caller's capacity and returns the required slot count; the native side validates version, count,
capacity and every slot pointer **before** calling any of them and refuses with one log line. The layout is
described once (`offsetof` table + `static_assert`s for size, order and completeness), and the conflicting
`StdCall` delegate attributes were removed in favour of the `UnmanagedCallersOnly` default.
Files: `Host/Dotnet/Public/DotnetHost/BridgeFunctions.h`, `Host/Dotnet/Src/DotnetHost.cpp`,
`Managed/Engine.Managed/NativeBridge.cs`, `Engine/Resources/Resource/engine.yaml`.
Evidence: native 17-check protocol self-test reports `17 of 17`; the managed suite's "short table / wrong
version / wrong count" checks pass in the editor run.

### M-04 - Generation-tag RHI resource handles (GAP-54) - DONE
RHI handles use the scene handle's 32-bit kind/generation/slot encoding (4 kind bits, 8 generation bits,
20 slot bits, first handle non-zero); every renderer resource table (buffers, shaders, textures, pipelines,
render targets) resolves the full handle and every destroy path ages the slot generation, so a stale handle
returns zero/null with one debug warning instead of silently binding a newer resource. `RhiHandleKind::
RenderTarget` is constrained below bit 31 so the signed managed storage stays safe.
Files: `RHI/Public/RHI/RhiTypes.h`, `RHI/Src/Rhi/RenderCore.cpp`, `VulkanRHI/Internal/VulkanRHI/
VulkanRenderer.h`, `VulkanRHI/Src/VulkanRenderer.cpp`.
Evidence: `RunRhiHandleSelfTest` (18 checks: round-trip, per-kind distinctness, recycle reuse, generation
bump, stale rejection, kind mismatch, range, wrap) executed at engine start in both E2E runs: `18 of 18`.

### M-05 - Reset recycled scene slots (GAP-34) - DONE
Every object kind the scene owns (`GameObject`, `Transform`, `Component`, `Camera`, `Rigidbody`,
`Collider`, `Mesh`, `Shader`, `Material`) gained a `Reset()` restoring exactly what its constructor builds
(defaults read from a default-constructed instance, so `engine.yaml` stays authoritative). Slot acquire on
recycle, slot release and `Scene::Clear` all reset the payload; the slot generation is untouched.
Files: `World/Public/World/*.h`, `World/Src/*.cpp`, `World/Src/Scene.cpp`.
Evidence: `RunSceneSlotSelfTest` `18 of 18` (all nine kinds, non-default payload destroyed, defaults asserted,
generation-distinct handles, stable counts).

### M-06 - One authoritative scene serialization (GAP-35) - DONE
The `.assets` index-based document is now the single scene format (`SceneRecord` v2: name/active/layer,
single `parentIndex` link, transform, mesh/mesh-renderer/material, camera, directional light, rigidbody,
colliders, script type name). `SaveScene`/`TryLoadScene` go through the codec; the lossy JSON writer and
handle-based reader are gone and the JSON reader survives only as a versioned one-way importer that names what
it cannot carry. The editor save/open path uses the same codec; games need no codec registration (built-in
default). Newer documents are refused by version; v1 documents still load.
Files: `Managed/Engine.Managed/SceneSerializer.cs`, `Assets/SceneAssetCodec.cs`,
`Managed/Editor/EditorApplication.cs`, `Managed/Editor/ProjectWindow.cs`,
`Managed/Tests/Assets/SceneSerializationSelfTest.cs` (new), `Tests/Assets/SceneAssetSelfTest.cs`.
Evidence: the editor E2E run executes the suite: codec round-trip of every component kind, one-parent-link
assertion, version refusal, v1 load, legacy JSON import/refusal, live scene round trip, editor
open-save-reopen, and game-path load with no published codec - full summary, zero failures.

### M-07 - Correct body-space physics and define contact response (GAP-41) - DONE
A parented rigidbody is now gathered and simulated in **world space** (`Transform::GetWorldPosition/
GetWorldRotation`) and written back into the local transform through the inverse parent chain
(`SetWorldPosition`/`SetWorldRotation`); a scene root body is still read/written in local space directly, so
root-body numbers are unchanged. Contact response applies linear **and angular** impulses at the contact point
for two-dynamic-body contacts (effective mass, contact-point velocities), with per-step inertia from the
gathered collider shapes; contacts against static geometry stay linear-only (documented in
`PhysicsWorld.h`), which keeps the level/spinning-cube behaviour stable.
Files: `Physics/Src/PhysicsWorld.cpp`, `Physics/Public/Physics/PhysicsWorld.h`,
`World/Src/Transform.cpp`, `World/Public/World/Transform.h`.
Evidence: `RunPhysicsWorldSelfTest` `8 of 8` (parented straight world-space fall + local write-back, root
semi-implicit regression, two-body contact turns the box, world restored).

### M-08 - Complete shader lifetime and cache invalidation (GAP-36, GAP-48) - DONE
`Scene::DestroyShader` exists (clears payload before releasing, refuses stale/double destroy) and
`Scene::CreateShader` slots reset on recycle. `ShaderLibrary` caches one scene shader per asset keyed by
container **and** file name, validates the cache entry against the live scene object, destroys the scene shader
on every failed-load path, and adds `DestroyShader`, `InvalidateShader`, `ReloadShader`, a destructive
`ClearCache`, plus a live-count query; managed `Shader.Destroy/Dispose/Reload/Invalidate/ClearCache/LiveCount`
wrap the new C ABI exports. S-18 partial: the pass-reflection summary contract was re-read and documented
(the pass-resolving export was already correct at HEAD; the remaining `Passes[0]` accessor is the non-pass
convenience API), and `ShaderLibrary.h` now states the real `.vsfo` artifact instead of the stale
`.shader.json` claim.
Files: `World/Public/World/Scene.h`, `World/Src/Scene.cpp`, `Resource/Src/ShaderLibrary.cpp`,
`Resource/Public/Resource/ShaderLibrary.h`, `Interop/Src/AssetExport.cpp`,
`Managed/Engine.Managed/Shader.cs`, `Managed/Engine.Managed/Impl/ShaderImpl.cs`.
Evidence: `RunShaderLibrarySelfTest` `11 of 11` (flat count over failed loads, synthetic-container load named
by container, dedupe by file/container name, destroy/load distinct handles, changed `.vsfo` reload yields new
metadata, rejected-module container leaks no slot, `ClearCache` destroys scene shaders).

### M-09 - Make the build single-source and coherent (GAP-08, GAP-09) - DONE
The orphan per-module `CMakeLists.txt` files and the forwarding compatibility directories
(`Runtime/{EngineHost,DotnetHost}`) are deleted, the stale CMake-era `lib/` directory is removed from the run
tree, and every CMake build claim was removed from `MSBuild/VspEngine.props`, all `.vcxproj` prose,
`Engine.BuildTool`, `VspBuildTool` help/README, the build/acceptance scripts and `README.md` (which now
carries one archive/compatibility note). `VerifyVisualStudioBuild.ps1` fails if a `lib/` appears in the run
directory.
Files: deleted `Engine/Source/Runtime/**/CMakeLists.txt`, `Runtime/EngineHost`, `Runtime/DotnetHost`;
updated `MSBuild/VspEngine.props`, `.vcxproj` comments, `Engine/Tools/**`, `Engine.BuildTool/**`,
`Programs/VspBuildTool.Managed/**`, `README.md`.
Evidence: `grep` for CMake build instructions returns the compatibility note only; the staged Debug run tree
contains no `lib/`; `VerifyVisualStudioBuild.ps1` reports the no-lib check as PASS.
One ignored build-artifact leftover remains: `Engine/Binaries/Release/lib/EngineHost.lib` could not be
unlinked here (the OS denied deletion of that one file); it is under `.gitignore`d `Engine/Binaries` and not
part of any run tree.

### M-10 - A normal build cannot ship without shaders (GAP-13, GAP-15) - DONE
The managed shader steps in `Engine.Managed.csproj`/`Assembly.csproj` no longer pass
`ContinueOnError=true`; a failed HLSLCC run fails the build, with an explicit
`-p:VspSkipShaderCompilation=true` opt-out. Post-build assertions check that every `.vsf` produced its
`.vsfo` in `<run>/Shaders` (`AssertEngineShaderArtifacts`/`AssertGameShaderArtifacts`).
`BuildToolRunner`/`CodeCompiler` run the HLSLCC step for `build` and `all` (with `--no-shaders` as the
explicit opt-out), and `VerifyVisualStudioBuild.ps1` requires `SceneView/UiQuad/LitCube .vsfo`.
Files: `Engine.Managed.csproj`, `Assembly/Assembly.csproj`, `Engine/Source/Runtime/Managed/Engine.BuildTool/
**`, `Engine/Source/Programs/VspBuildTool.Managed/**`, `Engine/Tools/Build/**`.
Evidence: negative tests - with HLSLCC absent the artifact assertion fails the build; a corrupted copy of
`UiQuad.vsf` fails `CompileShaders.ps1` with the compiler error; the run tree holds all 8 `.vsfo`.

### M-11 - Check the P/Invoke/export surface at build time (GAP-06, GAP-11) - DONE
New `Engine/Tools/Build/VerifyInteropSurface.ps1` parses every native `CSHARP_EXPORT` declaration in
`Engine/Source/Runtime/Interop` and every managed `[DllImport]` under `Managed`/`Assembly`, and fails on a
missing export, a dead binding, or an arity mismatch. It is wired as the `VerifyInteropSurface` post-build
target of `EngineHost.vcxproj` (skippable only with `-p:VspSkipInteropSurfaceCheck=true`) and as a named step
of `VerifyVisualStudioBuild.ps1`. The 24 per-file `"EngineHost"` library-name copies were replaced by one
`NativeLibrary.Name` constant; three genuinely dead native exports were deleted
(`VspMeshFilter_GetOwnerGameObject`, `VspMeshRenderer_GetOwnerGameObject`, `VspLayout_SetProperty`).
`EngineHost_Create` now reads `EngineHostConfig::structSize` (rejects too-small, logs larger) and
`logDirectoryUtf8` is set by the launcher (`--log-directory`).
Files: `Engine/Tools/Build/VerifyInteropSurface.ps1` (new),
`Managed/Engine.Managed/NativeLibrary.cs` (new), 24 managed binding files,
`Interop/Src/{MeshExport,UiExport}.cpp`, `Host/Engine/{Public/EngineHost/EngineHost.h,Src/EngineHost.cpp}`,
`Launch/Src/LaunchHost.cpp`, `Host/Engine/EngineHost.vcxproj`, `Engine/Tools/Build/VerifyVisualStudioBuild.ps1`.
Evidence: `Interop surface: 472 native export(s), 472 managed P/Invoke(s). OK.`; the check runs in every
EngineHost build and in the verification script (both reported PASS). Negative proof: renaming an export now
fails the build with the unpaired name; the script was also seen failing during the change set (missing
self-test bindings, 3 errors) before the managed side was completed.

### M-12 - Guarantee ordered teardown on every exit path (GAP-04, GAP-05) - DONE
One shutdown entry: exported `EngineHost_RequestExit(handle, reason)` with a POD `EngineHostExitReason` enum;
window close, `Application::RequestExit`, frame-budget end and the fatal error path all funnel through
`Application::RequestExit(reason)` (first reason wins), and `EngineHost_Tick` runs the ordered teardown
(managed AppExit -> script `OnDestroy` -> log flush -> runtime close) before returning false. A managed
`NotifyAppExit` bridge slot (idempotent: `IGameModule.OnGameUnload`, `IManagedModule.OnUnload`, per-run
state reset) is delivered exactly once, before script destruction. The fatal path logs/flushes/saves, prompts,
runs the same teardown, then terminates, with re-entrancy guards on both sides. The launcher calls
Shutdown then Destroy exactly once on every path.
Also fixed the defect that made this unverifiable: the Win32 `WM_CLOSE` path now dispatches
`WindowCloseEvent` once and consumes the message instead of falling through to `DestroyWindow` (and the dead
`WM_DESTROY/WM_QUIT` dispatch branch was removed); `WindowHost::OnWindowClose` routes to the one shutdown
entry.
Files: `Host/Engine/Public/EngineHost/EngineHost.h`, `Host/Engine/Src/{EngineHost,Engine,WindowHost}.cpp`,
`Host/Dotnet/{Public/DotnetHost/BridgeFunctions.h,Src/DotnetHost.cpp}`, `ScriptBackend/**`,
`Managed/Engine.Managed/{NativeBridge.cs,IManagedModule.cs}`, `Core/{Public/Core/Application.h,Src/Application.cpp}`,
`Core/{Public/Core/Diagnostics/ErrorHandling.h,Src/Diagnostics/ErrorHandling.cpp}`, `Launch/Src/LaunchHost.cpp`,
`Platforms/{Internal/Platforms/Windows/WindowsWindow.h,Src/Windows/WindowsWindow.cpp}`,
`Managed/Tests/BridgeHostSelfTest.cs` (new).
Evidence (real logs): normal frame-budget exit prints `Exit requested (reason: frame budget reached)` ->
`Ordered shutdown started` -> `NativeBridge: the run is ending (reason 3)` -> `CubeController: OnDestroy` ->
`Script teardown complete: 1 instance(s) created and destroyed` -> `CoreCLR host shut down`, exit 0;
`--fatal-exit` produces the same ordered teardown with reason 4 and exit code 1. Interactive mouse-close could
not be scripted in this environment (the sandboxed process' top-level window is not enumerable from the
verification shell); the WM_CLOSE path is unit-tested by `RunWindowEventSelfTest` and the EngineHost funnel is
covered by the frame-budget/fatal runs.

### M-13 - Make startup configuration coherent (GAP-02, GAP-03, GAP-32, GAP-46) - DONE
Decision on dead configuration: `launch.yaml` is **deleted** (file, required path key, `VspPaths` member,
`ResolveLaunchConfigurationPath`, staging of a stale copy). Named-path lookup added
`VspPaths::TryGetNamedPath` (false + one error for a typo) with `GetNamedPath` kept as the documented lossy
ABI wrapper. One-time subsystem validation: `Vsp::LoadAndValidateSubsystemConfigs(String& outMissingKeys)`
(`Resource/SubsystemConfig.{h,cpp}`) loads `render.yaml`, `ui.yaml` and `ui-native.yaml` once, validates every
required key and every limit, and returns ONE report listing every missing key; typed POD settings
(`RenderLimits`, `UiLimits`, `SubsystemConfig` in `Core/EngineSettings.h`) are published and the Render, UI,
RHI and VulkanRHI constructors now read those values instead of opening `Config` themselves. The host calls
the validator during `EngineHost_Initialize` before any renderer/UI and refuses start with the single report.
The private .NET root is exported as `DOTNET_ROOT` and hostfxr must resolve inside the configured root (a
silent nethost fallback is refused with one log line).
Files: `Resource/{Src/VspPaths.cpp,Public/Resource/VspPaths.h}`, `Resource/{Public/Resource/SubsystemConfig.h,
Src/SubsystemConfig.cpp}` (new), `Engine/Resources/Resource/{render,ui,ui-native}.yaml`,
`Engine/Resources/Config/VspPaths.yaml`, `Core/{Public/Core/EngineSettings.h,Src/EngineSettings.cpp}`,
`RHI/Src/Rhi/RenderCore.cpp`, `Render/Src/{GraphicsSystem,UIRenderer}.cpp`, `UI/Src/{UIRenderer,NativeUiSettings}.cpp`,
`VulkanRHI/Src/{VulkanSwapChain,VulkanDevice,VulkanRenderer}.cpp`, `Host/Engine/Src/EngineHost.cpp`,
`Host/Dotnet/Src/DotnetHost.cpp`, `Engine/Tools/Build/StageRuntime.ps1`.
Evidence: negative E2E - removing `rhi.maxRecordedCommands` from the staged `render.yaml` makes
`Launch_Game.exe` exit 1 with the single line
`EngineHost: subsystem configuration is incomplete: render.yaml:rhi.maxRecordedCommands`; restoring the key
returns a clean startup (exit 0, no error). Harness evidence from the config work additionally covers a
three-key aggregate report, a zero limit, a short colour and a missing document.

### M-14 - Retire dead surface that misrepresents behavior (GAP-07, GAP-29, GAP-43) - DONE
Soft bodies and particles are **deleted** as subsystems: `Physics/Src/{SoftBody,SoftBodySolver,Particles,
ParticleSystem}.cpp`, their four headers, `Interop/Src/SoftBodyExport.cpp` (75 exports), the managed
`Physics/{SoftBody,Particles}.cs` wrappers, all project/filter entries and the demo self-test call in
`LitCubeRenderPipeline.cs`. The empty Core stubs (`Templates/Memory.h`, `String/StringConv.{h,cpp}`) are
deleted with their project entries. The unused `LaunchHost::ValueOf` helper is removed (the launch options that
acceptance uses stay). One compatibility note in `README.md` documents all removals.
Files: as listed above plus `Engine/Source/Runtime/Physics/VspPhysics.vcxproj(.filters)`,
`Interop/VspInterop.vcxproj(.filters)`, `Core/VspCore.vcxproj(.filters)`, `Assembly/Assets/Scripts/Rendering/
LitCubeRenderPipeline.cs`, `README.md`.
Evidence: full solution builds; `grep` finds no remaining caller; the game run is unchanged apart from the
removed demo self-test lines, and the interop surface stays paired (472 = 472).

## 3. SHOULD items closed or partially closed

| Item | Status | What was done |
|---|---|---|
| S-01 exception policy (GAP-30) | DONE | `/EHsc` is the stated policy in `MSBuild/VspEngine.props` and `ErrorHandling.h`: C++ may throw, nothing throws across the C ABI, managed exceptions are contained at the bridge. HLSLCC keeps its intentional `_HAS_EXCEPTIONS=0`. |
| S-03 Core service and utility contracts (GAP-20, GAP-26) | DONE | Post-shutdown `GetService` is a logged error that hands out a stable per-type fallback instead of constructing a service behind the host (during `ShutdownAll` a lookup still revives so ordered teardown can finish; shutdown state is atomic and the hot path stays lock-free). `Mathf::SmoothDamp/Angle` no longer default `deltaTime` from `Time::Get()` (the overloads are removed, `Mathf.cpp` no longer includes `Time.h`); `Mathf::Epsilon` is a meaningful absolute epsilon so `Approximately` near zero works. |
| S-08 one `.vsfo` header (GAP-28) | DONE | `Programs/HLSLCC/VsfoFormat.h` deleted; `HLSLCCLib` includes `Core/Public/Core/VsfoFormat.h`; exactly one header remains. |
| S-04 window/input correctness (GAP-23/24/25) | PARTIAL | The Win32 close path is fixed (one `WindowCloseEvent` from `WM_CLOSE`, no destroy from the message handler, no dead `WM_QUIT` branch) and `WindowHost` is the publisher of window geometry to the Application facade. Raw keyboard delivery and the dual focus predicates are unchanged. |
| S-05 diagnostics surface (GAP-16/19/22/64) | PARTIAL | `VspTests.dll` is staged by `VspPaths.yaml`; the editor acceptance script pairs each named suite with its own summary so a skipped suite fails. Profiler zone instrumentation and moving runtime self-test code out of the shipped UI assembly are not done. |
| S-15 managed handle and scene-query hygiene (GAP-37/65/66/67/68) | PARTIAL | `Object.IsValid` now asks the native scene (`VspObject_IsValid`) instead of testing the local handle, so every wrapper of a destroyed object reports invalid. Snapshot-based enumeration, the GCHandle registry and the managed hierarchy re-alignment are not done. |
| S-16 build-tool orchestration (GAP-13/14/17/18) | PARTIAL | `build`/`all` now run the shader step; staging is still the existing single `StageRuntime.ps1` for the native side plus the project targets; `generatedAtUtc` in package manifests and the tool self-rebuild are unchanged. |
| S-18 truthful shader pipeline (GAP-47/49/50) | PARTIAL | The reflection-summary contract is documented and the pass-resolving export verified; the stale `.shader.json` runtime claim is fixed in `ShaderLibrary.h`. Usage-driven `--used-variant` stripping and `hlslcc.yaml`'s SPIRV-Cross claim are unchanged. |
| S-19 phase seam and managed shutdown hook (GAP-01/69) | PARTIAL | The managed shutdown hook exists and is delivered exactly once by M-12 (game unload, module unload, bridge-state reset). The named PreInit/Init/Shutdown phase owners are not introduced. |

## 4. Verification performed

All commands run from the repository root on Debug|x64.

1. **Build**: `MSBuild.exe VspEngine.slnx -p:Configuration=Debug -p:Platform=x64 -v:m -nologo` -> exit 0,
   0 errors, 0 warnings, including the new shader-artifact and interop-surface post-build steps.
2. **Interop surface**: `powershell -File Engine/Tools/Build/VerifyInteropSurface.ps1` ->
   `472 native export(s), 472 managed P/Invoke(s). OK.`
3. **Game E2E**: `Launch_Game.exe --silent --frames=120 --no-cursor-lock` -> exit 0, zero
   `[ERROR]/[WARNING]/[FATAL]`; ten self-test summaries, all full (`N of N`), including the RHI-handle 18,
   bridge-protocol 17 and viewport 18 suites.
4. **Editor E2E**: `Launch_Editor.exe --silent --frames=180 --no-cursor-lock` -> exit 0, 24 self-test
   summaries all full (`N of N`), zero `[FAIL]` lines; this run executes the M-05 (18/18), M-07 (8/8), M-08
   (11/11), M-06 scene-serialization and bridge (17/17) suites.
5. **Staged-tree verification**: `powershell -File Engine/Tools/Build/VerifyVisualStudioBuild.ps1
   -SkipBuild` -> `VERIFY PASSED` (24/24 artifacts, no `lib/`, interop surface OK, 120-frame smoke run exit 0
   with a clean log under Vulkan validation).
6. **Negative checks**: missing `render.yaml` key refuses startup with one aggregated line (section 2, M-13);
   shader compilation failure fails the build (M-10); a mismatched managed bridge table is refused before any
   slot is used (M-03); stale RHI handles resolve to zero with a warning (M-04); a deliberately throwing script
   in every hook is confined (M-02).

## 5. Behavioural and compatibility changes

* **Restage required**: the managed bridge protocol moved to version 2 (header + 13 slots including
  `AppExit`). An old staged `Engine.Managed.dll` or `engine.yaml` is refused at bootstrap with one clear log
  line; rebuild/restage before running.
* **Build is stricter**: shader compilation failures and native/managed interop drift now fail the build;
  explicit opt-outs exist (`-p:VspSkipShaderCompilation=true`, `-p:VspSkipInteropSurfaceCheck=true`).
* **Configuration is stricter**: `render.yaml`/`ui.yaml`/`ui-native.yaml` are validated once at startup; a
  missing/zero required key refuses the run with all missing keys in one message. `launch.yaml` no longer
  exists; run overrides are the launcher command line plus `engine.yaml`.
* **Deleted surface**: soft-body/particle subsystems and their 75 exports, the empty Core stubs, the dead
  launch helper and three dead exports. See the README compatibility note.
* **Shutdown ordering**: managed `OnGameUnload`/module unload now run at AppExit, before script `OnDestroy`,
  exactly once, on every exit path (including fatal).
* **Physics**: parented rigidbodies simulate correctly in world space; two-dynamic-body contacts now apply
  angular response, static contacts stay linear-only by contract.
* **UI/managed validity**: `Object.IsValid` performs a native validity query (one P/Invoke per check).
* **Files under `.gitignore`d build output** (`Engine/Binaries`, `Engine/Intermediate`) were regenerated and
  are not part of the change set.

## 6. Not implemented (and why)

The following proposal items were not started because the MUST set plus the quick wins consumed the change
budget, and each is a self-contained follow-up that does not block the MUST work:

* **S-02** Core->Platforms link edge: `Platforms` references `Core` (build order), so the explicit reverse
  edge would be circular; the proposal's interface extraction is an M-sized refactor of the `PlatformMisc`
  facade and its call sites.
* **S-06** threading contract / job-pool role: needs a decision on what the pool is for; the frame-thread rule
  is currently documented in the architecture docs and reported (not enforced) by the service registry.
* **S-07** one YAML/config implementation and one project descriptor (L, touches editor and build tool).
* **S-09** frame-ownership contract and moving the shadow prepass: needs a pass-scheduler decision and capture
  comparisons; the S-09 prerequisite list starts with M-04 (done), but the ownership decision itself is a
  design call.
* **S-10** single UI stack (L, deletes or wires ~4k lines plus a 31-function ABI).
* **S-11** text shaping/layout/atlas growth (L).
* **S-12** GPU synchronization/deferred deletion/resource-state/present policy (L, after M-04).
* **S-13** resource/asset loading model (L).
* **S-14** physics gameplay surface: callbacks/triggers/layers/queries (L, after M-07; M-07 landed the
  correctness prerequisite).
* **S-17** editor application shell (drag layout, docking, plugin discovery, shader trigger, editor hosting) -
  M-06 landed the scene I/O part only.
* **S-19 remainder** named init phase seam (the managed shutdown hook part landed with M-12).
* **S-20** physics interpolation and scaling plan (L).
* All eight MAY items (Y-01..Y-08) are capability decisions that require a product need; none is a defect.
* Two gap-list entries remain covered only by MAY items by design (GAP-53, GAP-38); everything else is covered
  by the MUST/SHOULD set above.

## 7. Residual risks and follow-ups

* **Interactive window close** could not be exercised end-to-end in this environment: the sandboxed process'
  top-level window is not enumerable from the verification shell, so the WM_CLOSE -> ordered-teardown path is
  covered by the unit-level window-event self-test and by the frame-budget/fatal entry paths, not by a real
  mouse click.
* **M-01 multi-instance acceptance** is exercised with one shipped script type; the shipped game reports 1/1
  created/destroyed, and the counter check would report a leak. Adding two no-op `ScriptBehaviour` types to the
  demo project was deliberately not done (it would put probe code into shipped game content, the very thing
  GAP-64/S-05 wants removed).
* **Physics simplifications**: inertia is a per-step solid-sphere approximation; static contacts are
  linear-only (documented contract). Both are deliberate, not accidental.
* **Shader handles are now shared** between managed wrappers of the same asset (one scene shader per asset);
  destroying through one wrapper invalidates the others - consistent with the reference-handle model but
  observable.
* **`VspPathBuilder` roots relative base paths**: a relative shader directory is treated as root-relative
  (`\dir`); the self-test now uses an absolute path. Any caller passing a relative path gets a rooted one -
  worth documenting or folding against the cwd.
* **`Scene::DestroyGameObject` does not destroy an owned Camera** (pre-existing, noticed while testing M-05).
* **`Engine/Binaries/Release/lib/EngineHost.lib`** (ignored build output) could not be unlinked here because
  the OS denied deletion of that file; the tracked tree and the Debug run tree are clean.
* **`.gitignore`** still has "CMake build trees" comment prose; the files themselves are gone.
