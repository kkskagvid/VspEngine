# Runtime restructuring guide for DeepSeek V4.1 Flash

Implement the migration in buildable steps. The finished `Engine/Source/Runtime` tree contains seven native static-library projects and one managed group with three C# runtime projects. The existing game and editor must still launch, render, run scripts, and shut down through the same host and manifests. Use project membership, link inputs, exported symbols, and a real frame as evidence.

## Starting point

This guide uses the working tree based on `6bbf230`, including local changes and untracked sources. Its solution declares **12 native runtime static libraries**, one host DLL, and two launcher executables. The solution already contains all three requested managed runtime projects. A source check on this tree found **472 distinct native export names and 472 managed import names with matching arity**. Refresh these baselines before editing. The earlier architecture reports describe other revisions and, in the case of the f1 proposal, a different target. Use the live sources for counts, frame order, and available features. [Solution](../../VspEngine.slnx) · [Native build contract](../../MSBuild/VspEngine.props) · [Interop verifier](../../Engine/Tools/Build/VerifyInteropSurface.ps1)

**Use a fresh Release build for the ABI baseline.** The staged Debug host inspected during this audit exposed all eight launcher entry points and 472 `Vsp*` symbols. The staged Release host exposed six launcher entry points and 542 `Vsp*` symbols. It lacked `EngineHost_RequestExit` and `EngineHost_SimulateFatalError`, both of which the current launcher resolves. Record the exports again after rebuilding from source in each configuration. [Launcher symbol lookup](../../Engine/Source/Runtime/Launch/Src/LaunchHost.cpp)

## Destination and ownership

The requested module list leaves the live scene and process host without named owners. Use the following placement decisions for this migration. **Resource owns the scene records and their handles. Physics owns their simulation. Renderer owns their rendering.** This keeps the existing registry intact. **EngineHost remains the product that composes the static libraries.** Place it and the launchers under `Engine/Source/Programs` so a deployable game still has a DLL to load. These are source placements. Preserve product names, public managed types, serialized identities, and staged filenames.

| Final directory under Runtime | Build output | Sources and responsibilities |
|---|---|---|
| Core | `Core.lib` | Keep device output, strings, diagnostics, basic math, logging, file I/O, and platform contracts such as `Window` and `PlatformMisc`. Keep shared infrastructure used across modules, including allocation, service lifetime, time, jobs, events/input, configuration readers and native profiler data. |
| Platforms | `Platforms.lib` | Keep the Win32 window, message pump, cursor/input, OS library loading, filesystem primitives, timers, and process services. Supply the concrete implementations of Core's contracts. |
| RHI | `RHI.lib` | Keep `IGraphics`, RHI types, shader binding contract, allocator interface, and `RenderCore` command recording. Absorb **VulkanRHI** as the private Vulkan backend, including device, swapchain, buffers, descriptors, pipeline, render targets and command playback. Expose a neutral backend factory. |
| Renderer | `Renderer.lib` | Rename **Render**. Keep `GraphicsSystem`, its non-owning active backend and pipeline builders, mesh component views, and `UIRenderer`. Absorb native **UI** layout, draw lists, text registry, FreeType rasterization, and the existing native UI API implementations. Managed UI continues to compose the visible interface. |
| Resource | `Resource.lib` | Keep file/YAML resource access, path configuration, localization, subsystem configuration validation and shader library/cache. Absorb **World** as a scene subdirectory, including the object registry, game objects, transforms, components, camera/light, mesh/material/shader data, shader container/reflection, rigidbody/collider records and shared collision value types. |
| Physics | `Physics.lib` | Keep `PhysicsWorld`, collision detection, integration, contacts, queries and fixed-step policy. Read scene records and write results through Resource's scene API. Preserve the current rigid-body feature set. |
| ScriptBackend | `ScriptBackend.lib` | Combine the existing engine-facing script API, **Host/Dotnet** (nethost, hostfxr and bridge table), and **Interop** (flat C exports, adapters, script-instance/scene binding). Group C# hosting and export sources within this project. Keep domain operations in their owning libraries. |
| Managed | Three .NET 10 assemblies | **Engine.Managed** provides the bootstrap, basic wrappers, P/Invokes, script lifecycle and managed rendering API. **Engine.Managed.UI** owns retained and immediate-mode UI, text consumers and UI drawing. **Engine.Managed.Profiler** consumes native measurements and provides profiling UI. Retain all three project and assembly names. |

