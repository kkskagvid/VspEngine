# VspEngine AS-IS Architecture Specification

**Scope and evidence.** This document describes VspEngine exactly as the code in this working tree implements it. It is self-contained: a reader who has not seen the per-module research documents can use it to understand what runs, where it lives and what constrains it. Structural claims carry a repo-relative path:line citation, or a path citation where a line range is not meaningful. The code is the authority; where a source comment or a prior analysis document disagrees with behaviour, the behaviour is recorded and the conflict is called out in section 11.6. "Absent" means a repository-wide search found no implementation. The reference target structure "f1" is not used here and migration to it is out of scope; this document is as-is only.

**Conventions.** Paths are repository-relative. "Frame thread" is the single thread that starts in wWinMain and executes every frame. "Runtime" is the native image Engine.Native.dll; "managed layer" is the set of C# assemblies loaded into it at run time. Line counts are physical lines of tracked first-party source, measured over *.h/*.cpp for native modules and *.cs (excluding obj/bin) for managed projects.

## 1. System overview

### 1.1 What the project is

VspEngine is a Windows x64 game/editor runtime written in C++20. It is not a set of DLLs: the seven native runtime static libraries are aggregated with the host code into one shared image, Engine.Native.dll (Engine/Source/Runtime/Engine.Native/Engine.Native.vcxproj; the only DynamicLibrary target in the tree). Two thin executables, Launch_Game.exe and Launch_Editor.exe, are the process entries; they statically link Core for the shared UTF-8 command-line helpers (Engine/Source/Launch/Launch_Game.vcxproj), link no other engine library, and reach the runtime through EngineMain declared in Engine/Source/Runtime/Engine.Native/Public/Engine.Native/EngineRuntime.h.

The runtime restructure that this revision records collapsed the former twelve native runtime modules into exactly seven: World became the scene subdirectory of Resource, Render and UI became Renderer, VulkanRHI became RHI's private backend, and Interop plus DotnetHost became ScriptBackend. The product was consolidated on top of that: the one native image is \`Runtime/Engine.Native\` (\`Engine.Native.dll\`), the two launchers live in \`Engine/Source/Launch\`, the editor in \`Engine/Source/Editor\`, and the build tool and the tests in \`Engine/Source/Programs\` and \`Engine/Source/Tests\`. The twelve-module layout is the pre-restructure baseline only.

The scripted half of the engine is an embedded .NET 10 runtime (CoreCLR) hosted through nethost/hostfxr with a fixed managed bootstrap type and a twelve-slot function table (ScriptBackend/Src/CSharp/Host/DotnetHost.cpp:42-95, 167-222). Managed code owns the game/editor logic, the render pipeline and - critically - the user interface. The native graphics stack is a Vulkan 1.3 renderer behind a pure-virtual backend interface (RHI/Public/RHI/IGraphics.h:23-141); the backend implementation is private under Engine/Source/Runtime/RHI/Internal/RHI/Vulkan, and the neutral factory every other module calls is RHI/Public/RHI/GraphicsBackendFactory.h:37. Shaders are authored in HLSL, compiled offline by a first-party toolchain (HLSLCC.exe, Engine/Source/Programs/HLSLCC) into SPIR-V, renumbered onto the engine's descriptor contract and packed into a .vsfo container (Core/Public/Core/VsfoFormat.h:38-245; Programs/HLSLCC/VsfoWriter.h).

The editor and game share the same launcher sources. `GameEngine::ReadManifest` in `Engine/Source/Runtime/Engine.Native/Src/GameEngine.cpp` selects `editor.manifest` for `Launch_Editor.exe` and `game.manifest` for other executable names. The editor list ends with `Editor.dll`, whose `EditorGameModule` implements the game entry point.

The whole build is data-driven: a required path document (VspPaths.yaml) names every directory, file name and probe list; a typed settings document (engine.yaml) supplies every business value and missing required keys refuse the run; subsystem YAMLs configure render, native UI, managed UI, editor, profiler and the shader compiler. There is no built-in path default and no silent fallback for required keys (Engine/Source/Runtime/Engine.Native/Src/EngineHost.cpp:327-353; Resource/Src/VspPaths.cpp:190-259).

### 1.2 Run-time artifacts and who draws the interface

The staged run directory holds Launch_Game.exe, Launch_Editor.exe, Engine.Native.dll, Engine.Native.map, the manifest and runtimeconfig, HLSLCC.exe, VspBuildTool.exe, and the managed assemblies Engine.Managed.dll, Engine.Managed.UI.dll, Engine.Managed.Profiler.dll, Editor.dll, GameAssembly.dll, Engine.BuildTool.dll, VspTests.dll, plus content directories (Config, Resource, Locales, Shaders, Builtin, Ui, Assets, Project) and a private .NET runtime (observed at Engine/Binaries/Debug; staging script Engine/Tools/Build/StageRuntime.ps1:283-317).

The interface is drawn by managed code. Engine.Managed.UI records UI quads through the wrapped RHI C ABI inside the engine's own render pass (Engine/Source/Runtime/Managed/Engine.Managed.UI/UI/GUI/UiSystem.cs:212; Engine.Managed.UI/UI/UiRenderer.cs:299-362; RenderPipelineManager.cs:210,240). The native UI layer (now inside Renderer: retained layout tree, immediate-mode buffer, draw list, FreeType text) is fully implemented, exported through 32 C ABI functions, and has no run-time caller: UIRenderer is never instantiated (Renderer/Src/UIRenderer.cpp is referenced only by its own header and the project file) and the managed wrappers of the native UI ABI (Engine.Managed/UI/UiNativeApi.cs, Engine.Managed.UI/UI/UiNativeBridge.cs) are never called. Native UI is dead code; managed UI is the live path (also sections 8.7 and 11.6).

### 1.3 Size and composition

| Layer | Projects / units | Files | Lines |
|---|---|---|---|
| Native runtime modules (7 static libs + Engine.Native) and the launchers | Core, Platforms, RHI, Renderer, Resource, Physics, ScriptBackend, Engine.Native.dll, Launch_*.exe | 225 | 59,718 |
| Shader toolchain | HLSLCC.exe + HLSLCCLib | 32 | 9,300 |
| Managed runtime + UI + editor + tools + tests | Engine.Managed, Engine.Managed.UI, Engine.Managed.Profiler, Editor, Engine.BuildTool, Tests | 173 | 39,819 |
| Managed CLI | VspBuildTool.Managed | 6 | 845 |
| Game project | Assembly/GameAssembly | 11 | 3,367 |

The largest single native modules are Core (16,336 lines), RHI (10,855, Vulkan included) and Resource (10,753, scene included); the largest managed module is Engine.Managed (18,340) whose 23 files declare the native binding surface.

## 2. Repository and product map

### 2.1 Source tree

```
Engine/
  Source/
    Runtime/                       SEVEN native static-library projects + the native image
      Core/             Core.vcxproj              static lib    76 files  16,336 lines
      Platforms/        Platforms.vcxproj         static lib     5         1,999
      RHI/              RHI.vcxproj               static lib    31        10,855   (Vulkan private under Internal/RHI/Vulkan)
      Renderer/         Renderer.vcxproj          static lib    22         6,121   (absorbs Render + native UI)
      Resource/         Resource.vcxproj          static lib    41        10,753   (absorbs the scene under Public/Resource/Scene)
      Physics/          Physics.vcxproj           static lib     6         2,715
      ScriptBackend/    ScriptBackend.vcxproj     static lib    32         7,797   (absorbs Interop exports + the .NET host)
      Engine.Native/    Engine.Native.vcxproj      shared DLL     7         2,239   (Engine.Native.dll)
      Managed/          Engine.Managed, Engine.Managed.UI, Engine.Managed.Profiler
                        plus Directory.Build.props / Managed.Build.props
                                                        3 assemblies 133 files  27,055
    Launch/                       THE PROCESS ENTRIES
      Launch_Game/Editor.vcxproj                   exe            5           903
    Editor/                       Editor.csproj    net10.0 lib     7         4,633
    Programs/                     THE TOOLS
      Engine.BuildTool/ Engine.BuildTool.csproj    net10.0 lib  19         4,989
      HLSLCC/           HLSLCC.exe + HLSLCCLib     tool/static  32         9,300
      VspBuildTool.Managed/  VspBuildTool.exe      CLI           6           845
    Tests/
      VspTests/         VspTests.csproj            net10.0 lib  14         3,142
  Tools/Build/          StageRuntime.ps1, CompileShaders.ps1 (build helpers; verification lives in Engine/Source/Programs/AutoTest)
  Resources/            Config/VspPaths.yaml; Resource/{engine,render,ui,ui-native,editor,
                        profiler,render.managed}.yaml; Shaders; Locales; hlslcc.yaml
  Intermediate/Object/<Cfg>_x64/lib/   static-library output
  Binaries/<Cfg>/       run directory (all non-static outputs) + dotnet/ private runtime
  Binaries/<Cfg>/lib/   leftover static libs from the last CMake configure (stale)
MSBuild/VspEngine.props  the single MSBuild contract imported by every native project; adds
                         VspProgramsRoot and VspTestsRoot beside VspRuntimeRoot
Assembly/               game project: Assembly.csproj, Assets, Project
VspEngine.slnx          the solution (x64 Debug/Release; folders /Runtime/ (7 native + 3
                        managed), /Programs/, /Tests/, /Game/)
```

The counts above were re-measured over the restructured working tree (physical lines of `*.h`/`*.cpp` for native projects, `*.cs` excluding `obj/` for managed projects). Historical subsystem sections below that cite `World/`, `Render/`, `UI/`, `VulkanRHI/`, `Interop/` or `Host/Engine` file paths describe files now owned by Resource/`Public/Resource/Scene`, Renderer, RHI, ScriptBackend and `Runtime/Engine.Native` respectively.

### 2.2 Build products

| Target | Kind | Output |
|---|---|---|
| Core, Platforms, RHI, Renderer, Resource, Physics, ScriptBackend | StaticLibrary | Engine/Intermediate/Object/<Cfg>_x64/lib/<Target>.lib (Core.lib, Platforms.lib, RHI.lib, Renderer.lib, Resource.lib, Physics.lib, ScriptBackend.lib) |
| Engine.Native | DynamicLibrary (the only shared native image) | Engine/Binaries/<Cfg>/Engine.Native.dll (+ .lib/.exp in the lib dir, Engine.Native.map in the run dir) |
| Launch_Game, Launch_Editor | Application | Engine/Binaries/<Cfg>/Launch_Game.exe, Launch_Editor.exe |
| HLSLCC, HLSLCCLib | Application + StaticLibrary | Engine/Binaries/<Cfg>/HLSLCC.exe, HLSLCCLib.lib |
| Engine.Managed, Engine.Managed.UI, Engine.Managed.Profiler, Editor, GameAssembly, Engine.BuildTool, VspTests | net10.0 libraries, x64 | flat in Engine/Binaries/<Cfg>/ |
| VspBuildTool | net10.0 executable | Engine/Binaries/<Cfg>/VspBuildTool.exe + .runtimeconfig.json |

