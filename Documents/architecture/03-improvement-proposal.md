# 03 - Improvement Proposal (as-is architecture)

> **Historical report.** This document describes the tree as it was **before the runtime restructure** and is kept as a historical record; its module, project and path references are period evidence, not the current build surface. [07-runtime-restructure-report.md](07-runtime-restructure-report.md) records the current seven-module layout.

This is deliverable (c): a prioritized, actionable improvement proposal derived from `02-gap-list.md` and the six module analyses. Every item is scoped to this repository and the **as-is** architecture. The f1 target structure is out of scope; nothing here is justified by f1 and no item proposes migration (that is deliverable (d)).

Reading order: section 1 defines the priority/effort rubric; sections 2-4 list MUST/SHOULD/MAY items; section 5 is the roadmap; section 6 the quick wins; section 7 states what is deliberately not proposed; section 8 maps every MUST/SHOULD item to the gaps it closes. Item IDs are stable within this document; linked gap IDs refer to `02-gap-list.md`.

## 1. Prioritization and effort rubric

- **MUST** = correctness or safety defect, or something that blocks all further structural work. A MUST is actionable in this tree without a migration, has a verifiable acceptance check, and leaving it undone means silent data loss, process-level failure, wrong simulation, or an unmaintainable build/ABI surface.
- **SHOULD** = maintainability and robustness work that can be scheduled per module after the MUST set; it makes the system predictable and removes whole classes of future bugs.
- **MAY** = optimization or future capability. A MAY needs an explicit product demand and a completed prerequisite; none is required for the current build to be correct.
- **Effort** is relative sizing for one engineer familiar with the area: S <= 1 day, M = 2-5 days, L > 1 week. These are not calendar commitments and they assume the acceptance test is written with the change.
- **Ordering rule** used throughout: fix what silently corrupts state first, then fix boundaries (ABI, lifetime, formats), then fix ownership/duplication, then add capability. Do not start an L item while its prerequisite M item is unproven.

Summary: **14 MUST, 20 SHOULD, 8 MAY** (42 items). 72 of the 74 gap-list entries are covered by MUST/SHOULD items; two gaps (GAP-53, GAP-38) are covered only by MAY items because they are capability decisions rather than defects. Several improvements intentionally close several gaps of one root cause (for example M-13 covers four config gaps); the gap list remains the source of truth for per-finding evidence.

## 2. MUST - correctness, safety, blocking maintainability

**M-01 · Fix script-instance teardown completeness · Effort S · MUST**
- Problem (GAP-10): `ScriptHost::Shutdown` removes elements from the list it is iterating, so with N script instances roughly half never reach `DestroyScriptInstance`, their managed `OnDestroy`/`GCHandle.Free`, or the destruction of their scene GameObjects (`ScriptHost.cpp:267-274`; `ArrayList.h:186-202`).
- Proposed change: Iterate by index over a copied list of instance ids (or walk backwards), destroy every instance exactly once, then clear. Add a debug assertion that created-instance count equals destroyed-instance count.
- Affected modules/files: `Interop/Src/ScriptHost.cpp`, `Interop/Public/Interop/ScriptHost.h`, `Managed/Engine.Managed/NativeBridge.cs` (DestroyInstance path).
- Risk: Change risk: low; the only ordering requirement is that instance destruction still runs before the native objects it references are released. Risk of not doing: every multi-script run leaks managed and native state before the runtime closes.
- Acceptance criteria: A test creates three script types, ticks once and shuts down: asserts three OnDestroy calls and an empty live GameObject list; a two-script game run exits with no leak line.
- Dependencies: None.

**M-02 · Contain managed script exceptions at the bridge boundary · Effort S · MUST**
- Problem (GAP-12): The six lifecycle entry points call user code bare while load/create/render boundaries catch (`NativeBridge.cs:510-560`). A throw escapes an UnmanagedCallersOnly frame.
- Proposed change: Wrap each lifecycle body in try/catch that logs the script type plus exception and counts a per-hook error budget. Add an optional scripting.exceptionPolicy (`log` or `stop`) read through settings; default to `log`.
- Affected modules/files: `Managed/Engine.Managed/NativeBridge.cs`, `Engine/Resources/Resource/engine.yaml`, `Core/Src/EngineSettings.cpp` if the policy is typed.
- Risk: Change risk: swallowing a real bug hides it; mitigate with error-level logging, stack trace and a visible session counter. Risk of not doing: a single script typo on a frame hook terminates the process.
- Acceptance criteria: A VspTests suite with scripts that throw in every hook runs to normal shutdown; each throw is logged once with type and stack; no process abort.
- Dependencies: None.

**M-03 · Version and validate the managed bridge table · Effort S · MUST**
- Problem (GAP-11): The bridge is position-indexed, checked only for a configured minimum length and non-null pointers, and managed delegates are declared StdCall while entry points use the platform default (`BridgeFunctions.h:84-101`; `DotnetHost.cpp:167-222`; `NativeBridge.cs:78-99,133-152`).
- Proposed change: Add a bridge protocol version and actual slot count to the table; native rejects a version/count mismatch before using any pointer. Replace the per-slot typedef pile with one struct plus offsetof/static_asserts and align delegate attributes with UnmanagedCallersOnly.
- Affected modules/files: `Host/Dotnet/Public/DotnetHost/BridgeFunctions.h`, `Host/Dotnet/Src/DotnetHost.cpp`, `Managed/Engine.Managed/NativeBridge.cs`, `Engine/Resources/Resource/engine.yaml`.
- Risk: Change risk: additive ABI change; old staged run directories must be restaged, which the version check makes explicit. Risk of not doing: a reordered slot fails at the first call at runtime.
- Acceptance criteria: A test bootstrap advertising the wrong version or a short table is refused with one clear log and no pointer is called; compile-time assertions cover table size; every slot is validated.
- Dependencies: M-11 shares the generated slot manifest.

**M-04 · Generation-tag RHI resource handles · Effort M · MUST**
- Problem (GAP-54): RHI handles are 1-based slot indices; lookup checks bounds and an active flag only, and creation reuses the first inactive slot, so a destroyed handle can silently address a resource created later (`VulkanRenderer.cpp:69-83,508-519`). Only GpuAllocationHandle carries a generation.
- Proposed change: Give RHI handles the same kind/generation/slot encoding already used by scene objects and GPU allocations, bump the generation on recycle, and make FindResource compare the full handle. Keep the 32-bit handle type so interop and managed storage do not change.
- Affected modules/files: `RHI/Public/RHI/RhiTypes.h`, `VulkanRHI/Src/VulkanRenderer.cpp` and header, all resource create/recycle sites.
- Risk: Change risk: touches every graphics resource path; an encode/decode mistake shows up as failed binds - mitigate with a debug handle-validation mode and the render self-tests. Risk of not doing: use-after-destroy silently misbinds and validation layers cannot catch it.
- Acceptance criteria: A self-test creates, destroys and re-creates a resource, then calls with the stale handle and asserts a zero result plus a log; acceptance rendering captures are unchanged.
- Dependencies: None; S-12 benefits.