Use the existing `Public/<module>`, `Internal/<module>` and `Src` convention. Example destinations are `Resource/Public/Resource/Scene/Scene.h`, `RHI/Internal/RHI/Vulkan/`, `Renderer/Src/UI/` and `ScriptBackend/Src/CSharp/Exports/`. Convert include paths and build entries together. Internalize backend details while keeping every C export and callable managed wrapper functional.

| Current location under Runtime | Proposed location under Engine/Source | Contract to preserve |
|---|---|---|
| Host/Engine | Programs/EngineHost | `EngineHost.dll`, host POD header, subsystem ownership, DLL staging and map generation |
| Launch | Programs/Launch | Both launcher projects, shared Win32 entry, icons/resources, both manifests, runtimeconfig, and build-order-only host reference |
| Managed/Editor | Programs/Editor | `Editor.dll`, editor game module, optional profiler and registered self-test discovery |
| Managed/Engine.BuildTool | Programs/Engine.BuildTool | `Engine.BuildTool.dll` and its existing CLI consumer under Programs/VspBuildTool.Managed |
| Managed/Tests | Tests/VspTests | `VspTests.dll`, editor test discovery and managed build properties |

The game project stays under `Assembly`. HLSLCC and the build CLI stay under `Programs`. HLSLCC's own native library and the host DLL's import library are outside the count of seven runtime libraries.

## Dependency rules

Read each row as “the consumer may use public contracts from these owners.” Add a project reference only for an actual dependency. The host links all seven archives explicitly. Each module's internal include directory is private to that project.

| Consumer | Allowed native runtime dependencies |
|---|---|
| Core | None at project level |
| Platforms | Core |
| RHI | Core |
| Resource | Core, RHI (shader binding validation) |
| Renderer | Core, Resource, RHI |
| Physics | Core, Resource (scene state) |
| ScriptBackend | Core, Resource, RHI, Renderer, Physics |
| EngineHost product | All seven, including Platforms for concrete OS symbols |

**Platform binding.** Core declares static `PlatformMisc` methods. The Windows definitions compile into Platforms and resolve at the final product link. Core's file, logging and service code can call them before window registration. Separately, `Platforms::Register()` installs Core's window factory before the first `Window::Create()`. Preserve both mechanisms. Adding a Core-to-Platforms project reference would create a build cycle. [Core window factory](../../Engine/Source/Runtime/Core/Src/Window.cpp) · [Windows registration](../../Engine/Source/Runtime/Platforms/Src/Platforms.cpp) · [Platform methods](../../Engine/Source/Runtime/Platforms/Src/PlatformMisc.cpp)

**Scene and resources.** `Scene` allocates and resolves all nine object kinds. Keep one `Scene::Get()`, its table storage, creation/destruction cascade, slot reuse and stale-handle checks together. A handle has four kind bits, eight generation bits and a one-based 20-bit slot index. Zero is invalid. The shader cache checks whether a scene shader handle still resolves. Physics reads meshes, bodies, colliders and transforms from the same scene. Moving just the body table to Physics or the shader table to Renderer would give Resource callbacks into its consumers. Keep the data in Resource and pass handles through its public scene API. Preserve the scene/asset serialization formats and shader reload/invalidation semantics. [Scene](../../Engine/Source/Runtime/World/Public/World/Scene.h) · [Handle encoding](../../Engine/Source/Runtime/World/Public/World/Object.h) · [Shader cache](../../Engine/Source/Runtime/Resource/Src/ShaderLibrary.cpp) · [Physics world](../../Engine/Source/Runtime/Physics/Src/PhysicsWorld.cpp)