The output split is defined once in MSBuild/VspEngine.props (repository layout, the two output directories, the include roots, the C++20/C11 compiler contract and the Debug/Release CRT choice): static libraries go under Engine/Intermediate/Object and everything executable or loadable lands in Engine/Binaries/<Cfg>. Every native project imports that file by relative path (for example Engine.Native.vcxproj, Launch_Game.vcxproj:60-64); every managed project imports Managed.Build.props, which sets a flat OutputPath into the same run directory (Engine/Source/Runtime/Managed/Managed.Build.props; Assembly/Directory.Build.props). One MSBuild invocation of VspEngine.slnx therefore produces native and managed outputs side by side, which is why DllImport("Engine.Native") resolves without a copy step.

### 2.3 The real build description versus the orphaned one

The working build is Visual Studio plus MSBuild: VspEngine.slnx lists 12 native project entries (the seven runtime static libraries, Engine.Native.dll, the two Launch executables and the two HLSLCC projects) and 8 managed projects (Engine.Managed, Engine.Managed.UI, Engine.Managed.Profiler, Editor, Engine.BuildTool, VspBuildTool.Managed, VspTests, Assembly) with explicit BuildDependency edges, grouped into /Runtime/, /Programs/, /Tests/ and /Game/ folders; toolset v145, VCProjectVersion 18.0, Windows SDK 10.0 are named per project (Launch_Game.vcxproj:31,43,49). Build/staging verification is AutoTest's `build` stage (`build.solution` via `vsp_msbuild`, `build.stage-artifacts`, `build.interop-surface`, `build.verify-smoke`); the legacy VerifyVisualStudioBuild.ps1 was removed and AutoTest is the only verification path.

The CMake description is dead text. There is no root CMakeLists.txt and no CMake/ directory in the tree, while 16 CMakeLists.txt files exist under Engine/Source/Runtime (ten module directories, Launch, Managed, the two Host directories and two compatibility directories; Core has none) and every one of them calls the undefined functions vsp_add_module / vsp_add_managed_project and names a CMake/StageRuntime.cmake that does not exist. The compatibility directories Engine/Source/Runtime/EngineHost and Engine/Source/Runtime/DotnetHost contain only add_subdirectory forwards to paths that are laid out differently now. A CMake configure of the tracked tree cannot succeed. Stale CMake build artifacts under Engine/Intermediate/BuildNative are the only evidence it once ran.

## 3. Module dependency graph

### 3.1 Native project references (from the .vcxproj files)

| Project | ProjectReferences |
|---|---|
| Core | none |
| Platforms | Core (build order only, LinkLibraryDependencies=false) |
| RHI | Core (build order only) |
| Renderer | Core, Resource, RHI (build order only) |
| Resource | Core, RHI (build order only) |
| Physics | Core, Resource (build order only) |
| ScriptBackend | Core, Resource, RHI, Renderer, Physics (build order only) |
| Engine.Native.dll | all seven static libraries explicitly; /WHOLEARCHIVE:ScriptBackend.lib |
| Launch_*.exe | Core statically linked (explicit Core.lib); Engine.Native.vcxproj as build order only; compiles against EngineRuntime.h |

### 3.2 Layered dependency DAG

The graph is nearly a layered DAG; edges that stay on the same layer are marked (*).

```
L6  Launch_Game.exe / Launch_Editor.exe      Core statically linked; LoadLibrary + EngineMain only
L5  Engine.Native.dll  [Runtime/Engine.Native]    aggregates every layer below; /WHOLEARCHIVE ScriptBackend.lib
L4  ScriptBackend                            the 472-export ABI + the .NET host + ScriptHost instance bridge
L3  Renderer (*)                             GraphicsSystem + native UI
L2  Physics                 Resource (*)     RHI (private Vulkan backend)
L1  Platforms
L0  Core   (no project references; declares the platform facade that Platforms implements)
```

Read the restructure dependencies from the project references: Renderer depends on Core, Resource and RHI; Resource on Core and RHI; Physics on Core and Resource; ScriptBackend on Core, Resource, RHI, Renderer and Physics; Platforms and RHI on Core for build order only. The host product links all seven archives explicitly.

### 3.3 Managed assembly DAG

```
VspTests.dll
  +-- Editor.dll                     (InternalsVisibleTo VspTests)
  |     +-- Engine.Managed.dll
  |     +-- Engine.Managed.UI.dll
  |           +-- Engine.Managed.dll
  +-- Engine.BuildTool.dll           (no managed dependencies)
  +-- Engine.Managed.dll
  +-- Engine.Managed.UI.dll
        +-- Engine.Managed.dll

GameAssembly.dll
  +-- Engine.Managed.dll
  +-- Engine.Managed.UI.dll
        +-- Engine.Managed.dll

VspBuildTool.exe
  +-- Engine.BuildTool.dll

Engine.Managed.Profiler.dll          (editor plugin, loaded by assembly name)
  +-- Engine.Managed.UI.dll
        +-- Engine.Managed.dll
```
Nesting means "the parent project references the child projects"; the game assembly is the game run's application assembly and Editor.dll is the editor run's.

Precisely: Assembly -> {Engine.Managed, Engine.Managed.UI}; Editor -> {Engine.Managed, Engine.Managed.UI} and grants InternalsVisibleTo("VspTests"); Engine.Managed.UI -> Engine.Managed; Engine.Managed.Profiler -> Engine.Managed.UI; VspTests -> {Editor, Engine.BuildTool, Engine.Managed, Engine.Managed.UI}; VspBuildTool.Managed -> Engine.BuildTool; Engine.BuildTool -> nothing; Engine.Managed -> nothing (every csproj ProjectReference was verified). No managed assembly references the editor, profiler, tests or game; the editor is reached only by assembly name at run time.