**M-05 · Reset recycled scene slots · Effort S · MUST**
- Problem (GAP-34): `AcquireObjectSlot` reuses a freed slot and only sets the name; destroy paths clear cross-links only, so active/layer, local TRS, body velocity/mass/sleep, collider shape/surface and camera lens survive into the next occupant (`Scene.cpp:24-47,169-181,563-574,607-618,448-464`).
- Proposed change: On recycle, re-initialise the object payload to its constructed defaults before binding (or add per-kind Reset called from AcquireObjectSlot), keeping the generation counter. Audit Scene::Clear to use the same reset.
- Affected modules/files: `World/Src/Scene.cpp`, `World/Public/World/{GameObject,Transform,Rigidbody,Collider,Camera}.h`.
- Risk: Change risk: resetting may clear fields some caller assumed persisted across destroy/recreate; such a caller is already buggy, but audit before landing. Risk of not doing: new objects inherit hidden/dead state, an observable gameplay bug.
- Acceptance criteria: A self-test creates each object kind, sets non-default state, destroys it, creates another and asserts defaults for every field; a repeated create/destroy loop shows stable counts.
- Dependencies: None.

**M-06 · Establish one authoritative scene serialization · Effort L · MUST**
- Problem (GAP-35): World has no serializer; managed ToJson writes run-local parent handles and transforms but no components, while restore only understands record indices and components; the .assets codec is the only complete path and still emits two parent links (`SceneSerializer.cs:449-488,537-557,772-800`; `SceneAssetCodec.cs:80-104,151-172`).
- Proposed change: Declare the .assets index-based model the single scene document. Make SaveScene/TryLoadScene use the codec; either delete the JSON path or restrict it to a debug mirror that round-trips. Extend the codec to lights, rigidbodies, colliders, material/shader references and script type names, with a document version and a one-way importer for old JSON.
- Affected modules/files: `Managed/Engine.Managed/SceneSerializer.cs`, `Managed/Engine.Managed/Assets/SceneAssetCodec.cs`, `AssetDocument.cs`, editor scene I/O, tests.
- Risk: Change risk: file-format churn and existing JSON scenes becoming unreadable; mitigate with version fields, a clear error message and an importer test. Risk of not doing: public save/load are lossy and scenes cannot move between runs.
- Acceptance criteria: Round-trip test saves hierarchy, components, a light, a rigidbody and a collider, reloads and compares record indices, parent links and component data; editor open-save-reopen is stable; a game loads an editor-saved scene.
- Dependencies: M-05, S-07.

**M-07 · Correct body-space physics and define contact response · Effort M · MUST**
- Problem (GAP-41): Bodies integrate local transforms while colliders are placed from world matrices, and positional correction never writes rotation; the code labels parented bodies unsolved (`PhysicsWorld.cpp:281-348,745-754`).
- Proposed change: Choose one contract and implement it: integrate in world space (parent world -> body space -> parent world), or explicitly reject parented rigidbodies with a logged error and document root-only support. Use the contact point/impulse to apply angular response or explicitly mark angular response unsupported.
- Affected modules/files: `Physics/Src/PhysicsWorld.cpp`, `Physics/Public/Physics/PhysicsWorld.h`, `World/Src/Collider.cpp`, physics self-tests.
- Risk: Change risk: solver behaviour changes for existing scenes; gate behind a setting during transition and compare capture output. Risk of not doing: supported-looking APIs produce wrong simulation for any parented body.
- Acceptance criteria: A self-test drops a rigidbody under a translated+rotated parent and asserts a straight world-space fall; two-body contact either rotates or logs the documented limitation; root-body regression unchanged.
- Dependencies: None.

**M-08 · Complete shader lifetime and cache invalidation · Effort M · MUST**
- Problem (GAP-36, GAP-48): Scene has no DestroyShader; failed loads create a shader before validation and then leak the slot; the cache keys on the caller name, can diverge from the container name and has no invalidation (`ShaderLibrary.cpp:248-254,406-410,461-471,169-179`; `Shader.cs` has no release).
- Proposed change: Add Scene::DestroyShader plus the C ABI export and managed Shader.Destroy/Dispose; destroy the scene shader on every failure path; key the cache by container name and validate it; make ClearCache destroy or mark handles invalid; add a reload entry point that invalidates one name.
- Affected modules/files: `World/Public/World/Scene.h`, `World/Src/Scene.cpp`, `Resource/Src/ShaderLibrary.cpp`, `Resource/Public/Resource/ShaderLibrary.h`, `Interop/Src/AssetExport.cpp`, `Managed/Engine.Managed/Shader.cs`.
- Risk: Change risk: invalidation can break materials holding old handles; add invalid-handle checks and keep handles stable until explicit unload. Risk of not doing: repeated bad loads leak slots and nothing can ever free a shader.
- Acceptance criteria: A test loads a missing shader in a loop and asserts a flat live shader count; load/destroy/load returns two distinct handles; changing a .vsfo and reloading yields new metadata.
- Dependencies: None.

**M-09 · Make the build single-source and coherent · Effort M · MUST**
- Problem (GAP-08, GAP-09): Two build descriptions coexist; CMake cannot be configured from tracked files (no root CMakeLists.txt, no CMake/, undefined helpers, no Core target), the build tool and acceptance scripts describe CMake while running MSBuild, and the two systems put static libraries in different directories.
- Proposed change: Declare the .slnx plus MSBuild/VspEngine.props path the only build description. Archive or delete the orphan per-module CMakeLists and compatibility directories, remove CMake claims from help/acceptance scripts, and remove the stale Engine/Binaries/<Cfg>/lib from staged run directories.
- Affected modules/files: 16 module CMakeLists.txt, `Runtime/{EngineHost,DotnetHost}`, `Engine/Tools/Build/*`, build-tool CLI/runner, acceptance scripts, `VspEngine.slnx`, `MSBuild/VspEngine.props`.
- Risk: Change risk: if a second team uses CMake, removing it is premature - but it cannot configure from the tracked tree, so nothing functional is lost; keep the deletion reviewable. Risk of not doing: every new developer sees two build stories and stale archives can satisfy a link.
- Acceptance criteria: A clean run directory from VerifyVisualStudioBuild.ps1 contains no lib/; git ls-files shows no dangling CMake references; a repository grep for CMake build instructions returns only the archive note.
- Dependencies: None.