**Graphics and shader formats.** Move `CreateVulkanBackend` behind a small public RHI factory selected using the existing validated graphics setting. Preserve the current ownership transfer into the host's owning pointer. Keep Vulkan headers, handles and platform surface setup private to RHI. Retain Resource's use of `ShaderBindings` during loading. RHI can read the validated settings already published by the host through Core. Preserve HLSLCC's shared `Core/VsfoFormat.h`, its SPIR-V binding assignments and the loader's validation of compiled shaders. Keep Renderer above RHI, including the managed-driven pipeline builders. [Factory caller](../../Engine/Source/Runtime/Host/Engine/Src/Engine.cpp) · [Backend interface](../../Engine/Source/Runtime/RHI/Public/RHI/IGraphics.h) · [Graphics system](../../Engine/Source/Runtime/Render/Src/GraphicsSystem.cpp) · [VSFO writer](../../Engine/Source/Programs/HLSLCC/VsfoWriter.cpp)

## Implementation sequence

Complete each numbered step as one reviewable change. At each checkpoint record the affected projects, the command run, and the result. If a check fails, compare against the baseline and repair that step before combining it with the next move.

1. **Capture the working baseline.** From the root, record `git status --short`. Inventory native `ClCompile` entries, project references, exported names, and managed project membership. Include untracked sources and honor existing deletions. Use the build, ABI, and acceptance commands below against the current tree. From a freshly built host record the sorted names of all `EngineHost_*` and `Vsp*` exports with `dumpbin /exports`. Keep a baseline outside source control for comparison. Preserve unrelated local work. Only migrate files you can account for in a destination.
2. **Consolidate the scene.** Move the World sources into Resource, retaining their types, signatures and tables. Replace World project references and include roots in Physics, Render, Interop and the host with Resource's public scene headers. Remove Resource's old World reference and the host's World link input when the move builds. Verify shader load/cache, scene save/load, stale handles and fixed-step collision behavior. One source file must compile into one archive.
3. **Fold Vulkan into RHI.** Transfer Vulkan's project-specific includes, defines and source/header lists into RHI. Add the neutral factory, call it from the host, and remove the host include for the Vulkan factory. Keep the final Vulkan loader link dependency and staging. Build and launch through the normal host, then exercise backend initialization, resize and capture before retiring the Vulkan project. Confirm no public RHI header requires a Vulkan SDK type.
4. **Form Renderer.** Rename the Render project and output, preserving its GUID. Move native UI sources and required headers under Renderer, carrying FreeType/ICU settings and the final link inputs. Update mesh, RHI, text and UI export adapters to the new headers. Preserve native UI functions even where the managed pipeline currently provides layout. Check both a game frame with legible text and the editor UI. Update or retire the old Render/UI project entries in the same build step.
5. **Consolidate the script boundary.** Move DotnetHost internals and every Interop translation unit into ScriptBackend. Preserve the separation between host-to-managed callbacks and managed-to-native exports described below. Update both source scan roots and `/WHOLEARCHIVE` at the same time as the host link. Remove the old Interop/DotnetHost targets and build edges. Compare actual DLL exports and run the managed bootstrap and teardown checks before moving on.
6. **Move product projects out of Runtime.** Relocate EngineHost, Launch, the editor, build-tool library and tests to the paths above. Give relocated C# projects the same shared props and output root they inherited under Managed. Update the solution, relative imports, build dependencies, project references, script path construction and staging configuration. Retain the current managed runtime projects and their reference directions. Build the mixed solution, run the editor and game launchers, and exercise the build CLI's project discovery and staging.
7. **Close the migration.** Remove superseded project/filter files and transitional include aliases after all consumers have moved. Check the surviving project files against the ownership and dependency tables, including their explicit link inputs. Update current build/architecture documentation. Run the final checks from a clean build of the migrated sources, using the same compiler and runtime as the baseline. Reuse the bundled third-party libraries, private .NET runtime and shader tools when preparing fresh first-party outputs.

## Contracts to check during the moves

**Host ABI and lifetime.** The current launcher resolves eight `EngineHost_*` symbols — `Create`, `LoadAssembly`, `Initialize`, `Tick`, `RequestExit`, `SimulateFatalError`, `Shutdown` and `Destroy`. Keep the DLL name, calling convention, POD sizes, field offsets and entry points. Build both launchers against the host header and load the DLL dynamically. The host owns native globals in one process image. Retain ordered exit notification, partial-initialization cleanup and safe repeated shutdown. [Host header](../../Engine/Source/Runtime/Host/Engine/Public/EngineHost/EngineHost.h) · [Launcher symbol lookup](../../Engine/Source/Runtime/Launch/Src/LaunchHost.cpp)