The run-time load order is not the static reference order: the manifest drives it. game.manifest = Engine.Managed.dll, Engine.Managed.UI.dll, GameAssembly.dll; editor.manifest = Engine.Managed.dll, Engine.Managed.UI.dll, Engine.Managed.Profiler.dll, Editor.dll (Launch/Manifests/*.manifest). Entry 0 is the hostfxr bootstrap and must contain the managed bridge; every later entry loads into the same AssemblyLoadContext through bridge slot 8.

### 3.4 Layering inversions actually present

1. **Core declares a platform interface that only Platforms implements, with no project reference.** Core/Public/Core/PlatformMisc.h:19-187 declares the entire OS facade and Core code calls it (for example Core/Src/Logging/Log.cpp, Core/Src/Input/InputManager.cpp); the only implementation is Platforms/Src/PlatformMisc.cpp under VSP_PLATFORM_WINDOWS. Core.vcxproj has no ProjectReference and no dependency on Platforms; Platforms declares Core for build order only. The cycle is resolved only because Engine.Native.vcxproj links both libraries into one image, so Core cannot be linked or tested standalone.
2. **The asset layer owns the scene it validates against.** Resource now contains both the scene tables and ShaderLibrary, so the former Resource-to-World edge is gone; its remaining cross-layer edge is RHI, which ShaderLibrary validates the shader binding contract against (Resource/Src/ShaderLibrary.cpp:229-484; Resource.vcxproj). There is no loader interface another layer could implement; adding an asset type means extending Resource.
3. **The Renderer module does not render.** GraphicsSystem is a validating forwarder to the active backend plus pipeline-state builders (Renderer/Src/GraphicsSystem.cpp:57-509); MeshFilter/MeshRenderer are typed views over Resource component tables; UIRenderer is never instantiated. The per-frame render pipeline lives in managed code (Engine.Managed/Rendering/RenderPipelineManager.cs:105-245) and the native frame body only opens the command list and presents it (Runtime/Engine.Native/Src/Engine.cpp:582, 676).
4. **The host no longer names a backend, but it still chooses the moment.** The restructure moved the Vulkan implementation behind RHI's private `Internal/RHI/Vulkan` directory and the selection into the neutral `CreateGraphicsBackend()` factory; GameEngine::Initialize is its only caller (Runtime/Engine.Native/Src/Engine.cpp:479). RHI therefore owns the backend choice, while the host still owns backend lifetime.
5. **ScriptBackend is a second aggregator.** It merges the former Interop and DotnetHost projects, references five runtime modules (Core, Resource, RHI, Renderer, Physics) and exposes the whole C ABI plus the managed bridge over them, so the largest share of the native graph flows through one module whose own interface is a flat C export list.

## 4. Process and startup architecture

### 4.1 Exact as-is sequence from process entry to first frame

```
wWinMain                                      Launch/Src/Windows/LaunchWindows.cpp
  Launch::LaunchEngine(GetCommandLineW())     Launch/Src/LaunchEngine.cpp
    SetUnhandledExceptionFilter(LaunchCrashHandler)
    CommandLineToArgvW -> UTF-8 argument text
    LoadLibraryExW, GetProcAddress("EngineMain"), FreeLibrary
    EngineMain(cmdline)                       Engine.Native/Src/EngineMain.cpp
      Application::ProcessArguments
      GameEngine::Create
      GameEngine::Initialize
        GameEngine::Start
          ReadManifest
          Application::SetEnvironment
          Start services and the frame engine
      while (GameEngine::Tick()) {}
      GameEngine::Destroy
    FreeLibrary
```

The launcher parses the Windows command line into UTF-8 arguments (without the executable token),
passes them to `EngineMain` and returns the runtime's exit code. The runtime reads the selected YAML
manifest beside the executable, resolves the ordered `assemblies` list, sets up the working directory
and drives the frame loop.

### 4.2 EngineHost_Initialize - the actual order

| # | Step | Evidence |
|---|---|---|
| 1 | VspPaths::Initialize(explicit path); fatal if unloaded | EngineHost.cpp:332-340 |
| 2 | Config::SetDirectory(resource dir); Config::LoadFile("engine.yaml"); EngineSettings::Load | EngineHost.cpp:344-353 |
| 3 | graphics.backend gate (must be "vulkan") | EngineHost.cpp:355-361 |
| 4 | host config overrides from typed settings; automation schedule expansion | EngineHost.cpp:365-378 |
| 5 | log backends created/registered; crash-log directory | EngineHost.cpp:380-385 |
| 6 | Platforms::Register() - installs the Win32 window factory | EngineHost.cpp:389 |
| 7 | JobSystem::Initialize(jobs.workerCount) | EngineHost.cpp:393-398 |
| 8 | "Event" - log line only; there is no event subsystem object | EngineHost.cpp:400-401 |
| 9 | Profiler::Initialize() | EngineHost.cpp:404-406 |
| 10 | "Resource" - log line only (the path service was step 1) | EngineHost.cpp:408-412 |
| 11 | resolve Launch.runtimeconfig.json + .NET root from VspPaths; fatal without a root | EngineHost.cpp:420-439 |
| 12 | GameEngine constructed and Initialize(...) | EngineHost.cpp:441-451 |

### 4.3 GameEngine::Initialize - window, renderer, managed runtime

| # | Step | Evidence |
|---|---|---|
| 1 | frame clock reset; fixed delta from config | Engine.cpp:290-294 |
| 2 | four arithmetic startup self-tests: shadow matrices, bindless capacities, directional light, window events | Engine.cpp:302-373 |
| 3 | PhysicsWorld::Get() policy report (lazy construction here) | Engine.cpp:375-378 |
| 4 | WindowHost + native window creation | Engine.cpp:386-395 |
| 5 | publish title/size to Application and Viewport | Engine.cpp:400-406 |
| 6 | InputManager cursor-window handle, cursor policy, raw-input capability | Engine.cpp:408-428 |
| 7 | CreateGraphicsBackend(); bindless capacity override; IGraphics::Initialize(nativeWindow) | Engine.cpp:444-479 |
| 8 | GraphicsSystem::SetActiveBackend; publish backbuffer/window extents | Engine.cpp:460-470 |
| 9 | ScriptBackend::Initialize(runtimeConfig, dotNetRoot, Assemblies[0]) | Engine.cpp:483-491 |
| 10 | Interop::Initialize() - log-only hook (ScriptBackend/Src/CSharp/Exports/Interop.cpp) | Engine.cpp:496 |
| 11 | remaining manifest assemblies loaded in order through ScriptBackend | Engine.cpp:498-504 |
| 12 | ScriptHost::CreateAllScriptInstances - one GameObject+Transform+Script component per script type | Engine.cpp:509-513 |
| 13 | CallScriptInit per instance (managed OnInit), after the whole scene exists | Engine.cpp:521-534 |
| 14 | device description logged | Engine.cpp:537-538 |

### 4.4 Managed hosting sequence

```
ScriptBackend::Initialize            ScriptBackend.cpp:51-59  (pure forward)
  -> DotnetHost::Initialize          DotnetHost.cpp:42-95
       LoadNetHostLibrary  <dotNetRoot>/host/nethost.dll       :86-100
       LoadHostFxrLibrary  nethost get_hostfxr_path(null) -> LoadLibrary hostfxr.dll  :102-137
       InitializeHostFxrRuntime  hostfxr_initialize_for_runtime_config(runtimeconfig);
                                 hostfxr_get_runtime_delegate(hdt_load_assembly_and_get_function_pointer)
                                                                 :139-165
       LoadManagedEntryPoints  one call with scripting.bootstrapTypeName /
                               bootstrapMethodName -> GetBridgeFunctionTable(table[12])
                               refuses scripting.bridgeFunctionCount < 12   :167-222
  -> per additional manifest entry:
       DotnetHost::LoadAssembly -> bridge slot 8 (utf16 path)   :225-247
         NativeBridge.LoadAssembly: LoadFromAssemblyPath into the bridge ALC,
         dedupe by full path, install one Resolving handler, run IManagedModule.OnLoad
                                                  NativeBridge.cs:168-260, 293-321
  -> ScriptHost::CreateAllScriptInstances
       first GetScriptTypeCount/Name/CreateInstance lazily discovers the single
       IGameModule across loaded assemblies and calls OnGameLoad
                                                  NativeBridge.cs:346-394, 604-626
```

There is no managed pre-init and no managed shutdown slot: the bridge table has twelve entries and none of them means "shutdown" (ScriptBackend/Public/ScriptBackend/BridgeFunctions.h:76-102). The managed runtime is closed only when the native host calls hostfxr_close at teardown (DotnetHost.cpp:290-318).

### 4.5 Explicit initialization versus lazy services

A handful of subsystems are explicitly initialized by the host: paths, config/settings, logging, Platforms, JobSystem, Profiler, plus the GameEngine-owned window/renderer/runtime. Everything else is an EngineServices singleton created on first GetService lookup, in the order the frame happens to touch it: Scene, PhysicsWorld, RenderCore, GraphicsSystem, ShaderLibrary, I18N, UILayout, UiFrame, TextSystem, ScriptHost, ScriptBackend, DotnetHost, InputManager, Time, Config, EngineSettings, OutputDeviceRegistry, plus the Application/Viewport statics (registry evidence: Core/Public/Core/EngineServices.h:79-106 and each service's Get(), for example Resource/Src/Scene/Scene.cpp:11-17, Physics/Src/PhysicsWorld.cpp:68-74, RHI/Src/Rhi/RenderCore.cpp:19-25). There is no native "Renderer::Init" step called by name, no "Physics::Init" and no world init; PhysicsWorld reads its policy from EngineSettings in its constructor (PhysicsWorld.cpp:75-86) and the Vulkan backend is created inside GameEngine::Initialize.

### 4.6 Where each startup responsibility actually lives

| Responsibility | Actual location | Notes |
|---|---|---|
| Process entry | wWinMain, LaunchEntry.cpp:34 | one source compiled twice; GPU-selection globals exported from the exe only (:24-27) |
| Environment setup | absent | no SetEnvironmentVariable call; DOTNET_ROOT is never written (see 4.7) |
| Native library load | Launch::LoadEngineHost, LaunchHost.cpp:547-578 | LoadLibrary + exactly eight GetProcAddress; incomplete table aborts |
| Library pre-init | absent | EngineHost_Create only allocates a context and copies config (EngineHost.cpp:225-272) |
| Profiler init | Profiler::Get().Initialize(), EngineHost.cpp:404 | allocates tables; no instrumentation exists |
| Thread pool init | JobSystem::Initialize, EngineHost.cpp:393 | worker count = jobs.workerCount, 0 = hardware-1 |
| Dedicated work thread | absent | only the job worker pool exists |
| Input init | wiring only: cursor handle/policy/raw-input capability pushed into InputManager | Engine.cpp:408-428; input state itself is a lazy service |
| Render init | CreateGraphicsBackend + Initialize inside GameEngine::Initialize | Engine.cpp:444-479; no pre-init phase |
| Physics init | absent | lazy PhysicsWorld on first Get(); policy from engine.yaml |
| Managed runtime init | ScriptBackend/DotnetHost after renderer init | Engine.cpp:483-491; DotnetHost.cpp:42-95 |
| Managed assembly list | manifest entries 1..n through bridge slot 8 | LaunchHost.cpp:676-689; Engine.cpp:498-504 |
| Game/module init | lazy IGameModule.OnGameLoad on the first script-type query, then OnInit per instance | NativeBridge.cs:346-394; Engine.cpp:521-534 |
| Main loop | the launcher's while (EngineHost_Tick) | LaunchHost.cpp:697-702 |
| Exit request | window-close event, Application::RequestExit flag, frame budget | WindowHost.cpp:119-122; NativeExport.cpp:355-358 -> Core/Src/Application.cpp:106-109; Engine.cpp:558-563 |
| Shutdown | EngineHost_Shutdown then EngineHost_Destroy | EngineHost.cpp:468-539 |

### 4.7 Startup contract facts that contradict documentation

- **DOTNET_ROOT is never set.** The only setter, PlatformMisc::SetEnvironmentVariableValue, has no call sites (Platforms/Src/PlatformMisc.cpp:65-71). hostfxr is located solely by nethost's get_hostfxr_path with null parameters after nethost itself was loaded from the configured .NET root (DotnetHost.cpp:115-117). The comments at DotnetHost.cpp:115 and Engine.cpp:380-383 claim a host platform file owns this and name Launch/Windows/LaunchPlatformWindows.cpp, a file that does not exist. The shipped-runtime property therefore relies on nethost's probing, not on engine code.
- **launch.yaml is never loaded.** Its file name is a required VspPaths member and there is a named-path accessor (VspPaths.cpp:215, 403), and the file is staged (StageRuntime.ps1:283-317), but no native or managed code reads it. Window/frame-budget/automation values come only from the command line and engine.yaml / typed settings.
- **The header-documented init order is not the code's order.** EngineHost.h:114-118 documents Core -> Platforms -> Jobs -> Event -> Profiler -> RHI -> Resource -> World -> Physics -> Render -> ScriptBackend -> Interop -> managed. In code, the Event and Resource phases are single log lines (EngineHost.cpp:400-401, 408-412), RHI/World/Physics/Render have no init call at all (lazy services; Vulkan creation happens later inside GameEngine::Initialize), and the aggregate covers steps 11-14 above. No code path "starts" a world, a renderer or a physics world by name.
- There is no RequestAppExit/AppExit pair and no exit-reason contract. Application::RequestExit clears a static bool (Application.cpp:106-109); GameEngine::RequestExit exists but has no caller.
- EngineHostConfig::structSize is written by the only consumer (LaunchHost.cpp:636) and never read by EngineHost_Create (225-272), and logDirectoryUtf8 is read by the host (EngineHost.cpp:249) but never set by the consumer.

## 5. Frame architecture

### 5.1 TickFrame order

EngineHost_Tick forwards directly to GameEngine::TickFrame (EngineHost.cpp:458-466). The frame body is single-threaded and strictly ordered:

```
GameEngine::TickFrame                                              Engine.cpp:544
 1. Profiler::Get().BeginFrame(); JobSystem::Get().PumpMainThread()        :555-556
 2. frame-budget check: return false when maxFrameCount reached           :558-563
 3. BeginFrame: RenderCore::BeginFrame + InputManager::BeginInputFrame    :568 (impl :79-93)
 4. WindowHost::Update: PeekMessage/Translate/Dispatch loop               :569
 5. return false when the window closed                                   :571-574
 6. UpdateScripts: Time::AdvanceFrame(TickFrameTimer());
    ScriptHost::UpdateAllScripts (OnStart once, then OnUpdate)             :580 (impl :138-152)
 7. UpdatePhysics: if autoSimulation, AccumulateFrameTime(frameDelta);
    while (TryConsumeFixedStep()) { Time::AdvanceFixedStep(dt);
                                    ScriptHost::UpdateAllScriptsPhysics(dt) } :581 (impl :171-196)
 8. RunRenderFrame: ScriptHost::CallRenderFrame -> RenderFrameDriver.RenderFrame
    -> RenderPipelineManager.Render (records via VspRhi_*; closes with
    VspRhi_EndFrame)                                                       :582 (impl :203-206)
 9. synthetic key/mouse/resize schedule posted as real window messages     :587-673
10. IGraphics::RenderFrame: fence wait, acquire, record, submit, present   :676
11. UpdateScriptsLate: OnLateUpdate per instance                           :685
12. scheduled framebuffer captures                                         :688-722
13. polled resize: publish Application/Viewport, IGraphics::OnWindowResize  :725-746
14. EndFrame: InputManager::EndInputFrame                                  :751
15. ++frameCount; Profiler::EndFrame                                       :752-753
16. return IsRunning()                                                     :755
```

The profiler opens the frame and the job system's main-thread queue is drained immediately, although the comment next to it describes draining after scripts (Engine.cpp:551-556); the code is the authority and the queue is pumped at the start of the frame.

### 5.2 Timing and fixed-step semantics

- Frame time is measured by the host (HighResolutionTimer) and interpreted by Core's Time service: Time::AdvanceFrame applies fixed-step override, time scale, a NaN/negative guard and a stall clamp (Core/Src/Time.cpp; engine.yaml time.maximumDeltaSeconds). Acceptance runs can pin a fixed frame delta from the command line.
- Physics time is separate. PhysicsWorld accumulates the frame delta, clamped to physics.maximumStepSeconds (0.05), and runs 0..N whole steps of physics.fixedStepSeconds (0.0166666667), at most maxSubstepsPerFrame (8); excess debt is dropped with a warning and a dropped-step counter (Physics/Src/PhysicsWorld.cpp:155-201; engine.yaml). A zero fixed step means one step per frame.
- Time::AdvanceFixedStep advances a separate simulation clock once per consumed step, so scripts that integrate in OnPhysicsUpdate see the fixed delta, not the frame delta (Engine.cpp:184-195).
- OnStart is dispatched exactly once, immediately before an instance's first OnUpdate, never during initialization; OnInit is dispatched once during initialization after every instance exists (ScriptHost.cpp:208-255; Engine.cpp:515-534).
- OnLateUpdate runs after presentation, so it observes the frame the player saw.
- Ordering rationale: scripts run before physics so a velocity/force set this frame feeds this frame's steps; rendering runs after the steps so the frame draws where the bodies ended up; OnLateUpdate runs after present.

### 5.3 Exit conditions

TickFrame returns false in three places: before the frame opens when the frame budget is exhausted, when the window reports not running (close event), and after the frame when IsRunning() is false. IsRunning() reads the window host's run flag and Application's exit flag; a managed module can request exit only through VspApplication_RequestExit. There is no exit reason, no pre-exit hook, and no native shutdown initiated from the frame; the launcher observes the false return and calls Shutdown/Destroy.

## 6. Threading and concurrency model

**One frame thread owns every engine service.** wWinMain, the manifest parse, EngineHost_Initialize, every TickFrame and the whole teardown run on the same thread. EngineServices records the creating thread id per service and logs one error per service when it is looked up from another thread; it offers no synchronization because the contract is that services are frame-thread objects (Core/Public/Core/EngineServices.h:17-40, 69-74; Core/Src/EngineServices.cpp:62-130).

**Job system.** The only thread creation in the whole native runtime is Core/Src/Jobs.cpp:59,245: a fixed pool of std::thread workers plus a main-thread queue. Worker count is jobs.workerCount with 0 meaning hardware_concurrency-1 (Jobs.cpp:218-236). The queue mutex/condition variables are the only concurrency primitives in Core services besides the profiler's zone lock. The pool has no production clients: repository-wide call sites are Initialize (EngineHost.cpp:393), Shutdown (EngineHost.cpp:511), PumpMainThread (Engine.cpp:556) and GetWorkerCount; Submit/SubmitMainThread/WaitForAll are never called, so N workers are created and parked for every run.

**No render thread, no physics thread, no managed threads.** std::thread appears only in Jobs.cpp; no graphics, physics or UI module creates a thread or hands work to one. Managed code creates no threads and uses no async (no Thread/Task/Parallel/await under the managed tree). Rendering is record-then-present on the frame thread, physics is a sequential call, and every managed callback enters from the native frame.

**GPU synchronization.** One graphics queue. Per frame in flight there is one command buffer, one fence and one image-available semaphore (plus per-swapchain-image render-finished semaphores). The fence is waited at the top of RenderFrame and reset immediately before submit. Texture upload, static buffer updates, framebuffer readbacks/captures, resource destruction and swapchain recreation each drain the device with vkDeviceWaitIdle or vkQueueWaitIdle; there is no deferred-delete queue and no per-resource fence tracking (RHI/Src/Vulkan/VulkanRenderer.cpp:1675-1810, 530-535, 666-737, 2330-2464; VulkanDevice.cpp; VulkanSwapChain.cpp:57-79). Barriers are implicit: attachment transitions come from render-pass declarations, with explicit transitions only in the three one-time helpers (texture upload, render-target readback, framebuffer capture).

**One global, unsynchronized command list.** RenderCore is a process singleton holding a single ArrayList of recorded commands and the frame state; BeginFrame/EndFrame, recording, and the observer counters are plain unsynchronized methods. Past k_nMaxRecordedCommandCount (4096) commands are dropped with one warning; IsFrameValid is the only integrity check. The managed pipeline records into it while the frame is open and the backend plays it back after (RHI/Public/RHI/RenderCore.h:27-284; RHI/Src/Rhi/RenderCore.cpp:19-25, 155-175; RHI/Public/RHI/RhiTypes.h:36-61).

**Thread-affinity assumptions in managed code.** Managed facades use static scratch buffers and are non-reentrant: EngineConfiguration.stringBuffer, I18N locale/text buffers, and per-facade float/byte arrays (Engine.Managed/EngineConfiguration.cs:76-79; I18N.cs:128-129; Transform.cs:28-29). Nothing asserts frame-thread affinity, so a second thread calling a config or localisation accessor would interleave into shared buffers.

## 7. Native <-> managed boundary

### 7.1 The two directions

```
 NATIVE (Engine.Native.dll)                                    MANAGED (one AssemblyLoadContext)
 -----------------------                                    ----------------------------------
 Launch_*.exe --(EngineMain)--> Engine.Native.dll
 EngineHost_LoadAssembly --hostfxr--> manifest[0] = bootstrap assembly
                              <------ GetBridgeFunctionTable(void* table[12])
 ScriptBackend::LoadAssembly --slot 8------> ALC.LoadFromAssemblyPath(manifest[1..n])
                                              (IManagedModule.OnLoad per assembly)
 ScriptHost instance table --slots 0..6,10,11--> NativeBridge script dispatch
 CallRenderFrame (slot 7) ------> RenderFrameDriver.RenderFrame
 ReleaseRenderPipeline (slot 9) -> RenderPipelineManager.ReleaseActivePipeline
 472 Vsp*_* C exports <---- [DllImport("EngineHost")] x472 across 23 managed files
```

### 7.2 Native -> managed: the 12-slot bridge

The native side resolves exactly one managed function (the bootstrap method named by engine.yaml scripting.bootstrapTypeName / bootstrapMethodName) with UNMANAGEDCALLERSONLY_METHOD and calls it once with a 12-pointer table. The slot order is the contract and is duplicated in three places - the managed writer (Engine.Managed/NativeBridge.cs:133-152), the native reader (DotnetHost.cpp:194-215) and the native struct (BridgeFunctions.h:76-102):

| Slot | Entry point | Slot | Entry point |
|---|---|---|---|
| 0 | CreateInstance | 6 | DestroyInstance |
| 1 | GetScriptTypeCount | 7 | CallRenderFrame |
| 2 | GetScriptTypeName | 8 | LoadAssembly |
| 3 | CallOnInit | 9 | ReleaseRenderPipeline |
| 4 | CallOnStart | 10 | CallOnLateUpdate |
| 5 | CallOnUpdate | 11 | CallOnPhysicsUpdate |

The native side sizes the table from scripting.bridgeFunctionCount (12 in engine.yaml) and refuses fewer than 12; it verifies all twelve pointers are non-null (DotnetHost.cpp:167-222; BridgeFunctions.h:92-101). There is no slot-count negotiation, no version field and no shutdown slot. All entry points are [UnmanagedCallersOnly] statics; strings here are UTF-16 (assembly paths, script type names), and type names cross into fixed buffers (ScriptBackend.cpp:115-117).

### 7.3 Managed -> native: Vsp* exports, 23 DllImport files

Engine.Native.dll exports exactly two symbol families:

1. **launcher entry point** - `EngineMain` (UTF-8 command-line arguments), declared in `EngineRuntime.h`. `EngineMain` drives the internal `GameEngine` class, which owns the lifecycle (`Create`, `LoadAssembly`, `Initialize`, `Tick`, `RequestExit`, `SimulateFatalError`, `Shutdown`, `Destroy`); none of those methods is exported.
2. **472 Vsp*_* C functions** across 16 export translation units in ScriptBackend/Src/CSharp/Exports, each defined with CSHARP_EXPORT = extern "C" __declspec(dllexport). Nothing inside the DLL references most of them, so ScriptBackend.lib is linked with /WHOLEARCHIVE (Engine.Native.vcxproj AdditionalOptions). RUNTIME_API is an empty macro, so no other family is exported.

| Export TU | Count | Domain prefixes | Export TU | Count | Domain prefixes |
|---|---|---|---|---|---|
| PhysicsExport.cpp | 68 | VspRigidbody, VspCollider, VspPhysics | RhiExport.cpp | 51 | VspRhi |
| NativeExport.cpp | 47 | VspInput, VspTime, VspPlatform, VspLog, VspApplication | MeshExport.cpp | 47 | VspMesh, VspMeshFilter, VspMeshRenderer |
| AssetExport.cpp | 43 | VspShaderAsset, VspShaderLibrary, VspMaterial | SceneExport.cpp | 41 | VspScene, VspGameObject, VspComponent, VspTransform |
| MathExport.cpp | 37 | VspMath | CameraExport.cpp | 36 | VspCamera |
| UiExport.cpp | 31 | VspUI, VspLayout | DirectionalLightExport.cpp | 21 | VspDirectionalLight |
| I18NExport.cpp | 17 | VspI18N | TextExport.cpp | 13 | VspText |
| ResourceExport.cpp | 8 | VspResource | ConfigExport.cpp | 7 | VspConfig |
| ProfilerExport.cpp | 3 | VspProfiler | PathsExport.cpp | 2 | VspPaths |

The consumer side is not funnelled: 23 managed files declare [DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)] entries - 437 declarations in total - spread across Impl/*.cs plus facades (MeshApi, MeshFilterApi, NativeMathApi, I18NApi, UiNativeApi, ProfilerNative, TextApi), and all of them bind through the ONE library constant NativeLibrary.Name = "Engine.Native". There is no SetDllImportResolver and no generated binding; a native rename is a run-time failure, not a build error. The 437 exports and 437 declarations are name-for-name aligned and are checked by AutoTest's `build.interop-surface` (`vsp_interop_surface_assert`), whose native scan root is Engine/Source/Runtime/ScriptBackend and whose managed roots include Runtime/Managed, Programs, Editor, Tests and Assembly.

### 7.4 Data conventions across the C ABI

- **Handles, not pointers.** Scene objects are 32-bit handles packing kind (4 bits), generation (8 bits) and a 1-based slot index (20 bits); 0 is invalid (Resource/Public/Resource/Scene/Object.h:26-61). UI layout handles are 64-bit slot+generation. RHI resources are 1-based indices without a generation. Managed script instances cross as IntPtr GCHandles.
- **Strings in:** UTF-8 NUL-terminated, owned by the caller, read only for the call ([MarshalAs(UnmanagedType.LPUTF8Str)]). Bridge-side strings are UTF-16. Localisation output is UTF-16 into char[].
- **Strings out:** caller-provided buffer plus capacity; the native side NUL-terminates and returns the byte count without the terminator.
- **Bulk data:** caller-sized arrays (float[], uint[], byte[]) with [In]/[Out]; only native-allocated POD structs (UI draw list/events, push constants) cross by pointer.
- **Failure:** 0 / false / invalid handle plus a log line at the failure site; no exceptions and no error structs. Managed code never throws into native code, although six lifecycle callbacks are not wrapped and a script exception would unwind an [UnmanagedCallersOnly] frame.
- **Calling convention:** cdecl declared on every managed declaration; on x64 Windows it is the platform convention, and the native exports are plain undecorated __cdecl.

### 7.5 Assembly load context model

hostfxr loads the bootstrap assembly (manifest entry 0) and that single load owns the AssemblyLoadContext used for everything else. Each remaining manifest assembly is loaded by full path into the same ALC through bridge slot 8, so type identity is shared and a module's IManagedModule.OnLoad runs immediately after its load (NativeBridge.cs:168-260). Duplicate full paths are treated as success and are not loaded twice; loading a new assembly invalidates the cached script-type list; one Resolving handler resolves simple-name dependencies from the executable directory (NativeBridge.cs:208-260, 293-321). There is no unload path: assemblies, static state and the discovered game module live for the process, and the ALC dies with hostfxr_close at shutdown.

### 7.6 Extension points

| Contract | Implemented by | Discovered how |
|---|---|---|
| IGameModule.OnGameLoad/OnGameUnload | Assembly.Game, VspEditor.EditorGameModule | first concrete type across loaded assemblies, lazily on the first script-type query (NativeBridge.cs:346-394) |
| IManagedModule.OnLoad | VspEngine.UI.UiManagedModule | every concrete type of each assembly at load (NativeBridge.cs:239-260) |
| ScriptBehaviour hooks OnInit/OnStart/OnUpdate/OnLateUpdate/OnPhysicsUpdate/OnDestroy | game and editor scripts | every concrete subclass, cached per loaded-assembly set (NativeBridge.cs:604-626) |
| IEditorPanel | ProfilerPanel | assembly name Engine.Managed.Profiler probed from the executable directory, first implementing type (EditorApplication.cs:554-619) |
| UiFrameBridge.RenderFrame/Release | Engine.Managed.UI | static delegates installed by the UI module and invoked by the render pipeline (UiFrameBridge.cs:24-41; UiManagedModule.cs:23) |
| ISceneAssetCodec | SceneAssetCodec | static assignment by the editor (SceneSerializer.cs:34-37) |
| SelfTestRegistry suites | VspTests.dll | reflection over VspTests.RegisteredSelfTests.RegisterAll, editor runs only (SelfTestRegistry.cs:91-170) |

## 8. Subsystem specifications

### 8.1 Core (Engine/Source/Runtime/Core, 16,336 lines)

- **Service registry.** EngineServices::GetService<T>(name) uses a per-type function-local static entry, a mutex-protected table, an owner-thread id and a creation/destruction callback pair. Entries are keyed by type instantiation, never by the diagnostic name; there is no lookup-by-name, no removal, no entry free, and a lookup after ShutdownAll silently constructs a fresh service while HasShutDown stays true (Core/Public/Core/EngineServices.h:69-145; Core/Src/EngineServices.cpp:24-37, 62-130, 136-189). ShutdownAll destroys services in reverse creation order.
- **Configuration/YAML.** Config is a dotted-key facade over parsed YamlValue trees with array index syntax; YamlReader is an indentation-driven recursive-descent parser with line-numbered errors and depth/node limits; YamlWriter is block-style with insertion order; JSON is a separate read-only parser with a duplicate value model (Core/Src/Config.cpp; Core/Src/Yaml/YamlReader.cpp; Core/Public/Core/Json/JsonReader.h:30-115).
- **Logging.** Log formats one line with level, elapsed ms, tag and message, keeps a bounded history, fans out to registered LogBackend objects, auto-installs a debugger backend, and emits a full crash report on a Fatal entry. Output devices: Debug (OutputDebugStringA), Console (stdout), File (append), Memory (bounded, save-on-demand) (Core/Src/Logging/Log.cpp; Core/Src/Output/OutputDevice.cpp).
- **Events and input.** Event types/categories and a type-keyed EventDispatcher exist, but there is no event system object and no global dispatch; WindowHost is the only subscriber. InputManager holds fixed 256-key / 8-button down/pressed/released state, mouse delta/wheel, a typed-character ring, cursor modes, scripted-mouse support and raw-input capability; edges and deltas are cleared once per frame by EndInputFrame (Core/Public/Core/Events/*.h; Core/Public/Core/Input/InputManager.h:36-269).
- **Jobs.** Fixed worker pool + main-thread queue + observer counters; no production submitter (section 6).
- **Profiler.** 64 named zones max, per-frame accumulators published as a POD ProfilerFrameSnapshot, 64-deep thread-local zone stack, snapshot copied under a lock. No production instrumentation call sites exist: the only calls are BeginFrame/EndFrame from the frame body (Core/Public/Core/Profiler.h:40-199; Core/Src/Profiler.cpp).
- **Time.** Frame clock with fixed-step override/time scale/stall clamp, smoothed FPS, separate fixed clock advanced per physics step; policy read from EngineSettings in the constructor (Core/Src/Time.cpp).
- **Math, strings, containers.** Value-type math with column-major Matrix4x4 and Vulkan clip conventions, SSE2 4-lane kernels with scalar fallback; UTF-8 String over an ArrayList<char>; a home-grown brace formatter (no std::format); ArrayList with a per-instance Allocator (section 11.3); empty ScopedPtr/RefPtr stubs (Core/Public/Core/Templates/Memory.h).
- **Platform facade and diagnostics.** PlatformMisc declares all OS services as statics and is implemented by Platforms; NativeApi wraps LoadLibrary/GetProcAddress; ErrorHandling defines ProcessFailedExit and the return-empty macros.

### 8.2 Platforms (5 files, 1,999 lines)

Platforms::Register installs a WindowsWindow factory into Core's Window abstraction (Platforms/Src/Platforms.cpp:19-40; Core/Src/Window.cpp:12-35). WindowsWindow creates the class/window with three display modes (windowed, borderless, exclusive fullscreen with fallback), switches modes at run time while saving/restoring WINDOWPLACEMENT and the desktop display mode, coalesces drag-resize into one settled size on WM_EXITSIZEMOVE, and routes WM_SIZE/WM_MOVE/WM_SETFOCUS/WM_KILLFOCUS/WM_MOUSEx/WM_MOUSEWHEEL/WM_KEYx/WM_CHAR/WM_INPUT into the single event callback (Platforms/Src/Windows/WindowsWindow.cpp:72-965). PlatformMisc.cpp implements the entire Win32 facade: timers, window focus queries, cursor confinement/recentring, window message posting, raw input registration (mouse and keyboard, though the handler consumes only relative mouse deltas), DLL/environment primitives and process termination. Registration of raw keyboard is dead capability: non-mouse raw events are dropped and modifier sides are resolved from scan codes.

### 8.3 Scene (Resource/Public/Resource/Scene, 31 files, 6,376 lines)

The scene (owned by Resource since the restructure) is a passive data model. Scene is a lazily created service owning nine append-only ArrayList tables - GameObjects, Transforms, Components, Meshes, Shaders, Materials, Cameras, Rigidbodies, Colliders - plus the main-camera and main-directional-light selections (Resource/Public/Resource/Scene/Scene.h:258-267). Every object derives from NativeObject and is addressed by the 32-bit handle described in 7.4; slot recycling ages the generation, so a stale handle fails exact-equality resolution (Resource/Src/Scene/Scene.cpp:24-81). There is no reference counting: destroying an object makes every holder's handle stale, and GameObject destruction cascades to its components, transform, camera selection and physics objects (Scene.cpp:141-184).

Components are one heterogeneous table with a four-value closed kind enum (Script, MeshFilter, MeshRenderer, DirectionalLight) and a payload union; cameras, rigidbodies and colliders are separate top-level object kinds rather than components (Resource/Public/Resource/Scene/Component.h:13-20, 33-108; Object.h:41-53). Transform stores local TRS floats with Euler rotation, computes the world matrix lazily by walking parents, refuses cycles at 1024 ancestors and marks children dirty recursively; dirty flags are consumed only by interop, never by a native system (Resource/Src/Scene/Transform.cpp:108-236, 401-446). Camera supports Orthographic/Perspective/Physical with Vulkan-convention projection (Y flipped, depth 0..1) and resolves aspect from Core's published backbuffer, never from a render module header (Resource/Src/Scene/Camera.cpp:142-260). DirectionalLight stores a component payload whose world direction is the owner's forward when transform-driven; the first light created becomes main (Resource/Src/Scene/DirectionalLight.cpp:103-134; Scene.cpp:293-312). Mesh/Material/Shader carry geometry, property values, keyword groups and per-stage SPIR-V plus reflection bindings; ShaderContainer reads the .vsfo container with bounds checks. There is no native scene serialization, no Scene::Update, and no native system scheduling.

### 8.4 Physics (6 files, 2,715 lines)

PhysicsWorld is a lazily created service configured entirely from engine.yaml's physics section (PhysicsWorld.cpp:68-86). A step is one sequential function: reset step caches, clamp dt, GatherBodies (live rigidbodies + owner transforms into step-local BodyState), IntegrateBodies (forces, gravity, drag, semi-implicit Euler, write local transform back), GatherColliders (world box/sphere/bounds and transformed mesh triangles), FindContacts (all-pairs broadphase with AABB pre-test, then shape-pair narrowphase), ResolveContacts (N sequential-impulse passes with friction/restitution, then one positional-correction pass), FinishBodies (sleeping/grounded state written back to the rigidbody) (Physics/Src/PhysicsWorld.cpp:104-128, 241-608, 756-800). Limits: 16,384 pairs and 4,096 contacts, silently truncated; mesh/mesh pairs are skipped; contacts never change angular velocity and the contact point is unused; collisions have no callbacks, triggers or layer masks; one Raycast query and one ignored-object parameter exist. Fixed-step accumulation and dropped-step accounting are in PhysicsWorld.cpp:155-201. The former standalone SoftBody and ParticleSystem systems are gone: their solvers, exports and managed wrappers were removed as dead surface, so this module is the fixed-step rigid-body solver described above.

### 8.5 Resource (41 files, 10,753 lines, scene included)

VspPaths is the process path service: it reads VspPaths.yaml (explicit --paths, then next to the executable, then Config/VspPaths.yaml in up to six ancestors), requires every named member, resolves relative values against the executable directory first and the discovered engine root second, and exposes a fixed named-path dispatch (Resource/Src/VspPaths.cpp:54-131, 190-259, 363-430). ShaderLibrary resolves <shaderDirectory><name>.vsfo from configuration, loads synchronously, creates a Scene Shader, applies metadata, copies SPIR-V/reflection and validates every resource against the RHI binding contract (set 0 fixed bindings + user-block pool, set 1 bindless array), caching name->handle (Resource/Src/ShaderLibrary.cpp:229-484; RHI/Public/RHI/ShaderBindings.h:69-242). There is no unload and no refcount. I18N is an ICU-backed locale catalog service (current locale then fallback then the key); Resource is a stateless root-relative file/YAML facade over FileSystem and the YAML parser.

### 8.6 RHI and Renderer (RHI 31 files / 10,855 lines; Renderer 22 files / 6,121 lines)

- **RHI.** IGraphics is a pure-virtual backend interface for lifetime, buffers, shaders, textures, offscreen targets, pipelines, backbuffer and capture; handles are 1-based uint32 with 0 invalid (RHI/Public/RHI/IGraphics.h:23-141; RhiTypes.h:21-28). RenderCore is the process-wide frame command list plus frame state (clear colour, camera matrices, light direction/colour, shadow distance/map) with configured ceilings (maxRecordedCommands 4096, maxDrawConstantBufferCount, maxPipelineBuilderCount 16, maxRenderTargetViewCount 8) (RenderCore.h:43-213; RhiTypes.h:36-61). ShaderBindings defines the two-set descriptor contract shared with the offline compiler: set 0 fixed blocks by name/binding plus eight user-block slots, set 1 a variable-count bindless sampled-image array; 256-byte uniform ranges, no push constants (ShaderBindings.h:69-285). GpuAllocator.h declares the block allocator interface.
- **Renderer.** GraphicsSystem holds the active IGraphics pointer, validates/forwards every resource call and owns pipeline-state builders; it never records frames. MeshFilter/MeshRenderer are views over Resource component kinds. UIRenderer converts a UI DrawList into vertices/commands and is never instantiated anywhere.
- **Vulkan (private under RHI/Internal/RHI/Vulkan).** VulkanRenderer implements IGraphics and owns all Vulkan objects: instance/device/surface, swapchain with its own colour+depth render pass and one depth image per swapchain image, per-frame-in-flight resources and descriptor sets, pipeline and render-target tables, GPU allocator, capture. Each frame it applies a pending resize (returning without drawing if it rebuilt), waits the in-flight fence, acquires, writes camera/frame/lighting/shadow blocks and draw/material constants, records a command buffer by translating RenderCore's POD command list, resets the fence, submits and presents (RHI/Src/Vulkan/VulkanRenderer.cpp:1675-1810, 1271-1497). Bindless set 1 uses one shared sampler and a partially-bound variable-count array; pipelines are built for the window render pass when viewCount is 1 and for per-view-count offscreen passes otherwise, with pass compatibility enforced by convention rather than by the API. Resize is deferred to the next frame; out-of-date acquire/present recreates and skips the frame; minimized windows draw nothing. Present mode prefers MAILBOX then FIFO, format prefers B8G8R8A8_UNORM/SRGB_NONLINEAR, and the engine refuses a surface with more than eight images.

### 8.7 UI (inside Renderer, 14 files, 4,098 lines)

The native module implements two paradigms merged once per frame: a retained widget tree (Panel/Label/Image/Button, vertical/horizontal/overlay, Auto/Fixed/Percent sizing, measure/arrange/hit-test/paint) and an immediate-mode command buffer, plus a DrawList with a UTF-8 text pool, a UiFrame that routes pointer samples into hover/pressed/click events, a FreeType-backed Font with a shelf-packed RGBA8 coverage atlas and legacy kern metrics only, and a TextSystem that hands out 1-based font handles (Renderer/Public/Renderer/UI/*.h; Renderer/Src/UI/Font.cpp:237-311, 662-766; Renderer/Src/UI/TextSystem.cpp:141-260). There is no OpenType shaping and no bidi; the vendored HarfBuzz tree is linked by no project. Configuration comes from ui-native.yaml (metrics, capacities, atlas size) and ui.yaml is read by managed code for theme and renderer settings.

**Native UI is dead at run time.** The retained tree, UiFrame, DrawList and UIRenderer are exposed through the VspLayout_*/VspUI_* C ABI (32 exports in UiExport.cpp) and wrapped on the managed side (UiNativeBridge.cs, UiNativeApi.cs), but nothing calls the wrappers and UIRenderer is never constructed. Live UI is Engine.Managed.UI: UiManagedModule installs UiFrameBridge delegates; RenderPipelineManager invokes them inside the engine's open render pass after the game's passes; UiSystem.Update runs canvases and UiRenderer builds a draw list, uploads one dynamic vertex/index buffer and records one draw per texture run (UiRenderer.cs:299-362; RenderPipelineManager.cs:210,240). Font shaping/rasterisation stay native and reach managed code through the VspText_* family.

### 8.8 Managed layer (173 files, 39,819 lines)

- **View wrappers.** Every native scene object has a C# class storing only a handle (Object/GameObject/Transform/Component/ScriptBehaviour and the Mesh/Shader/Material/Renderer/Camera/Light/Physics wrappers). IsValid means "this wrapper was not destroyed", not "the native object lives"; there is no IDisposable and no finalizer, so release is explicit and partial. Physics wrappers live in Engine.Managed; there is no Engine.Managed.Physics assembly.
- **Binding layer.** 12 Impl/*.cs files own the per-feature P/Invoke surface; NativeBridge.cs (652 lines) is the single native->managed entry table, ALC loader and script dispatcher; EngineConfiguration reads dotted keys through VspConfig_* rather than parsing YAML; NativeMath mirrors native math through 37 declarations used at four call sites.
- **Rendering.** RenderPipelineManager frames each engine frame (gather draw items, resolve the scene's main light, run offscreen self-tests and prepasses, record through CommandBuffer -> VspRhi_*), RenderGraph/BuiltinRenderPipeline/shadows/effects are all in managed code, and Submit() is VspRhi_EndFrame(). Recording is immediate on the frame thread.
- **Serialization.** SceneSerializer captures live objects into records and writes JSON (version 1); the .assets/.sceneasset YAML codec (ISceneAssetCodec) writes components and parent record indices; .meta sidecars carry GUID/type/importer versions. The JSON path is lossy: it writes the live parent handle and no components, and the parser drops localToWorld.
- **Editor and tools.** Editor.dll is an IGameModule that opens a process-global single-instance editor with three hard-coded windows, an IMGUI overlay, plugin loading by assembly name, play mode implemented as a time-scale setting, and a shader rebuild trigger based on a scene signature. Engine.BuildTool is a five-stage pipeline (import, compile, stage, shaders, pack) whose Run() has no production caller; VspBuildTool.exe dispatches individual stages. VspTests holds eleven registered suites, loaded and run only by the editor.

## 9. Configuration and data architecture

### 9.1 Documents and who reads them

| Document | Role | Read by | Failure mode |
|---|---|---|---|
| Config/VspPaths.yaml | bootstrap of every path/extension/probe list; required members | VspPaths::Initialize (Resource/Src/VspPaths.cpp:190-259) | run refused |
| Resource/engine.yaml | typed native settings: window, graphics, physics, camera, time, jobs, logging, scripting, render clear/shadow, automation | Config + EngineSettings in EngineHost_Initialize | run refused on any missing key |
| Resource/render.yaml | RHI/render policy: command and block limits, pipeline builders, allocator block sizes, swapchain image count, device preference, UI geometry limits, shadow fallback | RenderCore/GraphicsSystem/UIRenderer/VulkanSwapChain/VulkanDevice constructors | partial: some paths log and continue |
| Resource/ui-native.yaml | native UI metrics/capacities/font atlas | UILayout/DrawList/Font/TextSystem via NativeUiSettings | capacities can collapse to zero |
| Resource/ui.yaml | managed UI theme, text, widgets, renderer shader name/max quads, layout extension | Engine.Managed.UI via EngineConfiguration/VspConfig_* | zero/empty values |
| Resource/editor.yaml | editor colours, metrics, strings, project/tools keys | Editor.dll | zero/empty values |
| Resource/profiler.yaml | profiler panel rectangle/labels | Engine.Managed.Profiler plugin | zero/empty values |
| Resource/render.managed.yaml | managed pipeline shader names | managed render pipeline | zero/empty values |
| Resource/launch.yaml | one run's window/frame-budget/automation | nothing (staged, never loaded) | none |
| Launch/Manifests/*.manifest | ordered managed assembly list | Launch shell parser | run refused |
| Launch/Config/Launch.runtimeconfig.json | hostfxr runtime config (net10.0, Microsoft.NETCore.App 10.0.10) | hostfxr | managed start fails |
| hlslcc.yaml | DXC/Vulkan SDK/builtin include roots for the offline compiler | HLSLCC | shader build fails |
| Assembly/Project/Config.yaml | project descriptor (name/version/gameAssembly/defaultScene/paths/build/packaging) | Editor.ProjectFile and Engine.BuildTool.ProjectDescriptor, with divergent models | per-reader defaults |

### 9.2 The VspPaths bootstrap contract

VspPaths.yaml is the only hard-coded file name in the engine, because it must be found before any configuration exists. Search order: an explicit --paths argument, then next to the executable, then Config/VspPaths.yaml in successive ancestors. Every member read by ReadConfiguration is required; a missing key is fatal and EngineHost refuses to run (EngineHost.cpp:332-340). Resolution rule: a relative value is tried against the executable directory first, then against a discovered engine root (the nearest ancestor containing both Engine/ and Assembly/); relative font paths are the only candidates allowed to escape the executable directory. The file name and search depth are compile-time constants and the named-path dispatch is a hand-written if-chain, so adding a path means editing the header, the reader and the dispatch together.

### 9.3 Native versus managed configuration paths

Native code reads documents through Core's Config (typed keys, cached parsed files) and EngineSettings (a typed view with per-key require() gates over roughly 81 keys in 83 checks, all of which must exist). Managed code never parses engine.yaml: it calls VspConfig_LoadFile/GetString/GetFloat/GetInt/GetBool/Has with dotted keys, and emulates arrays/colours/vectors as indexed scalar reads (Engine.Managed/EngineConfiguration.cs:86-117, 185-254). Managed-only documents (ui/editor/profiler/render.managed) are therefore loaded by the same native Config service but validated only by their consumers. A third YAML implementation exists in Engine.BuildTool (YamlSubset) for the build tool's own documents; a fourth (Engine.Managed.Serialization) serves .assets/.meta.

### 9.4 Asset and scene formats

| Format | Producer | Consumer | Notes |
|---|---|---|---|
| .vsf | author | HLSLCC | HLSL source with Properties/Shader/Pass blocks, variant pragmas, LightMode |
| .vsfo | HLSLCC | World/ShaderContainer + Resource/ShaderLibrary | 48-byte header, 324-byte index entries, data segment with SPIR-V and reflection, JSON metadata; magic 0x4F465356, version 2.1; major-only version acceptance; the format header is duplicated in Core and in HLSLCC |
| .spv / .shader.json / .reflection.json | HLSLCC | tools only | written beside the container; the runtime does not read them |
| JSON scene | SceneSerializer.ToJson | SceneSerializer.TryParseScene | version 1; writes names/flags/layer/parent handle/transforms/matrices; drops components and the parent record index |
| .assets / .sceneasset | SceneAssetCodec (ISceneAssetCodec) | same codec | YAML records with components and parent record index; also emits the live parent handle |
| .meta / .vmeta | Engine.BuildTool importer | AssetDatabase | GUID, type, importer settings with serialized versions |

### 9.5 Staged content layout

StageRuntime.ps1 stages, with a planned destination set so a re-run is idempotent: Engine/Resources/Resource -> Resource/, Locales -> Locales/, Config -> Config/, hlslcc.yaml -> run root, compiled shaders and builtin library from Engine/Intermediate/Binaries/<Cfg>_x64 -> Shaders/ and Builtin/, Assembly/Assets -> Assets/, Assembly/Assets/Resource/{Config,Locales,Ui} -> Config/Locales/Ui with project content overriding engine defaults, Assembly/Project -> Project/, and vulkan-1.dll from the vendored copy or %VULKAN_SDK% (StageRuntime.ps1:283-317). The script also removes pre-YAML JSON documents from the run directory.

## 10. Build, packaging and run-directory architecture

**Solution and project contract.** VspEngine.slnx is the only complete build description: x64 Debug/Release, 15 native project entries, 2 HLSLCC entries, 8 managed projects, and BuildDependency edges that make the launch executables depend on the managed assemblies and the game and Engine.Managed depend on HLSLCC (VspEngine.slnx:45-58, 91-95). Every native project imports MSBuild/VspEngine.props, which is the single contract for repository layout, output split, include roots, C++20/C11, UTF-8 sources, /permissive-, warning level 3, /EHsc, no PCH, UNICODE, and the Debug/Release CRT and optimization choices. Every managed project imports Managed.Build.props: net10.0, x64, nullable, latest language, no runtimeconfig, flat output into Engine/Binaries/<Cfg>/. Only VspBuildTool produces an executable among managed projects.

**Staging.** Three mechanisms coexist: the MSBuild post-build target on Engine.Native.vcxproj runs StageRuntime.ps1 (Engine.Native.vcxproj StageRunDirectory target); the Launch projects copy the manifest and Launch.runtimeconfig.json next to the executables; managed projects write directly into the run directory and the game project's post-build targets copy its content. A fourth mechanism, the managed Stager inside Engine.BuildTool, fills destinations from the flat build tree and is used only by the build tool; it can copy a project-created Config/DemoProject.yaml and skip the engine's VspPaths.yaml because the flat run tree already contains project content.

**Run directory.** A debug run directory was observed with 56 top-level files and 10 directories: the two executables, Engine.Native.dll/.map/.pdb, both manifests, Launch.runtimeconfig.json, HLSLCC.exe, VspBuildTool.exe/.dll/.runtimeconfig.json, every managed assembly and its .pdb, engine content (Config, Resource, Locales, Shaders, Builtin, Ui, Assets, Project, EditorScratch), a stale lib/ directory from a CMake-era configure, and accumulated acceptance artifacts (logs, smoke outputs, .bmp captures). The private .NET runtime is under Engine/Binaries/dotnet (runtime/10.0.10 plus license files), which is what the VspPaths candidate list points at.

**What is reproducible versus stale.** Product outputs (Engine.Native.dll, executables, managed assemblies, static libs) are reproducible from the solution; staging is script-driven. The stale parts are the CMake tree, Engine/Binaries/<Cfg>/lib (CMake output layout), EditorScratch, and the log/BMP/smoke files that acceptance runs leave in the run directory. Staged shader artifacts can also be built by VspBuildTool independently of the native build, so a run directory can pair a fresh Engine.Native.dll with older shaders.

## 11. Cross-cutting concerns

### 11.1 Ownership and lifetime rules

- **Scene objects** are owned by Scene's append-only tables; destruction ages the slot and removes the object from every selection. There is no refcount, no shared_ptr, no finalizer. Destroyed slots are recycled without re-initialising the payload, so a new object can inherit residual state (for example an inactive flag, a velocity or a collider shape) from the previous occupant.
- **Engine services** are owned by EngineServices and destroyed LIFO by ShutdownAll; the host performs an explicit reverse teardown instead of relying on static destruction: managed instances and script backend, then profiler, job system, logging backends, all services, then platform unregister (EngineHost.cpp:468-525; Engine/Source/Runtime/Engine.Native/Src/Engine.cpp:227-270).
- **GPU resources** are owned by the backend, must be destroyed before device shutdown, and are addressed by non-generation handles whose slots are recycled. Managed wrappers and game code never own native GPU objects.
- **Managed script instances** are one per concrete script type per run, created once, stored as a native id plus a strong non-pinned GCHandle; the native table is the only registry. ScriptHost::Shutdown iterates its instance list forward while DestroyScriptInstance removes the current element, so with two or more instances every other instance (and its scene GameObject, OnDestroy and GCHandle.Free) is skipped (ScriptBackend/Src/CSharp/Exports/ScriptHost.cpp:198-205, 267-274; ArrayList::RemoveAt shifts). This is a real teardown defect, not a documentation issue.
- **Frame lifetime** is validated: BeginFrame twice and EndFrame without BeginFrame are ignored with a warning (Engine.cpp:79-109); the backend falls back to a single clear pass when the command list is missing a render pass, so a broken frame cannot wedge the window.

### 11.2 Error handling style

The convention is return-code plus log at the failure site: functions return false/0/null, VSP_RETURN_EMPTY/VSP_RETURN_VOID and VSP_LOG_ERROR express it, and the whole codebase is written to not throw (although /EHsc is enabled and nothing enforces the no-throw convention). Startup failures are refused with a stderr line plus the log; the Launch shell maps every failure to exit code 1. The fatal path exists but is unreachable: ProcessFailedExit logs Fatal, saves the memory log, optionally shows a modal box and terminates the process, yet its only caller is its own overload and VSP_FATAL_ERROR has no call site. A genuine fatal error therefore cannot terminate through the documented path, and the shell's Shutdown/Destroy would be skipped if it did.

### 11.3 Memory model

There is no global operator new override and no global heap. ArrayList owns an Allocator per instance: payloads up to 1 KB come from a 13-class pool allocator, up to 64 KiB from a chained-block linear allocator, larger ones from direct allocations; every allocation carries a 16-byte header with payload size and backend id, so Free is O(1). All three mechanisms get their raw memory through the pluggable Vsp::IMemoryBackend seam (Core/Memory/MemoryBackend.h: Allocate(nSizeInBytes, nAlignment), Free, GetName). The built-in default is oneTBB's scalable allocator (tbbmalloc), implemented only by TbbMallocMemoryBackend.cpp - the only translation unit that includes tbbmalloc or calls scalable_aligned_malloc/scalable_aligned_free; no public header exposes it. Each allocator captures the active backend at construction (GetMemoryBackend()); SetMemoryBackend(IMemoryBackend*) installs a runtime override, returns the previous one and accepts nullptr to restore the built-in default, and it only affects allocators created afterwards - existing allocations stay freeable through the backend they captured, and a runtime-installed backend must outlive those allocators. A std::malloc-based PortableMemoryBackend.cpp is the portability fallback, selected with the MSBuild property VspMemoryBackend=Portable (default TbbMalloc; the portable build does not link or stage tbbmalloc and needs no allocator-front-end change). A contiguous mode serves everything from one block chain. Growth is geometric (x1.5+8) and on failure returns a never-owned static fallback element after DEBUG_BREAK. Services and large structures use new/delete, and jobs/profiler state use std::nothrow. No allocation tracking, leak reporting or profiling integration exists.

### 11.4 Configuration philosophy

Required keys are contracts: missing keys refuse the run, and the engine has no built-in path defaults. The philosophy is not absolute - a handful of in-code fallbacks remain (for example RenderCore::FrameClearColor defaults, buffer capacities and the one-step-per-frame rule when the fixed step is 0) - but they are fallbacks for values that normally come from configuration, not a second source of truth. Documents are never reloaded at run time and there is no schema file, version field or change notification; the only version fields are in .assets/.meta documents.

### 11.5 Observability

Logging is the primary observability channel: Debug/Console/File/Memory devices, a bounded history, a crash-log directory and crash-file suffix, level/tag/elapsed formatting, and a batch of startup self-test reports (shadow matrices, bindless capacities, directional light, window events) written to the log. The profiler publishes per-frame zone tables through three C exports but has no instrumentation, so published frames are empty. Engine.Native.map is generated for symbol inspection; acceptance runs depend on log lines (and on .bmp framebuffer captures for visual checks). Extension points are the cross-cutting contract of the native/managed boundary and are catalogued in section 7.6: IGameModule, IManagedModule, the ScriptBehaviour hook set, IEditorPanel, UiFrameBridge and ISceneAssetCodec. None of them requires a registration call - discovery is by reflection, by assembly name or by static delegate assignment - so load order and assembly presence are part of the contract.

### 11.6 Documented claims contradicted by the code

| Claim | Code reality |
|---|---|
| DOTNET_ROOT is set by the host before managed init (DotnetHost.cpp:115; Engine.cpp:380-383) | Never set; the only setter has no call sites; hostfxr comes from nethost probing. The referenced Launch/Windows/LaunchPlatformWindows.cpp does not exist. |
| launch.yaml describes one run and its values win over engine.yaml (launch.yaml's own header) | Never loaded by any native or managed code; only required as a VspPaths key and staged. Command-line options and engine.yaml are the only sources. |
| The native UI stack renders the interface | UIRenderer is never instantiated and VspLayout_*/VspUI_* have no live caller; the interface is drawn by Engine.Managed.UI through the RHI ABI. |
| EngineHost.h documents the init sequence Core -> ... -> RHI -> Resource -> World -> Physics -> Render -> ScriptBackend -> Interop -> managed | Event and Resource are log-only; RHI/World/Physics/Render have no init call; they are lazy services and Vulkan init happens inside GameEngine::Initialize. |
| There is a single P/Invoke exit / one managed binding file | 23 managed files each declare LibraryName = "EngineHost" and their own [DllImport] declarations (472 total); there is no resolver and no generated binding. |
 | "Sunset count figures from earlier revisions" | The current surface is 437 native CSHARP_EXPORT functions and 437 managed [DllImport] declarations across 23 files; the two sides are compared name-for-name and by parameter count by AutoTest's `build.interop-surface` (`vsp_interop_surface_assert`). |
| The CMake build stages the same tree as MSBuild (project comments) | No root CMakeLists.txt or CMake/ directory exists, vsp_add_module/vsp_add_managed_project are undefined, and Core has no CMakeLists.txt; CMake cannot configure the tracked tree. |
| Shutdown destroys every managed script instance | ScriptHost::Shutdown removes entries while iterating forward, skipping roughly every second instance (section 11.1). |

## 12. Architecture assessment

### 12.1 Strengths

- **One native image, one ABI, no cross-DLL C++ boundary.** The static-library aggregation makes the whole runtime one link unit; there is no RUNTIME_API DLL boundary to maintain, and the two executable shells reach it through eight POD functions.
- **Data-driven configuration with fail-fast validation.** Required keys are checked at startup and missing ones refuse the run, so deployment differences are visible immediately rather than at first use.
- **A genuinely backend-neutral RHI with an explicit shader contract.** IGraphics + POD command list + a 20-line Vulkan factory header keep Vulkan types out of every other module; HLSLCC and the runtime share one descriptor contract and the loader re-validates it, so a bad shader is rejected at load rather than at draw.
- **Explicit, reproducible ordering.** With the frame thread owning all state and no render thread, the frame order (scripts, fixed physics steps, managed record, native present, late update) is readable and stable, which is what the acceptance harness and the automation schedule rely on.
- **A small managed/native seam.** A twelve-slot table, one bootstrap type, manifest-driven assembly ordering and a single ALC is a comprehensible interop contract, and extension points are discovered rather than registered.
- **Built-in regression surface.** Four startup arithmetic self-tests, eleven managed suites and a uniform return-code-plus-log error convention give the project real verification hooks without external tooling.

### 12.2 Structural weaknesses

- **Dead subsystems are indistinguishable from live ones.** Native UI (4k lines + 32 exports), UIRenderer, the profiler instrumentation, the job system's submit path, soft bodies/particles in the frame, launch.yaml and the CMake build all exist and do nothing at run time; nothing marks them as retired.
- **No single owner of the frame/render boundary.** The host opens the command list, managed code records it and closes it, the backend presents it; the API neither enforces nor documents who must close it, and the fallback is a silent clear pass.
- **Teardown defects.** ScriptHost::Shutdown skips instances; the fatal path is unreachable; there is no managed shutdown slot and no AppExit contract, so exit is a boolean poll.
- **Layering is enforced by convention, not by the build.** Core cannot link without Platforms, Resource points upward at World/RHI, Render is a proxy, and Interop is a second aggregator.
- **Hand-maintained binding surface and inconsistent handle hygiene.** 472 exports and 472 managed declarations in 23 files with no generator or compile-time check; World handles carry generations, RHI handles are recycled indices without one, UI layout handles use 64-bit generations.
- **GPU synchronization is device-wide.** Every create/destroy/readback/capture drains or waits, so resource churn serializes CPU against GPU; frame-in-flight structure only reuses command buffers.
- **Duplicated configuration and state paths.** Four YAML implementations and documents read by more than one model with divergent key sets; window geometry lives in four mirrors updated at different points; no native scene serialization contract (the JSON variant is lossy, .assets is complete, neither covers lights/physics/materials).
- **Tooling and configuration are not end-to-end proven.** The build-tool pipeline has no production caller, its all command omits shaders, the CLI never builds VspBuildTool or the tests, and a missing render.yaml gives zero limits that silently disable rendering while a missing engine.yaml refuses the run.
- **Scale without parallelism.** The job system creates workers that never receive work; physics, rendering and script update are all sequential and index-based, so the architecture is currently latency-bound on one core.

### 12.3 Architectural invariants actually enforced by code

1. Exactly one thread executes the frame: every service is created and used on it, and EngineServices reports (but does not block) cross-thread access.
2. A frame is opened once and closed once; double BeginFrame or orphan EndFrame is ignored, and a frame that does not close loses its commands.
3. The manifest is the only source of managed assembly order, and its first entry is the hostfxr bootstrap; the native host names no assembly.
4. The managed bridge must supply at least twelve non-null function pointers in the fixed slot order, or the run fails.
5. Required configuration keys are contracts: a missing VspPaths/engine.yaml key refuses the run.
6. Native scene access is handle-only, and a stale handle fails exact-equality validation; no raw object pointer crosses the C ABI.
7. GPU objects never outlive the backend, and managed GPU resources are released while the backend is still alive (ReleaseRenderPipeline before backend shutdown).
8. The RHI command list is a single process-wide frame list with configured limits; there is exactly one active backend at a time.
9. Managed script hooks are entered only from native calls; managed code never calls OnUpdate or renders off its own initiative.

## 13. Module reference table

### 13.1 Native modules

| Module | Path | Product | Type | LOC | Depends on | Used by | Responsibility |
|---|---|---|---|---|---|---|---|
| Core | Engine/Source/Runtime/Core | Core.lib | static lib | 16,336 | none (declares PlatformMisc) | every runtime module | service registry, config/YAML, logging, input/events, jobs, profiler, time, math/strings/containers, platform facade |
| Platforms | Engine/Source/Runtime/Platforms | Platforms.lib | static lib | 1,999 | Core (build order only) | EngineHost | Win32 window, message pump, input events, OS facade |
| RHI | Engine/Source/Runtime/RHI | RHI.lib | static lib | 10,855 | Core (build order only) | Resource, Renderer, ScriptBackend, EngineHost | IGraphics interface, RenderCore command list, descriptor bindings, GPU allocator, private Vulkan backend + neutral CreateGraphicsBackend factory |
| Renderer | Engine/Source/Runtime/Renderer | Renderer.lib | static lib | 6,121 | Core, Resource, RHI | ScriptBackend, EngineHost | GraphicsSystem forwarder, MeshFilter/MeshRenderer views, native UI (layout, draw list, FreeType text), unused UIRenderer |
| Resource | Engine/Source/Runtime/Resource | Resource.lib | static lib | 10,753 | Core, RHI | Physics, Renderer, ScriptBackend, EngineHost | scene tables/handles/transforms/components/camera/light/mesh/material/shader; VspPaths, shader library/.vsfo loading, I18N, file/YAML facade |
| Physics | Engine/Source/Runtime/Physics | Physics.lib | static lib | 2,715 | Core, Resource | ScriptBackend, EngineHost | fixed-step solver, contacts, raycast |
| ScriptBackend | Engine/Source/Runtime/ScriptBackend | ScriptBackend.lib | static lib | 7,797 | Core, Resource, RHI, Renderer, Physics | EngineHost (/WHOLEARCHIVE) | 472 C exports, ScriptHost instance bridge, nethost/hostfxr hosting, 12-slot bridge |
| EngineHost | Engine/Source/Runtime/Engine.Native | Engine.Native.dll | shared lib | 2,239 | all seven runtime libraries | Launch_Game/Launch_Editor | 8-function C ABI, lifecycle, window host, GameEngine frame body, teardown |
| Launch | Engine/Source/Launch | Launch_Game.exe, Launch_Editor.exe | application | 903 | EngineHost.h (POD only) | user | process entry, manifest parse, DLL load, loop, exit codes |
| HLSLCC | Engine/Source/Programs/HLSLCC | HLSLCC.exe, HLSLCCLib.lib | tool + static lib | 9,300 | DXC (dxcompiler.dll), hlslcc.yaml | managed build (VspBuildTool) | HLSL -> SPIR-V, binding renumbering, reflection, .vsfo writer |

### 13.2 Managed assemblies

| Assembly | Path | Product | Type | LOC | Depends on | Used by | Responsibility |
|---|---|---|---|---|---|---|---|
| Engine.Managed | Engine/Source/Runtime/Managed/Engine.Managed | Engine.Managed.dll | net10.0 lib | 18,340 | none (native via DllImport) | UI, Editor, GameAssembly, tests | view wrappers, P/Invoke, render pipeline/graph, serialization, config facade |
| Engine.Managed.UI | Engine/Source/Runtime/Managed/Engine.Managed.UI | Engine.Managed.UI.dll | net10.0 lib | 8,437 | Engine.Managed | Editor, Profiler, GameAssembly | live UI: retained tree, IMGUI, canvas/UI renderer, font sync |
| Engine.Managed.Profiler | Engine/Source/Runtime/Managed/Engine.Managed.Profiler | Engine.Managed.Profiler.dll | net10.0 lib | 278 | Engine.Managed.UI | Editor (by name) | IEditorPanel profiler overlay |
| Editor | Engine/Source/Editor | Editor.dll | net10.0 lib | 4,633 | Engine.Managed, Engine.Managed.UI | editor manifest, tests | editor application, windows, project/scene IO, play mode, shader trigger |
| Engine.BuildTool | Engine/Source/Programs/Engine.BuildTool | Engine.BuildTool.dll | net10.0 lib | 4,989 | none | VspBuildTool, tests | import/compile/stage/shaders/pack library |
| VspBuildTool | Engine/Source/Programs/VspBuildTool.Managed | VspBuildTool.exe | net10.0 exe | 845 | Engine.BuildTool | editor, users | build CLI |
| VspTests | Engine/Source/Tests/VspTests | VspTests.dll | net10.0 lib | 3,142 | Editor, Engine.BuildTool, Engine.Managed, Engine.Managed.UI | editor run (reflection) | 11 registered self-test suites |
| GameAssembly | Assembly | GameAssembly.dll | net10.0 lib | 3,367 | Engine.Managed, Engine.Managed.UI | game manifest | IGameModule, demo scene, LitCube pipeline, HUD |