**M-10 · A normal build cannot ship without shaders · Effort S · MUST**
- Problem (GAP-13, GAP-15): Shader compilation runs with ContinueOnError=true, and the tool all command never invokes HLSLCC, so a successful build can produce a run directory with no .vsfo (`Engine.Managed.csproj:45-48`; `BuildToolRunner.cs:179-197`).
- Proposed change: Make the shader build step fatal; have the build tool full build invoke the HLSLCC shader step (or call BuildPipeline.Run) after compile; add a post-build artifact assertion for the shaders the configured project needs; keep an explicit opt-out for docs-only builds.
- Affected modules/files: `Engine.Managed.csproj`, `Assembly.csproj`, `Engine.BuildTool/BuildToolRunner.cs`, `Engine.BuildTool/Compiler/CodeCompiler.cs`, `Programs/VspBuildTool.Managed/Program.cs`, `Engine/Tools/Build/VerifyVisualStudioBuild.ps1`.
- Risk: Change risk: build failures become louder and slightly slower; the opt-out covers non-graphics work. Risk of not doing: the first symptom is an empty window and no UI at run time.
- Acceptance criteria: Corrupting a .vsf fails the build with the compiler error; a clean build asserts Shaders/*.vsfo for UiQuad and SceneView; the built game shows UI on first launch.
- Dependencies: M-09.

**M-11 · Check the P/Invoke/export surface at build time · Effort M · MUST**
- Problem (GAP-06, GAP-11): 542 DllImport declarations are hand-maintained across 24 files that each redeclare the library name; there is no generated binding, export-list check or resolver. The host config structSize guard is never read and logDirectoryUtf8 is never set (`ApplicationImpl.cs:23`; `EngineHost.cpp:225-272`; `LaunchHost.cpp:636,249`).
- Proposed change: Emit a manifest of native CSHARP_EXPORT names/signatures as part of the native build and diff it against the managed declarations; fail the build on any mismatch. Replace the 24 library-name copies with one shared internal constant. Read structSize in Create (reject a too-small struct, log a larger one) and set logDirectoryUtf8 from the launcher or remove the field.
- Affected modules/files: `Interop/*Export.cpp` (annotation pass), a build-time script/target, `Managed/**/Impl/*.cs`, `Host/Engine/{Public/EngineHost/EngineHost.h,Src/EngineHost.cpp}`, `Launch/Src/LaunchHost.cpp`.
- Risk: Change risk: signature comparison is hard to make exact, so start with names/arity and grow; false positives can annoy. Risk of not doing: export drift surfaces at the first call in a user run.
- Acceptance criteria: Renaming one native export makes the build fail with the missing/extra symbol list; the script reports zero diff on the current tree; a structSize mismatch is rejected in a test.
- Dependencies: M-03.

**M-12 · Guarantee ordered teardown on every exit path · Effort M · MUST**
- Problem (GAP-04, GAP-05): Exit is a polled bool with no notification or reason; GameEngine::RequestExit is uncalled; the fatal path terminates the process directly and is itself unreachable (`Application.cpp:106-109`; `Engine.cpp:777-784`; `ErrorHandling.cpp:78-133`).
- Proposed change: Define one shutdown entry (EngineHost_RequestExit with a reason) and route window close, Application::RequestExit and fatal failures through it. Add an AppExit notification slot to the bridge and call managed teardown from it. Make the fatal path log, request shutdown, then exit after ordered teardown returns.
- Affected modules/files: `Host/Engine/Public/EngineHost/EngineHost.h`, `Host/Engine/Src/{EngineHost.cpp,Engine.cpp}`, `Host/Dotnet/Public/DotnetHost/BridgeFunctions.h`, `DotnetHost.cpp`, `NativeBridge.cs`, `Core/Src/Diagnostics/ErrorHandling.cpp`, `Launch/Src/LaunchHost.cpp`.
- Risk: Change risk: shutdown re-entrancy (fatal while already shutting down) must be guarded; the ABI addition needs M-03 versioning. Risk of not doing: script/editor teardown is skipped on crash-like exits and modules cannot stop cleanly.
- Acceptance criteria: A script calling Application.RequestExit produces OnAppExit, script OnDestroy, log flush and runtime close in that order; a simulated fatal error performs the same teardown before exiting; window-close does too.
- Dependencies: M-01, M-02, M-03.

**M-13 · Make startup configuration coherent · Effort M · MUST**
- Problem (GAP-02, GAP-03, GAP-32, GAP-46): launch.yaml is staged and its key required but never loaded; DOTNET_ROOT is never exported although the private-runtime path assumes it; render/UI configuration is read in constructors from three files with failure modes from start refusal to zero limits; path names are a hard-coded chain returning an empty string on a typo.
- Proposed change: Decide one thing per file: load launch.yaml (honoring window/frame/automation values) or delete it with its path key and staging entry. Export the resolved .NET root or verify hostfxr came from the configured private root and fail otherwise. Validate render.yaml, ui-native.yaml and ui.yaml once during EngineHost_Initialize with a single missing-key report and pass typed settings instead of constructor reads. Return an error from named-path lookup instead of an empty string.
- Affected modules/files: `Resource/Src/VspPaths.cpp` and header, `Host/Dotnet/Src/DotnetHost.cpp`, `Host/Engine/Src/EngineHost.cpp`, Render/RHI/UI constructors, `Engine/Resources/Resource/*.yaml`, `Engine/Tools/Build/StageRuntime.ps1`.
- Risk: Change risk: stricter validation can reject partially populated deployment directories; ship complete defaults and list every missing key at once. Risk of not doing: silent half-initialized graphics and configuration that looks authoritative but is ignored.
- Acceptance criteria: Deleting one required render key fails startup with a single message listing all missing keys; a staged run uses the bundled runtime and reports the resolved .NET root; launch.yaml either changes frame budget or no longer exists.
- Dependencies: M-09.

**M-14 · Retire dead surface that misrepresents behavior · Effort M · MUST**
- Problem (GAP-07, GAP-29, GAP-43): The launch shell carries unused helpers/options and a non-existent platform file; Core exports empty ScopedPtr/RefPtr and an empty StringConv translation unit; soft bodies and particles are reachable only through self-tests and bypass project conventions (`LaunchHost.cpp:343-355`; `Templates/Memory.h:7-19`; `Particles.cpp:21-35`).
- Proposed change: Remove the unused shell helpers and options (or wire them), delete the empty Core stubs and their compilation units, and make an explicit call on soft bodies/particles: delete the subsystem with its interop exports and demo self-test call, or integrate it into the frame. Document removals in one compatibility note.
- Affected modules/files: `Launch/Src/LaunchHost.cpp`, `Core/Public/Core/Templates/Memory.h`, `Core/Public/Core/String/StringConv.h` and cpp, `Physics/Src/{SoftBody,Particles}.cpp` and headers, `Interop/Src/SoftBodyExport.cpp`, `Assembly/Assets/Scripts/Rendering/LitCubeRenderPipeline.cs`.
- Risk: Change risk: any out-of-tree consumer of these symbols breaks; verify against the managed tree and the demo, which are the only consumers. Risk of not doing: dead paths keep hiding which behaviour is actually guaranteed.
- Acceptance criteria: Build succeeds after removal; a repository grep shows no remaining caller; game and editor behave identically apart from the removed self-test/soft-body demo line.
- Dependencies: None.

## 3. SHOULD - maintainability and robustness

**S-01 · Align the exception build policy with the code · Effort S · SHOULD**
- Problem (GAP-30): `ErrorHandling.h` documents a no-exceptions runtime while every project compiles with `/EHsc`; `Jobs.cpp` even catches `std::system_error`.
- Proposed change: Pick one policy: either set `_HAS_EXCEPTIONS=0`/no-unwind flags consistently and remove the catches, or keep `/EHsc` and delete the no-exception promises. Put the decision in the shared props file.
- Affected modules/files: `MSBuild/VspEngine.props`, `Core/Public/Core/Diagnostics/ErrorHandling.h`, `Core/Src/Jobs.cpp`, every vcxproj that overrides the setting.
- Risk: Change risk: a no-exception build can expose code that allocates via throwing operators - audit before flipping. Not doing: a stray throw unwinds through code that assumes it cannot.
- Acceptance criteria: The props file and the header state the same policy; a deliberately throwing test is caught at the intended boundary, or the build proves the path cannot throw.
- Dependencies: None.

**S-02 · Declare the Core to Platforms link edge · Effort M · SHOULD**
- Problem (GAP-31): Core calls the PlatformMisc facade whose only implementation is in Platforms, but VspCore.vcxproj has no dependency on VspPlatforms; only the final link hides the inversion.
- Proposed change: Either move the facade implementation behind a Core-owned platform interface, or make the VspPlatforms dependency explicit in the project graph and document the allowed direction. Prefer the interface if a second platform is expected.
- Affected modules/files: `Core/Public/Core/PlatformMisc.h`, `Platforms/Src/PlatformMisc.cpp`, `Core/VspCore.vcxproj`, `Platforms/VspPlatforms.vcxproj`, `Host/Engine/EngineHost.vcxproj`.
- Risk: Change risk: a build-graph change can surface circular references that the single image hid. Not doing: Core cannot be linked or unit-tested alone.
- Acceptance criteria: A Core-only test target links and runs; the project graph shows the dependency explicitly, or the interface is used with no Platforms include in Core.
- Dependencies: None.

**S-03 · Core service and utility contracts · Effort S · SHOULD**
- Problem (GAP-20, GAP-26): Service lookup resurrects services after shutdown and never fails; Mathf default overloads call Time::Get() and Mathf::Epsilon degenerates near zero.
- Proposed change: Make post-shutdown GetService a logged error and return a stable fallback (or assert), remove the Time dependency from SmoothDamp defaults by passing delta explicitly, and use a meaningful absolute epsilon.
- Affected modules/files: `Core/Src/EngineServices.cpp`, `Core/Public/Core/EngineServices.h`, `Core/Src/Math/Mathf.cpp` and header, call sites using the default overloads.
- Risk: Change risk: fail-fast can expose late service touches in shutdown code - enumerate them first. Not doing: use-after-shutdown stays hidden and math depends on engine state.
- Acceptance criteria: A self-test asserts a post-shutdown lookup logs and does not construct; Mathf compiles without including Time; epsilon tests near zero pass.
- Dependencies: None.

**S-04 · Window and input correctness · Effort M · SHOULD**
- Problem (GAP-23, GAP-24, GAP-25): Four geometry mirrors, a defective WM_DESTROY/WM_CLOSE path, a raw keyboard device whose events are dropped, and two contradictory focus predicates.
- Proposed change: Make WindowHost the single owner of window geometry and publish from its resize handler; fix the close event to fire once from WM_CLOSE and let WM_DESTROY only tear down; drop raw keyboard registration or deliver keyboard raw events; use one focus predicate for lock and recentre.
- Affected modules/files: `Host/Engine/Src/{WindowHost.cpp,Engine.cpp}`, `Platforms/Src/Windows/WindowsWindow.cpp`, `Platforms/Src/PlatformMisc.cpp`, `Core/Src/Input/InputManager.cpp`.
- Risk: Change risk: close/resize ordering is easy to regress on remote desktop and multi-monitor setups. Not doing: stale geometry and unreachable input capabilities remain.
- Acceptance criteria: A scripted resize updates Application and Viewport in the same frame; window close fires one WindowCloseEvent and exits; raw-input availability reflects delivered events.
- Dependencies: None.

**S-05 · Diagnostics surface: profiler and test wiring · Effort M · SHOULD**
- Problem (GAP-16, GAP-19, GAP-22, GAP-64): The profiler has no zones and its managed reader is unused; VspTests.dll is not staged; runtime assemblies carry self-test code; acceptance matches suites by duplicate summary strings.
- Proposed change: Instrument frame stages and major systems with profile scopes and surface zones to the managed panel; add VspTests.dll to staging; move runtime self-test partials behind a build flag or into the test assembly; match acceptance suites by name and count instead of a duplicated string.
- Affected modules/files: `Core/Src/Profiler.cpp`, host/render/physics frame sites, managed profiler panel, `VspPaths.yaml` stageFiles, `Engine.Managed.UI/UI/IMGUIUtility.SelfTest.cs`, `RunAcceptance.VspEditor.ps1`.
- Risk: Change risk: profiling hot paths adds overhead - keep scopes coarse and compiled out in release if needed. Not doing: profiling and self-test evidence stay empty or misleading.
- Acceptance criteria: A profiler snapshot after a frame contains the named frame zones; a staged run loads suites; acceptance fails if one named suite is skipped; release assemblies contain no self-test code.
- Dependencies: None.

**S-06 · Declare the threading contract and decide the job system role · Effort M · SHOULD**
- Problem (GAP-21, GAP-33): The job pool is created and never submitted to; managed facades use static scratch buffers with no affinity checks.
- Proposed change: Write the frame-thread rule down and enforce it where cheap (debug thread-id assertions in service access and managed scratch users); then either use the pool for concrete parallel work (asset decode, physics broadphase) or remove it until work exists.
- Affected modules/files: `Core/Src/Jobs.cpp` and header, `Core/Src/EngineServices.cpp`, managed EngineConfiguration/I18N/Transform, `Host/Engine/Src/Engine.cpp`.
- Risk: Change risk: assertions fire in legitimate editor/plugin paths if scope is wrong - stage behind debug. Not doing: threading assumptions stay implicit and a second thread corrupts state silently.
- Acceptance criteria: Debug builds assert on known foreign-thread access; a documented list of thread-safe entry points exists; a measurable parallel workload uses the pool or the unused pool is gone.
- Dependencies: None.

**S-07 · Unify YAML/config and the project descriptor · Effort L · SHOULD**
- Problem (GAP-27, GAP-73): Three YAML implementations, parallel Yaml/Json value trees, duplicate required-key checks, and two divergent project descriptor models.
- Proposed change: Pick one YAML subset implementation plus one schema/validation pass. Let native settings and managed .assets/.meta share the format rules. Extract the project descriptor into one library-level model used by both editor and build tool, with one reader and one default set.
- Affected modules/files: `Core/Public/Core/Yaml/*`, `Core/Src/Config.cpp`, managed Serialization folder, `Engine.BuildTool/Internal/YamlSubset.cs`, `Editor/ProjectWindow.cs`, `Engine.BuildTool/Packaging/ProjectDescriptor.cs`.
- Risk: Change risk: format-behaviour differences between the three parsers may surface as rejected files; run all three over the shipped documents first. Not doing: config semantics stay implementation-dependent.
- Acceptance criteria: One parser test corpus passes; the editor and build tool load the same Project/Config.yaml into the same model with identical values; removing a required key yields one report.
- Dependencies: M-06.

**S-08 · Single source for the .vsfo container header · Effort S · SHOULD**
- Problem (GAP-28): Core and HLSLCC each compile their own copy of the 245-line format header; only comments differ today.
- Proposed change: Keep one header in Core and make HLSLCC include it through a configured include path; add a CI lock check if the tool must stay standalone.
- Affected modules/files: `Core/Public/Core/VsfoFormat.h`, `Programs/HLSLCC/VsfoFormat.h`, `HLSLCCLib.vcxproj`, `World/Public/World/ShaderContainer.h`.
- Risk: Change risk: include-path changes in the tool project; low. Not doing: writer/reader agreement depends on manual sync.
- Acceptance criteria: Exactly one VsfoFormat.h exists in the tree; HLSLCC and the runtime compile from it; acceptance shader compilation passes.
- Dependencies: None.

**S-09 · Define the frame-ownership contract · Effort M · SHOULD**
- Problem (GAP-52): Native opens/presents while managed records/closes with no contract, and the shadow prepass sits only managed-side.
- Proposed change: Write down the frame protocol (who opens, who closes, expected pass order, what happens on a missing or extra end-frame) and enforce it with asserts and counters. Decide where prepasses belong (native pass scheduler or managed pipeline) and move the shadow pass to that side.
- Affected modules/files: `Host/Engine/Src/Engine.cpp`, `RHI/Src/Rhi/RenderCore.cpp`, `VulkanRHI/Src/VulkanRenderer.cpp`, managed RenderPipelineManager/ShadowMapRenderer/CommandBuffer.
- Risk: Change risk: moving the shadow pass changes frame output; capture comparisons required. Not doing: render-thread and pass-scheduler work have no legal foundation.
- Acceptance criteria: A debug build asserts exactly one Begin/End pair per frame and logs if the managed side does not close the list; the chosen shadow-pass owner is documented and tested by an offscreen assertion.
- Dependencies: None.

**S-10 · Decide the UI stack ownership and consolidate on one · Effort L · SHOULD**
- Problem (GAP-51, GAP-62, GAP-63): A native retained/immediate UI plus UIRenderer and 31 exports are dead while managed UI is live; the engine UI shader is project content (UiQuad only in Assembly).
- Proposed change: Make an explicit decision: either wire the native stack and remove the managed duplicate, or delete the native stack, its exports, UIRenderer and the managed UiNativeBridge wrappers, keeping one UI implementation. Move UiQuad into engine shader resources so UI does not depend on project content.
- Affected modules/files: `UI/**`, `Render/UIRenderer.*`, `Interop/Src/UiExport.cpp`, `Managed/Engine.Managed.UI/{UiNativeBridge.cs,UI/UiRenderer.cs}`, `Engine/Resources/Shaders/Runtime/`, `Assembly/Assets/Shaders/UiQuad.*`.
- Risk: Change risk: deleting a complete implemented stack is irreversible for unknown external consumers - verify none; if wiring native instead, the editor/game rewrite is larger. Not doing: two UI stacks stay for the project lifetime.
- Acceptance criteria: One UI implementation is reachable and used; the other is gone or explicitly registered with one owner; a project without Assembly content still renders engine UI.
- Dependencies: S-09.

**S-11 · Plan the text pipeline: shaping, layout, atlas growth · Effort L · SHOULD**
- Problem (GAP-59, GAP-60, GAP-61): No OpenType shaper or bidi, no wrapping/alignment, fixed atlas with permanent overflow and per-glyph full-atlas uploads.
- Proposed change: Decide the localisation target: if complex scripts are required, link the vendored HarfBuzz and use it in Font; otherwise delete the vendored tree. Add wrapping and alignment to layout, and make the atlas grow (or evict) with per-region uploads instead of whole-texture reupload.
- Affected modules/files: `UI/Src/Font.cpp`, `UI/Public/UI/{Font.h,UILayout.h}`, `UI/VspUI.vcxproj`, `Thirdparty/HarfBuzz`, managed Font.cs and UiRenderer.cs.
- Risk: Change risk: shaping changes text metrics and every UI snapshot; stage behind a setting. Not doing: text-heavy panels must pre-wrap outside the engine and non-Latin locales degrade.
- Acceptance criteria: A wrapping/alignment self-test passes; an overflowing atlas allocates a second page or evicts instead of dropping glyphs; if HarfBuzz is kept, a shaping test covers ligatures/marks.
- Dependencies: None.

**S-12 · GPU synchronization, resource-state and present policy · Effort L · SHOULD**
- Problem (GAP-55, GAP-56, GAP-57, GAP-58): Every create/destroy blocks the device, bindless descriptors are neither written nor cleared safely, transitions exist only inside render passes, and present/format are hard-coded.
- Proposed change: Introduce a deferred-deletion queue, a staging-buffer ring and per-resource fence tracking; make bindless slot writes and clears explicit; add a minimal resource-state/barrier API or a validated transition helper for offscreen reuse; move present mode/format/vsync into render.yaml and clamp swapchain image count instead of failing.
- Affected modules/files: `VulkanRHI/Src/{VulkanRenderer.cpp,VulkanDevice.cpp,VulkanSwapChain.cpp}`, VulkanDescriptors, `RHI/Public/RHI/{IGraphics.h,RhiTypes.h}`, `Engine/Resources/Resource/render.yaml`.
- Risk: Change risk: synchronization bugs are driver-specific and intermittent; land incrementally with validation layers and capture tests. Not doing: CPU/GPU serialization, stale descriptors and unsupported present policies remain.
- Acceptance criteria: Texture churn no longer waits idle in the common path; validation layers are clean after destroy/reuse; a configurable vsync/present setting changes behavior; surfaces with more than 8 images clamp with a warning.
- Dependencies: M-04.

**S-13 · Define a resource/asset loading model · Effort L · SHOULD**
- Problem (GAP-44, GAP-45): No cache/refcount/unload, synchronous whole-file loads, and the asset layer depends upward on World and RHI with no loader interface.
- Proposed change: Introduce a loader interface plus a resource handle with refcount/state, an unload path and a per-type loader registry; move device-independent parsing away from the World-coupled ShaderLibrary where practical; add an asynchronous load entry point using the job pool after S-06. Do not promise streaming until the cache exists.
- Affected modules/files: `Resource/Src/{Resource.cpp,ShaderLibrary.cpp}`, `Resource/Public/Resource/ShaderLibrary.h`, `World/Src/ShaderContainer.cpp`, async path, `Interop/Src/AssetExport.cpp`.
- Risk: Change risk: a cache changes lifetime checks across World/Render/managed; design with explicit generation handles. Not doing: every large load blocks the frame and nothing can be released or reloaded.
- Acceptance criteria: Loading the same asset twice returns one handle with refcount 2; release/unload frees it and invalidates stale handles; a changed file can be reloaded; a large load can run without blocking the frame.
- Dependencies: S-06, M-08.

**S-14 · Extend the physics gameplay surface · Effort L · SHOULD**
- Problem (GAP-40): No callbacks/triggers/layers/filters and only one raycast; layer is stored but unused.
- Proposed change: Add collision/trigger event delivery per fixed step (a deferred list the host consumes), layer/mask filtering in broadphase, overlap and shape-cast queries, and an ignored-set beyond one GameObject. Keep the pull API.
- Affected modules/files: `Physics/Src/{PhysicsWorld.cpp,CollisionDetection.cpp}`, `Physics/Public/Physics/{PhysicsWorld.h,Physics.h}`, `Interop/Src/PhysicsExport.cpp`, `World/Public/World/PhysicsTypes.h`, host UpdatePhysics dispatch.
- Risk: Change risk: event ordering vs fixed steps and sleeping bodies needs a defined contract; land queries first, events second. Not doing: games must poll contacts and cannot express triggers or filtering.
- Acceptance criteria: A self-test enters/exits a trigger across steps and receives exactly one enter and one exit event; layer masks suppress a pair; overlap and shapecast return documented results.
- Dependencies: M-07.

**S-15 · Managed handle and scene-query hygiene · Effort M · SHOULD**
- Problem (GAP-37, GAP-65, GAP-66, GAP-67, GAP-68): Wrapper validity is only local, freed GCHandles are untracked, scene walks are un-snapshotted, the managed hierarchy does not mirror components, and transform dirtying is write-only with no consumer.
- Proposed change: Add a native validity query used by managed IsValid, a registry for live instance GCHandles, snapshot-based enumeration, align managed base types with the native component model, and either consume or remove the transform dirty flags.
- Affected modules/files: `Managed/Engine.Managed/{Object,GameObject,Component,Transform}.cs`, managed SceneImpl, `Interop/Src/{SceneExport.cpp,ScriptHost.cpp}`, `World/Src/Transform.cpp`.
- Risk: Change risk: API additions and behaviour changes across wrappers; keep old methods as aliases during transition. Not doing: silent no-op wrappers and index-shift bugs persist.
- Acceptance criteria: Destroying an object makes another wrapper report invalid; a walk during mutation returns a consistent snapshot; transform matrix reads are correct with or without dirty flags.
- Dependencies: M-05.

**S-16 · Build-tool orchestration, staging and packaging · Effort L · SHOULD**
- Problem (GAP-13, GAP-14, GAP-17, GAP-18): No production caller for the pipeline, three staging implementations, the tool cannot rebuild itself, packaging ships editor binaries and writes a timestamp.
- Proposed change: One staging implementation (call Stager from the pipeline and make it source-aware for engine vs project content); one pipeline entry used by both CLI and editor; include the tool projects in the tool build; fix the package file list and drop or normalize generatedAtUtc for reproducible manifests; include VspTests.dll when tests are requested.
- Affected modules/files: `Engine.BuildTool/{BuildPipeline.cs,Staging/Stager.cs,Packaging/Packager.cs,Compiler/CodeCompiler.cs}`, build-tool CLI, `Engine/Tools/Build/StageRuntime.ps1`, `VspPaths.yaml`.
- Risk: Change risk: staging behavior changes run-directory content; compare before/after trees and rerun acceptance. Not doing: staging depends on invocation path and packaged builds differ from dev builds.
- Acceptance criteria: `VspBuildTool all` produces the same run directory as the VS post-build stage (file-by-file diff); the packaged editor can rebuild shaders; two packs of identical inputs produce identical manifests.
- Dependencies: M-09, M-10.

**S-17 · Repair the editor application shell · Effort M · SHOULD**
- Problem (GAP-70, GAP-71, GAP-72, GAP-74): The editor freezes its layout after the first click, docking is state without layout, the plugin model is one hard-coded assembly, the shader trigger ignores material/light changes, and editor-over-game has no entry point.
- Proposed change: Replace the click-set hasMovedAWindow flag with real drag state and re-layout on resize; implement or remove docking; discover plugins from a configured directory and allow multiple IEditorPanel instances; extend the shader signature to material/light/shader inputs; expose an explicit editor-hosting entry or delete the unused branch.
- Affected modules/files: `Managed/Editor/{EditorApplication.cs,EditorWindow.cs,EditorDockWindow.cs}`, `Editor/EditorGameModule.cs`, `Managed/Engine.Managed.Profiler/ProfilerPanel.cs`, `Engine/Resources/Resource/profiler.yaml`.
- Risk: Change risk: editor UX regressions are easy to introduce; the existing editor self-tests help. Not doing: layout/docking and plugin claims remain false.
- Acceptance criteria: Resizing after interactions re-lays-out windows; a second plugin assembly loads and draws; changing a material colour triggers a shader rebuild; editor self-tests pass.
- Dependencies: None.

**S-18 · Make the shader pipeline truthful · Effort M · SHOULD**
- Problem (GAP-47, GAP-49, GAP-50): Variant stripping ignores actual usage, tool config advertises an unlinked SPIRV-Cross and a .shader.json runtime path, metadata truncation is silent and one export hardcodes pass 0.
- Proposed change: Drive --used-variant from project/material usage (or compile all strippable states when usage cannot be enumerated); fix the reflection-summary export to resolve the requested pass; log or fail on metadata truncation; correct the header/config claims and make artifacts relative-path based.
- Affected modules/files: `Programs/HLSLCC/{CommandLine.cpp,ShaderDefinition.cpp}`, `Engine.BuildTool/Compiler/CodeCompiler.cs`, `Resource/Src/ShaderLibrary.cpp` and header, `Interop/Src/AssetExport.cpp`, `Engine/Resources/hlslcc.yaml`, HLSLCC output writers.
- Risk: Change risk: compiling all states increases shader build size/time; the usage-driven path needs project metadata. Not doing: keyword materials can miss modules and tooling cannot see data loss.
- Acceptance criteria: A material using a non-default keyword finds its variant in a normal build; the build log lists truncated metadata; .shader.json claims match runtime behaviour; reflection for pass 1 is pass 1.
- Dependencies: S-08.

**S-19 · Startup/shutdown phase seam and managed shutdown hook · Effort M · SHOULD**
- Problem (GAP-01, GAP-69): Init is one opaque function with no phase owner; managed bridge statics have no reset and no shutdown slot, and OnGameUnload is a side effect of render-pipeline release.
- Proposed change: Introduce named phases inside the existing host (PreInit/Init/Shutdown with one owner each) without changing public behaviour; add a managed shutdown entry to the bridge that resets statics and calls OnGameUnload explicitly; keep the ABI additive.
- Affected modules/files: `Host/Engine/Src/{EngineHost.cpp,Engine.cpp}`, `BridgeFunctions.h`, `Managed/Engine.Managed/NativeBridge.cs`, `EngineHost.h`.
- Risk: Change risk: phase extraction can reorder initialization; add names without changing the sequence first. Not doing: startup order stays implicit and a second init would observe stale state.
- Acceptance criteria: Each phase logs enter/exit in order and a test asserts a fixed order; shutdown calls the managed hook exactly once and resets statics.
- Dependencies: M-12.

**S-20 · Physics update model: interpolation and scaling plan · Effort L · SHOULD**
- Problem (GAP-39, GAP-42): No fixed-step interpolation, and the solver is single-threaded, O(n^2), linear-scan bound and silently capped.
- Proposed change: Store previous/current body poses and expose an interpolation alpha to render reads (or write interpolated transforms after each step); for scaling, fix the algorithmic hot spots first (hash-bucket broadphase, body/collider indices), measure, then decide whether a parallel solve is needed. Do not add a multithreaded flag before the data layout is ready.
- Affected modules/files: `Physics/Src/{PhysicsWorld.cpp,CollisionDetection.cpp}`, `Physics/Public/Physics/PhysicsWorld.h`, `World/Src/Transform.cpp`, self-tests/benchmarks.
- Risk: Change risk: interpolated rendering changes motion output and benchmark expectations; make it selectable. Not doing: visible stepping and silent truncation at scale.
- Acceptance criteria: A benchmark with N bodies reports the chosen complexity and no silent truncation; rendered motion is smooth between steps when interpolation is enabled; results are deterministic single-threaded.
- Dependencies: M-07; S-06 for any threading decision.

## 4. MAY - optimization and future capability

**Y-01 · Render thread with command-list handoff · Effort L · MAY**
- Problem (GAP-53): One global command list mirrors one recording thread; the frame structure cannot hand work to another thread.
- Proposed change: Design a per-frame command list with explicit ownership transfer (producer closes, consumer plays), then add a render thread that owns the backend. Keep submission order and fences identical to today.
- Affected modules/files: `RHI/Src/Rhi/RenderCore.cpp`, `VulkanRHI/Src/VulkanRenderer.cpp`, `Host/Engine/Src/Engine.cpp`, managed CommandBuffer and RenderPipelineManager.
- Risk: Change risk: high (synchronization, input latency, resize); requires the S-09 contract and M-04 handles first. Not doing: no issue today; this is a scaling decision.
- Acceptance criteria: Frame parity in captures; no validation errors; command recording on a worker thread while the main thread simulates.
- Dependencies: S-09, M-04, S-06.

**Y-02 · Parallel physics solver · Effort L · MAY**
- Problem (GAP-42): The solver is sequential and quadratic; large scenes need a different data layout.
- Proposed change: After the S-20 measurement, parallelise deterministic islands (gather/broadphase, then per-island solve) and add a determinism test.
- Affected modules/files: `Physics/Src/PhysicsWorld.cpp`, `Core/Src/Jobs.cpp`, physics tests.
- Risk: Change risk: parallel solvers are nondeterministic unless islands are isolated; keep a single-thread reference mode. Not doing: fine until scenes exceed the current caps.
- Acceptance criteria: Same contact results as the single-thread reference for the same input order; measurable speedup on a benchmark scene.
- Dependencies: S-20, S-06.

**Y-03 · Asynchronous resource streaming and hot reload · Effort L · MAY**
- Problem (GAP-44): Every load blocks the frame; nothing can be reloaded at runtime.
- Proposed change: Build on S-13's cache: asynchronous load jobs with an explicit pending state, plus a file-watch/reload path for editor iteration.
- Affected modules/files: `Resource/**`, `Core/Src/{FileSystem,Jobs}.cpp`, managed resource facades.
- Risk: Change risk: lifetime and frame-thread handoff bugs; needs generations and cancellation. Not doing: large assets stall frames in editing workflows.
- Acceptance criteria: A load runs asynchronously without frame stalls; a changed file reloads without restarting the process.
- Dependencies: S-13, S-06.

**Y-04 · Open the component/user-type model · Effort L · MAY**
- Problem (GAP-38): Four closed component kinds, fat union payloads, attached concepts as sibling tables; extension means a new table, handle kind and export set.
- Proposed change: If product needs custom components, introduce a registration mechanism (stable type id, payload storage, serializer hook) before adding more hard-coded kinds. Do not start with a full ECS rewrite.
- Affected modules/files: `World/Public/World/Component.h`, `World/Src/Scene.cpp`, `Interop/Src/SceneExport.cpp`, managed component bindings.
- Risk: Change risk: touches the entire scene model and serialization; only justified by a concrete feature. Not doing: no gap today if no external components are planned.
- Acceptance criteria: A registered custom component can be created, inspected and serialized without editing Scene tables.
- Dependencies: M-06, S-07.

**Y-05 · Editor multi-viewport and scoped UI state · Effort M · MAY**
- Problem (GAP-62): UI state is one process-global tree/frame/font table; editor multi-viewport cannot be expressed natively.
- Proposed change: Scope UI state by viewport or canvas id and route pointer events per viewport; only needed if the editor grows multiple scene views.
- Affected modules/files: `UI/Src/{UILayout,UiFrame}.cpp` and headers, managed editor viewport layout.
- Risk: Change risk: state scoping touches every UI call site. Not doing: single-viewport editor only.
- Acceptance criteria: Two canvases with independent hit-testing and layout render in one frame.
- Dependencies: S-10.

**Y-06 · Advanced present/output controls · Effort M · MAY**
- Problem (GAP-57): Present mode, format and composite alpha are fixed; only basic SDR output is possible.
- Proposed change: Expose vsync/present policy and format preferences through config; add HDR/colour-space handling only if the renderer gains a colour pipeline.
- Affected modules/files: `VulkanRHI/Src/VulkanSwapChain.cpp`, `Engine/Resources/Resource/render.yaml`, `Render/Src/GraphicsSystem.cpp`.
- Risk: Change risk: surface-dependent behavior needs per-machine validation. Not doing: no functional problem for the default path.
- Acceptance criteria: A config switch changes present mode without code changes; unsupported requests fall back with a log.
- Dependencies: S-12.

**Y-07 · Extend the GPU allocator to textures and render targets · Effort M · MAY**
- Problem (GAP-56): Only buffers use the suballocator; textures and render-target attachments allocate dedicated VkDeviceMemory.
- Proposed change: Reuse the block allocator for images and target attachments, with image-compatible memory-type selection and the existing generation-tagged handles.
- Affected modules/files: VulkanGpuAllocator, VulkanImage and VulkanRenderTarget files, `VulkanRHI/Src/VulkanRenderer.cpp`.
- Risk: Change risk: memory aliasing bugs are platform-specific; validation layers and capture tests required. Not doing: fine at current scale; becomes a fragmentation cost with many targets.
- Acceptance criteria: Allocator stats show textures and targets served from blocks; renders and readbacks unchanged.
- Dependencies: M-04, S-12.

**Y-08 · Managed reload and second-initialization support · Effort L · MAY**
- Problem (GAP-69): Bridge statics are process-lifetime and there is no managed shutdown; a second init or assembly reload sees stale state.
- Proposed change: If editor reload becomes a requirement, add an explicit managed unload that resets statics, unloads the bridge ALC and recreates instances; do not attempt while the bridge is the only managed entry.
- Affected modules/files: `Managed/Engine.Managed/NativeBridge.cs`, `Host/Dotnet/Src/DotnetHost.cpp`, `ScriptBackend/Src/ScriptBackend.cpp`.
- Risk: Change risk: ALC unloading is easy to get wrong; scope to the editor only. Not doing: no requirement today.
- Acceptance criteria: A test initializes, unloads and re-initializes in one process and runs a script both times.
- Dependencies: S-19.

## 5. Prioritized roadmap

**Wave 0 - stop the bleeding (about week 1).** M-01, M-02, M-05, M-10, S-01, S-03, S-08. All are S, touch isolated code, and remove a deterministic fault or a lying build step. No design decision and no format change is needed, so they can land in parallel.

**Wave 1 - trustworthy boundaries (weeks 2-3).** M-03, M-11, M-04, M-12, M-13, M-07. The ABI and handle boundaries are fixed before anything adds new bindings or resources; the exit contract is fixed before shutdown tests exist; startup configuration becomes validated before the build is touched. M-07 is here because wrong physics silently poisons every later gameplay test.

**Wave 2 - single ownership (weeks 3-5).** M-06, M-08, M-09, M-14, S-07, S-09. This is the wave of decisions: one scene format, one shader lifetime model, one build description, one frame-ownership contract. It depends on wave 1 because removing the JSON path or a build system while the ABI and teardown are still unstable multiplies failure modes.

**Wave 3 - subsystem hardening (weeks 5-8).** S-02, S-04, S-05, S-06, S-10, S-12, S-15, S-16, S-17, S-18. These can run in parallel by module: build/staging, editor, managed bindings, graphics, diagnostics. Each has a contained acceptance check and does not change the public startup contract.

**Wave 4 - capability (weeks 8-12+).** S-11, S-13, S-14, S-19, S-20, then the MAY items only when a product need exists. S-19 (phase seam) is deliberately late: it is the enabler for Y-01/Y-08 and is safest after the shutdown contract is real. Y-01 and Y-02 must not start before S-09/S-20 respectively.

Ordering rationale: (1) correctness before structure - a leak or an unversioned ABI invalidates any later refactor; (2) boundaries before bindings - M-03 and M-11 first, so new ABI work is checked; (3) formats before dedupe - M-06 before S-07, S-08 before S-18, otherwise two copies survive the cleanup; (4) build truth before tooling - M-09/M-10 before S-16; (5) ownership before threading - S-09/M-04 before Y-01 and S-20 before Y-02; (6) never two L items in the same file set in one wave.

## 6. Quick wins (each <= 1 day, independently verifiable)

1. **M-01** - one loop/iteration fix in `ScriptHost::Shutdown`; a leak disappears on every multi-script run.
2. **M-02** - six `try/catch` blocks around known entry points; user script bugs stop killing the process.
3. **M-05** - reset the object on slot recycle; removes inherited hidden/motion state from create.
4. **M-10** - flip `ContinueOnError` to false and make the tool build run the shader step; a broken shader now fails the build.
5. **S-01** - one setting (or one documented decision) in `VspEngine.props`; removes the exception-policy contradiction.
6. **S-03** - reject post-shutdown service lookups and drop the `Time` default arguments in `Mathf`; small and testable.
7. **S-08** - delete one duplicated 245-line header and add an include path; writer/reader can no longer drift.
8. **S-18 partial** - fix the pass-0 reflection export and the two stale header/config claims; tooling stops describing the wrong artifact.
9. **S-17 partial** - replace the click-set layout flag with actual drag state; the editor re-lays-out after resize.
10. **M-11 partial** - one shared library-name constant plus a name-only export diff script; the cheap half of ABI checking lands immediately.

## 7. Explicitly rejected or not proposed

These ideas were considered against the gap list and are intentionally absent from the plan:

1. **Migrate the startup/lifecycle to the f1 structure.** Out of scope for this deliverable: f1 is the reference for deliverable (d), and none of the MUST items requires it. The as-is fixes above stand on their own.
2. **Restore or complete the CMake build as a supported path.** Rejected: there is no tracked root `CMakeLists.txt`/`CMake/`, the helper functions are undefined, and dual build systems already produced the output-directory split (GAP-09). Keeping one working build is safer than reviving a second.
3. **Replace the custom containers, strings, math and YAML with STL/third-party libraries wholesale.** Rejected as disproportionate: the observed defects are targeted (exception policy, epsilon, duplicate YAML) and a wholesale swap rewrites every call site without a correctness argument.
4. **Add a render thread now.** Not proposed as an improvement: it needs the frame-ownership contract (S-09), generation handles (M-04) and a threading contract (S-06). It is tracked as Y-01, not as a MUST/SHOULD.
5. **Replace the physics engine with a third-party solver.** Rejected: the gaps are body-space correctness, missing queries/events and solver scaling, none of which requires a new solver; migration would discard tuning and add a large dependency. Fix M-07, extend S-14, measure S-20.
6. **Rewrite the scene model as an ECS or add a scripting component framework now.** Rejected: no concrete product requirement drives it. Y-04 is the only conditional path and it starts with a registry, not a rewrite.
7. **Add a second graphics backend.** Rejected: no requirement and no second surface; the RHI interface can stay as-is without abstraction work.
8. **Generate the whole P/Invoke/bridge surface from C++ headers (for example ClangSharp).** Rejected as a first step: signature fidelity is expensive and error-prone. The name/arity manifest in M-11 captures most of the safety; codegen can be revisited after the manifest exists.
9. **Split `Engine.Managed` into `Engine.Managed.Physics`/`Engine.Managed.IMGUI` assemblies.** Rejected: the split is driven by f1 naming, not by an as-is problem; the current single binding surface is exactly what M-11 makes verifiable.
10. **Host the editor in a separate process.** Rejected: no gap requires process isolation, and S-17 fixes the actual shell defects with far less risk.
11. **Managed hot reload / assembly unload now.** Deferred to Y-08; it needs the explicit managed shutdown hook (S-19) and is not required for correctness.
12. **Remove ICU, FreeType or the vendored third-party trees wholesale.** Rejected: ICU and FreeType are in active use. HarfBuzz is the only tree with a link-or-delete decision (S-11).
13. **A mandate to fix every gap-list entry.** Rejected: several entries are candidates for deletion rather than repair (native UI stack in S-10, dead shell/soft-body surface in M-14), and the gap list is risk-ordered evidence, not a work order.
14. **Add HDR/colour-management output.** Deferred to Y-06; no current requirement, and it belongs after the swapchain/present policy work in S-12.

## 8. Traceability matrix: improvement to gaps (MUST and SHOULD)

| Improvement | Gaps closed | Improvement | Gaps closed |
|---|---|---|---|
| M-01 | GAP-10 | M-02 | GAP-12 |
| M-03 | GAP-11 | M-04 | GAP-54 |
| M-05 | GAP-34 | M-06 | GAP-35 |
| M-07 | GAP-41 | M-08 | GAP-36, GAP-48 |
| M-09 | GAP-08, GAP-09 | M-10 | GAP-13, GAP-15 |
| M-11 | GAP-06, GAP-11 | M-12 | GAP-04, GAP-05 |
| M-13 | GAP-02, GAP-03, GAP-32, GAP-46 | M-14 | GAP-07, GAP-29, GAP-43 |
| S-01 | GAP-30 | S-02 | GAP-31 |
| S-03 | GAP-20, GAP-26 | S-04 | GAP-23, GAP-24, GAP-25 |
| S-05 | GAP-16, GAP-19, GAP-22, GAP-64 | S-06 | GAP-21, GAP-33 |
| S-07 | GAP-27, GAP-73 | S-08 | GAP-28 |
| S-09 | GAP-52 | S-10 | GAP-51, GAP-62, GAP-63 |
| S-11 | GAP-59, GAP-60, GAP-61 | S-12 | GAP-55, GAP-56, GAP-57, GAP-58 |
| S-13 | GAP-44, GAP-45 | S-14 | GAP-40 |
| S-15 | GAP-37, GAP-65, GAP-66, GAP-67, GAP-68 | S-16 | GAP-13, GAP-14, GAP-17, GAP-18 |
| S-17 | GAP-70, GAP-71, GAP-72, GAP-74 | S-18 | GAP-47, GAP-49, GAP-50 |
| S-19 | GAP-01, GAP-69 | S-20 | GAP-39, GAP-42 |

Two gap-list entries are closed only by MAY items: GAP-53, GAP-38. All other 72 entries are covered by at least one MUST or SHOULD item above. Coverage order inside a row is not priority order; priority comes from the item's section and the roadmap wave.

## 9. How to use this proposal

Start with the MUST set, in wave order, and take the acceptance criterion as the definition of done - not the code change. Re-run `02-gap-list.md`'s evidence after each wave: if an entry's cited code no longer exists and its behavior is asserted by a test, the gap is closed; if only the code moved, the gap is not. Effort and risk statements are deliberately conservative; the two L-sized MUST items (M-06, M-09) should be split into reviewable steps even though they are listed as one outcome. Nothing in this document claims a schedule; the waves express dependency and risk ordering only.

**Not in scope:** third-party internals, build artifacts, git history, the f1 migration plan, and any claim about runtime behavior that was not verified statically. The proposal is based on static analysis of the tracked sources; performance numbers for MAY items are hypotheses to be measured, not promised results.