**Frame and teardown.** Keep the frame on the engine thread. The host opens the command list, pumps input, runs script updates, and advances zero or more fixed physics steps with per-step callbacks. Managed code records the frame and closes the list through `VspRhi_EndFrame`. The host then calls `IGraphics::RenderFrame()` for playback and presentation before running late update. Preserve capture, resize and frame-budget exit. During teardown, release script instances and the managed pipeline while the runtime and GPU are alive, detach the active backend before destroying it, clear Physics before Scene, then close host services in their existing order. Keep failure paths, including early window closure and configuration failure, operational. [Frame driver and engine destructor](../../Engine/Source/Runtime/Host/Engine/Src/Engine.cpp) · [Host lifecycle](../../Engine/Source/Runtime/Host/Engine/Src/EngineHost.cpp)

**Two directions of interop.** For managed-to-native calls, `Engine.Managed` owns the P/Invoke declarations, including text, native UI and profiler access. They bind to `EngineHost`. The native verifier scans `CSHARP_EXPORT` functions and matches names and parameter counts. Retarget its native root to the moved exports and retain its managed coverage, including relocated consumers. Compare the built DLL's exported names as well. Source parity alone cannot detect a dropped archive member, a changed calling convention or a changed struct layout. Keep return/error behavior, encoding, buffer lengths and blittable types intact. [Managed import owner](../../Engine/Source/Runtime/Managed/Engine.Managed/Engine.Managed.csproj) · [Verifier](../../Engine/Tools/Build/VerifyInteropSurface.ps1)

For native-to-managed calls, preserve hostfxr bootstrap of `VspEngine.NativeBridge, Engine.Managed` via `GetBridgeFunctionTable`. The live protocol is **v2, two header slots plus 13 function slots**. The configured `bridgeFunctionCount` is **15**. Preserve slot order, delegate lifetimes, validation of version/count/capacity/null slots and `NotifyAppExit`. Preserve exception containment and script discovery across the shared assembly load context. [Native table](../../Engine/Source/Runtime/Host/Dotnet/Public/DotnetHost/BridgeFunctions.h) · [Managed table](../../Engine/Source/Runtime/Managed/Engine.Managed/NativeBridge.cs) · [Bootstrap configuration](../../Engine/Resources/Resource/engine.yaml)

**Managed composition.** Keep the project-reference direction `Profiler → UI → Engine.Managed`, the base assembly's friend access for UI, and the delegate registration that lets the base invoke UI drawing and release. Native CPU measurements stay in Core and cross ScriptBackend. Game load order is `Engine.Managed → Engine.Managed.UI → GameAssembly`. Editor order is `Engine.Managed → Engine.Managed.UI → Engine.Managed.Profiler → Editor`. Preserve editor discovery of tests and optional profiling. Exercise both manifests independently. [Game manifest](../../Engine/Source/Runtime/Launch/Manifests/game.manifest) · [Editor manifest](../../Engine/Source/Runtime/Launch/Manifests/editor.manifest) · [Managed module seam](../../Engine/Source/Runtime/Managed/Engine.Managed/IManagedModule.cs)

## Build and staging edits that must travel with a move

| Build surface | Required edit and evidence |
|---|---|
| Mixed solution and native projects | Adjust solution paths, project GUID references, `BuildDependency`, `ClCompile`, `ClInclude`, resource items, filters, relative props imports and include roots in both x64 configurations. Preserve v145, the shared CRT settings, defines and per-config third-party libraries. Resolve duplicate object basenames if a merged project introduces any. [Solution](../../VspEngine.slnx) · [Shared props](../../MSBuild/VspEngine.props) |
| Host linker | Replace the old 12 runtime archive inputs with the seven outputs above. Keep explicit `AdditionalDependencies` and order-only references with `LinkLibraryDependencies=false` consistent. Transfer `/WHOLEARCHIVE:` from `VspInterop.lib` to `VspScriptBackend.lib` so P/Invoke-only functions survive Release linking. Retain ICU, FreeType, Vulkan and Windows import libraries, map generation and the post-build checks. [Current host link and targets](../../Engine/Source/Runtime/Host/Engine/EngineHost.vcxproj) |
| Managed projects and build CLI | Preserve `net10.0`/x64, flat output, friend assembly, HLSLCC build order and shader targets. Update source discovery in `CollectManagedProjectPaths` so it still finds the editor/tests outside Runtime and still excludes the running build-tool library. Fix the CLI project reference and all project builds in acceptance scripts. [Shared managed props](../../Engine/Source/Runtime/Managed/Managed.Build.props) · [Project discovery](../../Engine/Source/Runtime/Managed/Engine.BuildTool/Compiler/CodeCompiler.cs) · [CLI project](../../Engine/Source/Programs/VspBuildTool.Managed/VspBuildTool.Managed.csproj) |
| Staging and packaging | Update the runtimeconfig source path in the path YAML and the launchers' copy targets. Check source-built, staged, and packaged layouts independently. Preserve existing path overrides, manifest order, shader compilation and the package descriptor's file selection. The DLLs listed by a launch manifest are only part of the staged payload. Inspect the CLI stage plan and compare payload names with the baseline. [Path configuration](../../Engine/Resources/Config/VspPaths.yaml) · [Native staging](../../Engine/Tools/Build/StageRuntime.ps1) · [Game packaging configuration](../../Assembly/Project/Config.yaml) |

## Verification and completion

Run from the repository root on Windows x64 with Visual Studio v145/MSBuild, the .NET 10 SDK, the repository's third-party binaries and a Vulkan-capable device for the runtime checks. Execute each line separately and inspect its exit status. Record pre-existing failures before making changes. Commands below are implementation gates. The source-only interop check is the one run while preparing this guide.

~~~powershell
# Baseline and after the ScriptBackend move
.\Engine\Tools\Build\VerifyInteropSurface.ps1

# Final mixed-solution builds, staging checks and deterministic game smoke runs
.\Engine\Tools\Build\VerifyVisualStudioBuild.ps1 -Configuration Debug
.\Engine\Tools\Build\VerifyVisualStudioBuild.ps1 -Configuration Release

# Full functional acceptance against the newly built Debug runtime
.\Engine\Tools\Acceptance\RunAcceptance.ps1 -Configuration Debug

# Inspect the final native surface from a VS developer shell in each configuration
dumpbin /exports Engine\Binaries\Release\EngineHost.dll
~~~

Choose a focused checkpoint by subsystem. Run `RunAcceptance.VspCore.ps1` for native services and bridge behavior, `RunAcceptance.HLSLCC.ps1` for shader compatibility, `RunAcceptance.VspEngine.ps1` for rendering, `RunAcceptance.Assembly.ps1` for the game/physics path, and `RunAcceptance.VspEditor.ps1` for editor behavior. [Acceptance suite](../../Engine/Tools/Acceptance/)

The build-tool acceptance script exercises shader mode. Test the moved project discovery and stage path separately using the [CLI commands](../../Engine/Source/Programs/VspBuildTool.Managed/README.md). Use a fresh destination for staging and compare the resulting files with the pre-move payload.

**Finish when all of the following have evidence.**

- The solution's first-party Runtime projects consist of seven `StaticLibrary` projects in Debug and Release plus precisely the three runtime C# projects. Each former project's compiled sources have a destination. No active solution, project, script, or configuration depends on a retired project path or library. Inspect compile inputs for duplicate or orphaned translation units.
- An actual relink uses the seven current archives from `Engine/Intermediate/Object/<Configuration>_x64/lib`. The host map/link transcript and DLL export comparison agree with the baseline. Stale libraries in an intermediate directory do not count as evidence of a dependency.
- The staged tree in `Engine/Binaries/<Configuration>` contains the host, both launchers, expected managed DLLs, manifests, runtimeconfig, Vulkan loader and shader/content payload. All source imports match, the bootstrap table validates, and both launchers complete a bounded run. Editor self-tests, UI/text, shader compilation, rendered frames, physics behavior, and ordered exit meet the existing acceptance checks.
- Report the final source-to-module map, commands and results, including any check that the available environment could not execute. Keep architectural changes distinguishable from any pre-existing baseline failure.
