# 00 - Startup, Hosting, Script Backend, Interop and Build Contract (as-is)

## 1. Scope and boundaries

This document covers the process-level architecture: the two Launch executables (`Engine/Source/Launch`), the single native dynamic library (`Engine.Native.dll` in `Engine/Source/Runtime/Engine.Native`), and `Engine/Source/Runtime/ScriptBackend`, which since the runtime restructure contains the engine/script seam (`ScriptBackend`), the .NET hosting layer (formerly `DotnetHost`, under `Src/CSharp/Host`) and the native<->managed C ABI (formerly `Interop`, under `Src/CSharp/Exports`) - plus the build/packaging contract that produces the run directory.

Files examined (tracked sources only): `Engine/Source/Launch` (5 tracked source/resource files, 2 YAML manifests, 1 runtimeconfig), `Engine/Source/Runtime/Engine.Native` (4 .cpp, 3 .h), `Engine/Source/Runtime/ScriptBackend` (the seam plus the .NET host under `Src/CSharp/Host` and 17 export translation units under `Src/CSharp/Exports`, 472 exported functions), `VspEngine.slnx`, `MSBuild/VspEngine.props`, all 12 first-party `.vcxproj`, all 8 `.csproj`, the historical per-module `CMakeLists.txt` files, `Engine/Tools/Build/*.ps1`, `Engine/Resources/Config/VspPaths.yaml`, `Engine/Resources/Resource/*.yaml`, and the `Engine/Binaries/<Configuration>` run-directory layout.

Deliberately left to other module documents: the graphics stack internals (Renderer/RHI and the private Vulkan backend), the managed runtime modules and Editor behaviour, the Resource scene/Physics simulation split, and managed build-tool packaging logic (`Engine.BuildTool`). The managed assembly *load* order is covered here because it is driven by the native host contract.

## 2. Inventory

| Path | Role |
|---|---|
| `Engine/Source/Launch/Src/Windows/LaunchEntry.cpp` | `wWinMain`, `CommandLineToArgvW`, GPU-selection exports; compiled-in manifest name. |
| `Engine/Source/Launch/Src/LaunchHost.cpp` | The whole application lifecycle: manifest parser, DLL resolution, command line, config POD, Create/LoadAssembly/Initialize/Tick/RequestExit/SimulateFatalError/Shutdown/Destroy loop. |
| `Engine/Source/Launch/Public/Launch/LaunchHost.h` | One function: `RunLaunchHost`. |
| `Engine/Source/Launch/Manifests/{game,editor}.manifest` | YAML documents with an ordered `assemblies:` list. |
| `Engine/Source/Launch/Config/Launch.runtimeconfig.json` | hostfxr runtime config: net10.0, Microsoft.NETCore.App 10.0.10, LatestPatch. |
| `Engine/Source/Runtime/Engine.Native/Public/Engine.Native/EngineHost.h` | The whole C ABI seen by the executables (8 functions + 3 POD structs). |
| `Engine/Source/Runtime/Engine.Native/Src/EngineHost.cpp` | C ABI implementation, native subsystem lifecycle, logging ownership. |
| `Engine/Source/Runtime/Engine.Native/Internal/Engine.Native/EngineInstance.h` | `GameEngineConfig` and the pImpl `GameEngine` class. |
| `Engine/Source/Runtime/Engine.Native/Src/Engine.cpp` | Window creation, renderer creation, managed bootstrap order, `TickFrame` frame body, teardown. |
| `Engine/Source/Runtime/Engine.Native/Src/WindowHost.cpp` | Window/message pump, event routing into `InputManager`, window self-test. |
| `Engine/Source/Runtime/Engine.Native/Src/DllMain.cpp` | Empty `DllMain` switch; no per-process attach work. |
| `Engine/Source/Runtime/ScriptBackend/Public/ScriptBackend/BridgeFunctions.h` | The managed function table (raw pointers, `[UnmanagedCallersOnly]`). |
| `Engine/Source/Runtime/ScriptBackend/Src/CSharp/Host/DotnetHost.cpp` | nethost -> hostfxr -> runtimeconfig -> bootstrap assembly -> bridge table. |
| `Engine/Source/Runtime/ScriptBackend/Public/ScriptBackend/ScriptBackend.h` | Engine-facing seam: initialize runtime, load assemblies, drive one opaque script handle. |
| `Engine/Source/Runtime/ScriptBackend/Src/ScriptBackend.cpp` | The only TU that includes the hosting bridge table; forwards every call. |
| `Engine/Source/Runtime/ScriptBackend/Public/ScriptBackend/InteropExport.h` | `CSHARP_EXPORT` macro (`extern "C" __declspec(dllexport)`). |
| `Engine/Source/Runtime/ScriptBackend/Src/CSharp/Exports/*Export.cpp`, `Input.cpp`, `Cursor.cpp` | 472 C exports grouped by engine domain (scene, RHI, physics, UI, math, ...). |
| `Engine/Source/Runtime/ScriptBackend/Src/CSharp/Exports/ScriptHost.cpp`, `Public/ScriptBackend/{ScriptHost,ManagedScript}.h` | Scene-object/instance bridge between native scene and managed scripts. |
| `Engine/Source/Runtime/ScriptBackend/Src/CSharp/Exports/Interop.cpp` | `Interop::Initialize/Shutdown` are log-only hooks. |

## 3. Architecture and control flow

### 3.1 Process start to the first frame

1. `wWinMain` (`LaunchEntry.cpp:31`) is the process entry. It calls `CommandLineToArgvW` (`LaunchEntry.cpp:43`) and passes `VSP_MANIFEST_FILE_NAME` to `Launch::RunLaunchHost` (`LaunchEntry.cpp:49`); the macro is mandatory (`#error` at `LaunchEntry.cpp:27-29`) and set per project (`Launch_Game.vcxproj:70` = `game.manifest`, `Launch_Editor.vcxproj:70` = `editor.manifest`). The .exe also exports `NvOptimusEnablement` and `AmdPowerXpressRequestHighPerformance` (`LaunchEntry.cpp:22,25`).
2. `RunLaunchHost` (`LaunchHost.cpp:581`) installs an SEH filter that prints the exception code and faulting address (`LaunchHost.cpp:583`, handler at 24-34), resolves the executable directory via `GetModuleFileNameW` (`LaunchHost.cpp:247-258`), and forces the working directory to it with `SetCurrentDirectoryW` (`LaunchHost.cpp:595`).
3. The manifest is read from `<exe dir>\<compiled-in name>` (`LaunchHost.cpp:599`), capped at 16 MiB (`LaunchHost.cpp:61`), and parsed by a hand-written scanner (`LaunchHost.cpp:125-244`). Parse errors carry a line number (`LaunchHost.cpp:204,218,240`). No assembly name is validated against disk here.
4. `LoadEngineHost` (`LaunchHost.cpp:547`) resolves `Engine.Native.dll` next to the executable first (`LaunchHost.cpp:549-550`), then via the default search path (`LaunchHost.cpp:554`), and resolves exactly eight exports by name - Create, LoadAssembly, Initialize, Tick, RequestExit, SimulateFatalError, Shutdown, Destroy (`LaunchHost.cpp:564-580`); an incomplete table aborts the launch (`LaunchHost.cpp:570-583`).
5. The command line is parsed into `LaunchOptions` (`LaunchHost.cpp:323-341,388-521`) and copied into a zero-initialized `EngineHostConfig` (`LaunchHost.cpp:635-646`); the automation arrays are borrowed for the Create call only (`LaunchHost.cpp:650-662`).
6. `EngineHost_Create` allocates `HostContext` and copies every scalar/string plus the automation schedule (`EngineHost.cpp:225-272`); it also calls `Log::SetCrashPromptEnabled` (`EngineHost.cpp:250`). No subsystem is created.
7. The shell calls `EngineHost_LoadAssembly` once per manifest entry, in order (`LaunchHost.cpp:676-689`). Before `Initialize` these calls only append to `Assemblies` (`EngineHost.cpp:294-298`).
8. `EngineHost_Initialize` (`EngineHost.cpp:309`) runs the native bootstrap (section 3.2). On failure the shell skips the loop and shuts down (`LaunchHost.cpp:691-695`).
9. The main loop is in the shell: `while (api.Tick(host))` (`LaunchHost.cpp:697-702`). `EngineHost_Tick` forwards to `GameEngine::TickFrame` (`EngineHost.cpp:458-466`). The first frame body is `Engine.cpp:544-756`.

The runtime library owns no loop on the host path; `GameEngine::Run` (`Engine.cpp:758-775`) is a convenience wrapper that nothing in the repository calls.

### 3.2 Native initialization order (actual call sites)

| # | Step | Code |
|---|---|---|
| 1 | Path configuration bootstrap | `VspPaths::Initialize(explicitPath)` `EngineHost.cpp:332`; fatal when unloaded `332-340` |
| 2 | `engine.yaml` into the generic config + typed settings | `EngineHost.cpp:344-353` |
| 3 | Graphics backend gate (must equal `vulkan`) | `EngineHost.cpp:355-361` |
| 4 | Window defaults, bindless cap, automation schedule | `EngineHost.cpp:365-378` |
| 5 | Log backends created and registered | `EngineHost.cpp:384` (implementation 78-137) |
| 6 | Crash log directory | `EngineHost.cpp:385` |
| 7 | Platform layer | `Platforms::Register()` `EngineHost.cpp:389` |
| 8 | Job system (thread pool) | `JobSystem::Get().Initialize(workerCount)` `EngineHost.cpp:393` |
| 9 | "Event" step | log line only, `EngineHost.cpp:401` |
| 10 | Profiler | `Profiler::Get().Initialize()` `EngineHost.cpp:404` |
| 11 | "Resource" step | log line only, `EngineHost.cpp:411` (path service was step 1) |
| 12 | runtimeconfig.json / .NET root resolution | `EngineHost.cpp:420-439` (fatal if no .NET root) |
| 13 | `GameEngine` constructed and initialized | `EngineHost.cpp:441-451` |

Inside `GameEngine::Initialize` (`Engine.cpp:272-542`): frame clock and fixed delta (`290-294`); four startup self-tests (shadow matrices, bindless capacities, directional light, window events) `302-373`; window creation through `WindowHost` `386-395`; window title/size published to `Application`/`Viewport` `400-406`; cursor/window and raw-input query wiring `412-428`; graphics backend factory (`CreateGraphicsBackend`) + `Initialize(nativeWindow)` `444-479`; `GraphicsSystem::SetActiveBackend` `460`; backbuffer extent `466-470`; `ScriptBackend::Initialize(runtimeconfig, dotNetRoot, Assemblies[0])` `477-491`; `Interop::Initialize()` `496`; remaining manifest assemblies loaded in order `498-504`; script instances created `509-513`; `CallScriptInit` per instance `521-534`; device description logged `537-538`.

There is no explicit "world", "physics" or "render" init call: those services are created lazily on first `EngineServices::GetService` (`Core/Public/Core/EngineServices.h`, `PhysicsWorld::Get` in `Physics/Src/PhysicsWorld.cpp:68-74`), and `PhysicsWorld` reads its policy from `EngineSettings` on construction.

### 3.3 Managed hosting sequence

`ScriptBackend::Initialize` (`ScriptBackend.cpp:51-59`) forwards to `DotnetHost::Initialize` (`DotnetHost.cpp:42`):

1. `LoadNetHostLibrary`: `<dotNetRoot>/host/nethost.dll` using the `scripting.hostDirectoryName` / `scripting.netHostLibraryFileName` settings (`DotnetHost.cpp:86-100`; settings struct `EngineSettings.h:146-153`).
2. `LoadHostFxrLibrary`: `get_hostfxr_path` from nethost (`DotnetHost.cpp:105,117`) then load the returned `hostfxr.dll` (`DotnetHost.cpp:124`).
3. `InitializeHostFxrRuntime`: `hostfxr_initialize_for_runtime_config(runtimeconfig)` (`DotnetHost.cpp:145-151`) then `hostfxr_get_runtime_delegate` for `hdt_load_assembly_and_get_function_pointer` (`DotnetHost.cpp:153-160`).
4. `LoadManagedEntryPoints`: refuses a bridge table shorter than 12 (`DotnetHost.cpp:167-171`), loads **only** the first manifest assembly and resolves `scripting.bootstrapTypeName`/`scripting.bootstrapMethodName` with `UNMANAGEDCALLERSONLY_METHOD` (`DotnetHost.cpp:181-192,257-263`), then fills the 12 typed pointers from the returned table (`DotnetHost.cpp:201-215`).
5. Every additional manifest assembly goes through slot 8: `DotnetHost::LoadAssembly` -> `BridgeFunctions::LoadAssembly(utf16 path)` (`DotnetHost.cpp:225-247`). The managed side loads it into the bootstrap assembly's `AssemblyLoadContext` with `LoadFromAssemblyPath` (`Engine/Source/Runtime/Managed/Engine.Managed/NativeBridge.cs:192-231`), deduplicates by full path (`NativeBridge.cs:208-214`), installs one `Resolving` handler that resolves simple names from the executable directory (`NativeBridge.cs:293-321`), and runs each `IManagedModule.OnLoad` (`NativeBridge.cs:239-260`).

The bridge contract is the 12 slots enumerated at `BridgeFunctions.h:38-73` and `DotnetHost.cpp:194-198`: CreateInstance, GetScriptTypeCount, GetScriptTypeName, CallOnInit, CallOnStart, CallOnUpdate, DestroyInstance, CallRenderFrame, LoadAssembly, ReleaseRenderPipeline, CallOnLateUpdate, CallOnPhysicsUpdate. `ScriptHost` owns the scene-object side of those calls (`ScriptBackend/Src/CSharp/Exports/ScriptHost.cpp:83-142` creates GameObject + Transform + Script component before asking the managed side for an instance).

### 3.4 Per-frame path

`EngineHost_Tick` -> `GameEngine::TickFrame` (`Engine.cpp:544`): profiler BeginFrame + main-thread job pump (`555-556`); frame-cap check (`558-563`); `BeginFrame` = `RenderCore::BeginFrame` + `InputManager::BeginInputFrame` (`568`, impl 79-93); window message pump `WindowHost::Update` (`569`, impl `WindowHost.cpp:64-70`); stop if the window closed (`571-574`); `UpdateScripts` = `Time::AdvanceFrame(FrameTimer.Tick())` then `ScriptHost::UpdateAllScripts` (`580`, impl `138-152`); `UpdatePhysics` fixed-step accumulator with per-step `OnPhysicsUpdate` (`581`, impl `171-196`); `RunRenderFrame` -> `ScriptHost::CallRenderFrame` -> managed frame driver (`582`, impl `203-206`); synthetic key/mouse/resize messages posted through platform APIs (`587-673`); `IGraphics::RenderFrame` executes the recorded frame (`676-679`); `UpdateScriptsLate` (`685`); framebuffer captures (`688-722`); polled resize -> `OnWindowResize` + viewport publish (`725-746`); `EndFrame` = `InputManager::EndInputFrame` (`751`); frame counter and profiler EndFrame (`752-753`); return `IsRunning()` (`755`).

### 3.5 Shutdown and exit

The shell always calls `EngineHost_Shutdown` then `EngineHost_Destroy` after the loop (`LaunchHost.cpp:704-705`), then `FreeLibrary`. `EngineHost_Shutdown` (`EngineHost.cpp:468-525`): batcher statistics log while `RenderCore` is alive (`484-492`); `pEngine.reset()` -> `~GameEngine` (`Engine.cpp:227-270`: `Interop::Shutdown`, `ScriptHost::Shutdown`, `ScriptBackend::ReleaseRenderPipeline`, backend detach and renderer shutdown, cursor restore, physics/scene clear, window destroy); `ScriptBackend::Shutdown` -> `DotnetHost::Shutdown` (hostfxr_close + unload nethost/hostfxr, `DotnetHost.cpp:290-318`); profiler and job system shutdown; log backends unregistered before `EngineServices::ShutdownAll`; then service registry destruction and `Platforms::Unregister` (`EngineHost.cpp:506-524`). `EngineHost_Destroy` (`527-539`) calls Shutdown if needed and deletes the context.

Every stop condition funnels through `EngineHost_RequestExit` (`EngineHost.cpp:627`), which records the first reason: the window-close event (`WindowHost.cpp:119-122`), the `Application::RequestExit` flag set by managed code through `VspApplication_RequestExit` (`ScriptBackend/Src/CSharp/Exports/NativeExport.cpp:355-358` -> `Core/Src/Application.cpp:106-109`), the frame budget (`maxFrameCount`, `Engine.cpp:558-563`), a fatal error and an embedder request. `GameEngine::RequestExit` (`Engine.cpp:777-784`) remains an uncalled wrapper.

## 4. Interfaces and contracts

### 4.1 EngineHost C ABI (native library boundary)

Declared in `Engine/Source/Runtime/Engine.Native/Public/Engine.Native/EngineHost.h`: opaque `EngineHostHandle`, the POD input/frame/capture structs and `EngineHostConfig`, and exactly eight functions -- `Create`, `LoadAssembly`, `Initialize`, `Tick`, `RequestExit`, `SimulateFatalError`, `Shutdown`, `Destroy`. Export decoration is `ENGINEHOST_API`, active because `ENGINE_HOST_EXPORTS` is defined for the DLL project (`Runtime/Engine.Native/Engine.Native.vcxproj`). Strings are UTF-8, caller-owned, read only for the duration of the call; the config struct is versioned by a `structSize` field that the implementation never reads. The built DLL corroborates 8 `EngineHost_*` exports plus 472 `Vsp*_*` exports.

### 4.2 Interop C ABI (managed boundary)

`CSHARP_EXPORT` is `extern "C" __declspec(dllexport)` (`Engine/Source/Runtime/ScriptBackend/Public/ScriptBackend/InteropExport.h`). There are **472 unique exported functions** across 16 export translation units in `ScriptBackend/Src/CSharp/Exports`, all whole-archived into `Engine.Native.dll` through `/WHOLEARCHIVE:ScriptBackend.lib` (`Runtime/Engine.Native/Engine.Native.vcxproj` `AdditionalOptions`) because nothing inside the DLL references them. `RUNTIME_API` is an empty macro (`Core/Public/Core/Defines.h`), so no other symbol family is exported.

| Export file | Count | Domain prefix families |
|---|---|---|
| `PhysicsExport.cpp` | 68 | VspRigidbody, VspCollider, VspPhysics |
| `RhiExport.cpp` | 51 | VspRhi |
| `NativeExport.cpp` | 47 | VspInput, VspTime, VspPlatform, VspLog, VspApplication |
| `MeshExport.cpp` | 47 | VspMesh, VspMeshFilter, VspMeshRenderer |
| `AssetExport.cpp` | 43 | VspShaderAsset, VspShaderLibrary, VspMaterial |
| `SceneExport.cpp` | 41 | VspScene, VspGameObject, VspComponent, VspTransform, VspObject |
| `MathExport.cpp` | 37 | VspMath |
| `CameraExport.cpp` | 36 | VspCamera |
| `UiExport.cpp` | 31 | VspUI, VspLayout |
| `DirectionalLightExport.cpp` | 21 | VspDirectionalLight |
| `I18NExport.cpp` | 17 | VspI18N |
| `TextExport.cpp` | 13 | VspText |
| `ResourceExport.cpp` | 8 | VspResource |
| `ConfigExport.cpp` | 7 | VspConfig |
| `ProfilerExport.cpp` | 3 | VspProfiler |
| `PathsExport.cpp` | 2 | VspPaths |

Consumer side: 472 `[DllImport(NativeLibrary.Name, ...)]` declarations in 23 managed files (roots: `Runtime/Managed`, `Programs`, `Editor`, `Tests` and `Assembly`), all binding through the one constant `NativeLibrary.Name = "Engine.Native"` with `CallingConvention.Cdecl`; the native functions are undecorated `__cdecl`, which is the same x64 calling convention. Physics and UI native exports are bound directly from `Engine.Managed` (`Physics.cs`, `UI/UiNativeApi.cs`), not from separate `Engine.Managed.Physics`/`Engine.Managed.IMGUI` assemblies (those do not exist).

### 4.3 Manifest format

The manifest is YAML but read by a private subset parser: UTF-8 with optional BOM (`LaunchHost.cpp:146-152`), `#` comments outside quotes (154-183), `---` only before the first content line (200-208), a top-level `assemblies:` key (227-232), and a block sequence of `- scalar` entries (211-225), quoted scalars decode `\n`/`\t` and doubled single quotes (81-121). Multi-document files, flow sequences, anchors and mappings are not supported. The list is required (238-242); other top-level members are skipped. Relative entries are joined to the executable directory, absolute entries are used verbatim (`LaunchHost.cpp:676-682`, `IsAbsolutePath` at 260-263). Loaded sets: game = `Engine.Managed.dll`, `Engine.Managed.UI.dll`, `GameAssembly.dll` (`Manifests/game.manifest:3-6`); editor = the same bootstrap/UI plus `Engine.Managed.Profiler.dll`, `Editor.dll` (`Manifests/editor.manifest:3-7`). The first entry is the bootstrap assembly (`EngineInstance.h:34-37`; used at `Engine.cpp:484-488`).

### 4.4 Configuration files consumed during startup

`VspPaths.yaml` is the only hard-coded file name; it is the bootstrap of every other path. Its required members are read in `VspPaths::ReadConfiguration` (`Resource/Src/VspPaths.cpp:197-259`), including `paths.dotNetRootCandidates` (`VspPaths.yaml:22-26`), `paths.dotNetHostDirectoryName` (27), `paths.dotNetHostLibraryFileName` (28), `paths.engineAssemblyFileName` (29), `paths.gameAssemblyFileName` (30), `paths.runtimeConfigFileName` (31), `paths.assemblyDirectoryCandidates` (32), `paths.logDirectoryName` (55), `paths.resourceDirectoryName` (56), `paths.launchConfigurationFileName` (57), `paths.engineConfigurationFileName` (58). A missing key is fatal (`VspPaths.cpp:190-208`). Search order: explicit `--paths` argument, then next to the executable, then `Config/VspPaths.yaml` in successive ancestors (`VspPaths.cpp:83-131`).

`engine.yaml` supplies: window (17-21), graphics.backend (22-23, must be `vulkan`), jobs.workerCount (84-85), logging (86-92), scripting (93-98), automation (106-112), physics/render sections. `Resource/launch.yaml` describes window/frame budget/automation for one run, but no code loads it (see G-01).

### 4.5 Environment / process contract

The host does not set any environment variable: `PlatformMisc::SetEnvironmentVariableValue` exists (`Platforms/Src/PlatformMisc.cpp:65-71`) but has no callers. `DOTNET_ROOT` is therefore never written by the engine, despite assertions in `DotnetHost.cpp:115` and `Engine.cpp:380-383` that the host sets it. hostfxr is located solely through nethost's `get_hostfxr_path` with null parameters (`DotnetHost.cpp:117`), after `nethost.dll` itself was loaded from the configured .NET root.

## 5. Threading, lifetime and ownership

- One main thread does everything: `wWinMain`, manifest read, `Initialize`, every `TickFrame`, and shutdown. `EngineServices` binds each singleton to its creating thread and reports foreign-thread access (`Core/EngineServices.h` registry entry + `GetService`).
- The only threads created anywhere in the runtime are `JobSystem` workers (`Core/Src/Jobs.cpp:59,245`); no render thread, no dedicated work thread. Worker count = `jobs.workerCount`, 0 meaning hardware-1 (clamped) (`Jobs.cpp:218-236`).
- Frame ownership: the engine opens and closes the frame (`RenderCore::BeginFrame` / `InputManager::BeginInputFrame/EndInputFrame`, `Engine.cpp:79-109`), the host pumps the window inside the open frame (`Engine.cpp:568-569`), the managed render pipeline records, and the backend executes on the same thread (`Engine.cpp:676`).
- Host/object lifetimes: `HostContext` is heap-allocated in `Create` and freed only in `Destroy`; `Shutdown` is idempotent through `bShutdown` (`EngineHost.cpp:471-475`), and `Destroy` calls it when needed (534-537).
- Logging backends are function-local statics in `EngineHost.cpp:80-86` with static raw pointers (73-76); they are unregistered before the output-device registry service is destroyed (204-215), which is the one ordering constraint the host documents in code.
- Managed lifetimes: script instances (native scene objects + managed GCHandles) are destroyed by `ScriptHost::Shutdown` from `~GameEngine` while the renderer and the managed runtime are still alive (`Engine.cpp:238-240`); the hostfxr context is closed afterwards only (`EngineHost.cpp:499-506`). The bridge table pointers are static and live for the process lifetime (`NativeBridge.cs:72-152`).
- Frame contract: `BeginFrame` twice is ignored with a warning, `EndFrame` without `BeginFrame` likewise (`Engine.cpp:79-109`).

## 6. Build products and wiring

### 6.1 Real build path

The reproducible build is Visual Studio + MSBuild:

- `VspEngine.slnx` is the solution (x64 only); it lists 12 first-party native project entries and 8 managed projects with explicit `BuildDependency` edges in the `/Runtime/`, `/Programs/`, `/Tests/` and `/Game/` folders. `/Runtime/` holds the seven native static libraries, the `Engine.Native.dll` image and the three managed runtime assemblies.
- Every native `.vcxproj` imports `MSBuild/VspEngine.props` by relative path (e.g. `Launch_Game.vcxproj:60,64`, `Engine.Native.vcxproj:60,64`). The props file is the single contract: repository layout (`VspEngine.props:50-80`), run directory `Engine/Binaries/<Configuration>/` (61), static-library directory `Engine/Intermediate/Object/<Configuration>_<Platform>/lib/` (78-79), per-configuration third-party libs (90-100), output split (111-115), compiler contract (C++20/C11, /utf-8, /permissive-, W3, /MD or /MDd, no PCH, UNICODE, 129-158), and Debug/Release optimization+CRT (164-193).
- Toolset is named per project: `PlatformToolset v145`, `VCProjectVersion 18.0`, Windows SDK 10.0 (`Launch_Game.vcxproj:31,43,49`; same pattern in every project).
- `Engine/Tools/Build/VerifyVisualStudioBuild.ps1` is the de-facto build entry: it locates MSBuild (vswhere, then `buildTool.msbuildRelativePaths` from `VspPaths.yaml:86-...`, then `$env:MSBUILD`, `VerifyVisualStudioBuild.ps1:242-350`), builds with `<solution> -restore -m:1 -p:Configuration=<cfg> -p:Platform=x64` (`~440-465`), then asserts the run-directory artifact list (511-535) and can smoke-run `Launch_Game.exe` (609-655).
- `VspEngine.slnx` declares the managed assemblies as build dependencies of the Launch projects and of `Engine.Managed` on `HLSLCC` (`VspEngine.slnx:45-58`), so one MSBuild invocation produces native + managed + shader-compiler outputs.

### 6.2 Native targets and output artifacts

| Project | Type | Output |
|---|---|---|
| 7 modules: `Core`, `Platforms`, `RHI`, `Renderer`, `Resource`, `Physics`, `ScriptBackend` | StaticLibrary | `Engine/Intermediate/Object/<Cfg>_x64/lib/<Target>.lib` (`Core.lib`, `Platforms.lib`, `RHI.lib`, `Renderer.lib`, `Resource.lib`, `Physics.lib`, `ScriptBackend.lib`) |
| `EngineHost` | DynamicLibrary (the only one) | `Engine/Binaries/<Cfg>/Engine.Native.dll` (+ `.lib`/.exp in lib dir, `.map` in run dir); the project links all seven archives and applies `/WHOLEARCHIVE:ScriptBackend.lib` (`Runtime/Engine.Native/Engine.Native.vcxproj`) |
| `Launch_Game`, `Launch_Editor` | Application | `Engine/Binaries/<Cfg>/Launch_Game.exe`, `Launch_Editor.exe`; they link no runtime library, only `user32/shell32/advapi32` (`Launch_Game.vcxproj:73-77`) and use `Engine.Native.vcxproj` as build order only (113-118) |
| `HLSLCC` (+ `HLSLCCLib`) | Application (+ static lib) | `Engine/Binaries/<Cfg>/HLSLCC.exe` |

Run directory also receives managed outputs directly (no copy step): all managed projects set `OutputPath/OutDir = Engine/Binaries/$(Configuration)/` (`Managed.Build.props:55-58`), producing `Engine.Managed.dll`, `Engine.Managed.UI.dll`, `Engine.Managed.Profiler.dll`, `Editor.dll`, `GameAssembly.dll` (`Assembly.csproj:12`), `Engine.BuildTool.dll`, `VspBuildTool.exe` (`AssemblyName VspBuildTool`, `VspBuildTool.Managed.csproj:22-25`), `VspTests.dll`.

### 6.3 Run-directory staging

`Engine/Source/Runtime/Engine.Native/Engine.Native.vcxproj` runs `Engine/Tools/Build/StageRuntime.ps1` after Build with repository root, run dir and configuration. The script stages `Engine/Resources/{Resource,Locales,Config}` + `hlslcc.yaml` (`StageRuntime.ps1:287-290`), compiled shaders from `Engine/Intermediate/Binaries/<Debug_x64|Release_x64>/{Shaders,Builtin}` (292-293), game content from `Assembly/{Assets,Project}` with content overriding engine defaults (295-299), and `vulkan-1.dll` from the vendored copy or `%VULKAN_SDK%` (302-317). It also deletes the pre-YAML JSON documents from the run directory (350-377). The Launch projects additionally copy `game.manifest`/`editor.manifest` and `Launch.runtimeconfig.json` next to the executables (`Launch_Game.vcxproj:85-90`). Managed projects run `CompileShaders.ps1` into the run directory's `Shaders` folder (`Engine.Managed.csproj:45-48`; `Assembly.csproj:44-48`).

Resulting run directory (`Engine/Binaries/<Cfg>/`): the two Launch executables, `Engine.Native.dll/.pdb/.map`, `HLSLCC.exe`, `VspBuildTool.exe`, `Launch.runtimeconfig.json`, `game.manifest`, `editor.manifest`, managed assemblies, `Resource/*.yaml`, `Config/VspPaths.yaml`, `Locales`, `Ui`, `Shaders`, `Builtin`, `Assets`, `Project`, `vulkan-1.dll`. The `lib/` folder that is present in the current run directory is a leftover of the last CMake build (CMake's library output directory), not something the MSBuild path produces. `Engine/Binaries/dotnet/runtime10.0.10/{host,shared}` supplies the private .NET runtime; `VspPaths.yaml:22-26` probes it first.

### 6.4 The CMake description is declared but not usable

16 module `CMakeLists.txt` are tracked (there is none for `VspCore`) and call `vsp_add_module` / `vsp_add_managed_project` (e.g. `Interop/CMakeLists.txt:1`, `Managed/CMakeLists.txt:15-50`), but neither function is defined anywhere in the tracked tree, the top-level `CMakeLists.txt` and the whole `CMake/` directory (adds `CMake/EngineModule.cmake`, `CMake/EngineThirdParty.cmake`, `CMake/StageRuntime.cmake`) are absent from the working tree and from git (`git ls-files` has no root `CMakeLists.txt` and no `CMake/*`). The compatibility dirs (`Runtime/EngineHost/CMakeLists.txt:9`, `Runtime/DotnetHost/CMakeLists.txt:15-16`) forward into `Host/Engine`, `Host/Dotnet` and `ScriptBackend` but reference the same missing top level. `Engine/Intermediate/BuildNative/CMakeCache.txt` records a past configure with `CMAKE_HOME_DIRECTORY` = repository root and `vsp_add_module` stack frames in its generated files, so the CMake build existed once; it cannot be re-configured from the tracked sources. Where it did run, its generated projects put every target under `Engine/Binaries/<Cfg>/` and static libraries under `Engine/Binaries/<Cfg>/lib/` -- a different library directory from the MSBuild path's `Intermediate/Object/.../lib`.

## 7. Key implementation details

- The Launch shell deliberately links nothing from the runtime: its only build-time dependency is `Runtime/Engine.Native/Public/Engine.Native/EngineHost.h` as a POD header (`Engine/Source/Launch/Launch_Game.vcxproj:71`), so the manifest parser is re-implemented there instead of using the engine's YAML module.
- Two-stage configuration: the shell/programmatic `EngineHostConfig` only overrides non-zero/non-empty values; zero means "take `engine.yaml`" (`EngineHost.cpp:235-249,365-377`). The automation schedule is recorded as POD and only expanded after `engine.yaml` is loaded, using the `automation.*` default cursors (`EngineHost.cpp:142-202,378`).
- Path resolution rule: relative values resolve against the executable directory first, then against a discovered "engine root" (the nearest ancestor that contains both `Engine/` and `Assembly/`); relative font paths are the only candidates that escape the exe dir (`VspPaths.cpp:290-360`, `ResolveEngineRootDirectory` 333-...; `VspPaths.yaml:47-50`).
- The C ABI's `structSize` is set by the only consumer (`LaunchHost.cpp:636`) and ignored by the host; `logDirectoryUtf8` is read by the host (`EngineHost.cpp:249`) but never set by the only consumer.
- GPU selection is forced by exported globals in the .exe (`LaunchEntry.cpp:22-25`), not by configuration.
- The shell owns exit codes: 1 for every failure (directory, manifest, DLL, Create, LoadAssembly, Initialize), 0 for a normal loop end (`LaunchHost.cpp:588,604,613,621,670,686,694,707`).
- Fatal engine errors bypass all unwinding: `ProcessFailedExit` logs, saves the in-memory log in release, optionally shows a MessageBox (governed by `showErrorDialog`), then `TerminateProcess(1)` (`Core/Src/Diagnostics/ErrorHandling.cpp:81-119`).
- `Launch` supports automation flags (`--frames`, `--width/--height`, `--fixed-delta-time`, `--key VK:HOLD[:START]`, `--mouse X:Y[:START]`, `--resize WxH[:START]`, `--capture FRAME:PATH`, `--silent`, `--no-cursor-lock`, `--paths`, `--dotnet-root`, `--runtime-config`, `--title`) at `LaunchHost.cpp:388-521`; synthetic input is posted as real window messages (`Engine.cpp:604,651,669`).
- `IsAbsolutePath` only recognises `X:` and `\\server` forms (`LaunchHost.cpp:260-263`); a rooted `\foo` path is treated as relative.
- Managed bootstrap is type-name driven: `scripting.bootstrapTypeName` + `bootstrapMethodName` in `engine.yaml:96-97` must match a type/method in the first manifest assembly; the native side enforces only a table length >= 12 (`DotnetHost.cpp:167-171`) and completeness of 12 non-null pointers (`BridgeFunctions.h:92-101`).
- Script type names cross as UTF-16 into a fixed 512-character buffer (`ScriptBackend.cpp:115-117`); longer names are truncated by the managed writer (contract, `BridgeFunctions.h:56-59`).
- The process has no Windows application manifest resource: `Launch.rc` contains only an icon (`Launch.rc:54`), so DPI/long-path/UAC declarations are absent.
- `DllMain` does nothing for any of the four reasons (`DllMain.cpp:6-21`).

## 8. Observed gaps and underspecified details

Several findings below were recorded before the current C ABI revision. G-STARTUP-05 and G-STARTUP-06 in particular describe an exit path that the current tree now implements: every stop condition funnels through `EngineHost_RequestExit`, and `ENGINEHOST_EXIT_REASON_FATAL_ERROR` runs the ordered teardown synchronously through `EngineHost_SimulateFatalError` before the process terminates. The findings are kept as recorded historical evidence; section 4.1 states the current ABI.

**G-STARTUP-01 - `launch.yaml` is dead configuration.** The path key is required (`VspPaths.cpp:215`), the file is staged (`StageRuntime.ps1:287-290`) and `ResolveLaunchConfigurationPath` exists (`VspPaths.cpp:562-565`), but no native or managed code loads it (only `GetNamedPath("launchConfiguration")` exists). Window/frame-budget/automation values it documents therefore come only from the command line and `engine.yaml`.
*Why it matters:* a deployment editing `launch.yaml` changes nothing, and the "one run described by data" claim is false.

**G-STARTUP-02 - No PreInit / Init split in the native library.** `EngineHost_Create` only allocates a context and copies the config (`EngineHost.cpp:225-272`); all real native setup happens inside `EngineHost_Initialize` (`EngineHost.cpp:309-456`). There is no pre-init/early-init API, so a host cannot express "load the runtime, then later start subsystems".
*Why it matters:* the f1 `PreInit`/`Init` seam has no as-is home.

**G-STARTUP-03 - Documented init order does not match the code.** The C ABI header lists `Core -> Platforms -> Jobs -> Event -> Profiler -> RHI -> Resource -> World -> Physics -> Render -> ScriptBackend -> Interop -> managed` (`EngineHost.h:114-118`). The code's "Event" step is a log line with no event subsystem call (`EngineHost.cpp:400-401`), "Resource" is a log line only (`408-412`), and RHI/World/Physics/Render have no init call at all -- they are lazy `EngineServices` singletons created on first use, with Vulkan creation inside `GameEngine::Initialize` (`Engine.cpp:444-456`). `Core/Events` contains only event types, no event system object.
*Why it matters:* there is no place that owns "subsystem X is started", and the documented sequence cannot be relied on.

**G-STARTUP-04 - The private .NET runtime is never exported through the process environment.** `DOTNET_ROOT` is never set (the only setter, `Platforms/Src/PlatformMisc.cpp:65-71`, has no call sites), yet `DotnetHost.cpp:115` and `Engine.cpp:380-383` state the host sets it. hostfxr resolution depends on nethost's `get_hostfxr_path` with null parameters (`DotnetHost.cpp:117`) after nethost was loaded from the configured root.
*Why it matters:* the "shipped runtime is used, not a machine-global one" property is not enforced by any code path.

**G-STARTUP-05 - No AppExit/RequestAppExit exit path.** There is no `EngineHost_RequestExit`, no managed `AppExit` event; `Application::RequestExit` merely clears a static bool (`Core/Src/Application.cpp:106-109`), the window close sets `WindowHost::m_IsRunning` false (`WindowHost.cpp:119-122`), and `GameEngine::RequestExit` (`Engine.cpp:777-784`) is uncalled.
*Why it matters:* a managed module cannot request a graceful stop with a reason or a shutdown ordering guarantee; the exit is a bool the loop polls.

**G-STARTUP-06 - Fatal errors do not propagate to the launch shell.** The fatal path terminates the process directly (`ErrorHandling.cpp:81-119`); the shell's `Shutdown`/`Destroy` (and therefore managed teardown, logging flush ordering and the hostfxr close) is skipped on any fatal error. Non-fatal startup failures reach the shell only as `false` plus a generic stderr line (`LaunchHost.cpp:691-695`), while the real reason is in the log/stderr the host wrote earlier.
*Why it matters:* no common "run failed" hook, and a crash cannot run the documented reverse teardown.

**G-STARTUP-07 - Version/size guard and one config field are unused.** `EngineHostConfig::structSize` is written by the only consumer (`LaunchHost.cpp:636`) and never read by `EngineHost_Create` (225-272); `logDirectoryUtf8` is read (`EngineHost.cpp:249`) but never set by the only consumer.
*Why it matters:* an ABI-evolution guard that does not guard, and unreachable configuration surface.

**G-STARTUP-08 - The "platform-independent" launch shell is Win32-only.** `LaunchHost.cpp` includes `<windows.h>` and calls `LoadLibraryW`, `SetCurrentDirectoryW`, `CreateFileW`, `MultiByteToWideChar` etc. without any platform guard (whole file); only `LaunchEntry.cpp:11` is guarded by `_WIN32`. The file referenced by `Engine.cpp:380-383` as the owner of platform environment setup (`Launch/Windows/LaunchPlatformWindows.cpp`) does not exist.
*Why it matters:* a second platform needs a new shell, not a new platform file.

**G-STARTUP-09 - The CMake build description cannot be configured from the tracked tree.** No root `CMakeLists.txt`, no `CMake/` directory, `vsp_add_module` and `vsp_add_managed_project` undefined, `CMake/StageRuntime.cmake` referenced but absent (`Host/Engine/CMakeLists.txt:64,76`). Only stale `Engine/Intermediate/BuildNative` artifacts prove it once ran.
*Why it matters:* every per-module CMake file plus the compatibility dirs are unmaintainable dead weight; the build story must be the VS path.

**G-STARTUP-10 - The two build descriptions disagree on static-library output.** `VspEngine.props:112` places static libs in `Intermediate/Object/<Cfg>_<Platform>/lib`; the last CMake configure put them in `Engine/Binaries/<Cfg>/lib` (generated `VspCore.vcxproj` OutDir, and the `Engine/Binaries/Debug/lib` contents), although the props file claims both systems fill the same layout. Additionally the stale run directory keeps that `lib/` folder next to the executables.
*Why it matters:* switching build systems mixes (or misses) static libraries and the `/WHOLEARCHIVE` path silently resolves against the wrong directory.

**G-STARTUP-11 - `ScriptHost::Shutdown` skips instances.** It iterates forward while `DestroyScriptInstance` removes the current element (`ScriptBackend/Src/CSharp/Exports/ScriptHost.cpp:267-274`), and `ArrayList::RemoveAt` shifts the remaining elements (`Core/Templates/ArrayList.h:186-202`); with N>1 instances every other managed instance and its scene GameObjects are leaked.
*Why it matters:* a run with two or more script types leaks managed and native state on shutdown, and the managed render pipeline may still hold it when the runtime is closed.

**G-STARTUP-12 - "Single P/Invoke exit" is not the mechanism.** 23 managed files each declare `private const string LibraryName = "EngineHost"` and hold their own `[DllImport]` declarations (472 total in the managed tree), so the binding is spread over the managed modules, not funnelled through one file.
*Why it matters:* every managed module owns a private copy of the native binding surface; changing the DLL name or a signature touches many files, and the documented single-entry contract cannot be tested at one point.

**G-STARTUP-13 - Pre-init `EngineHost_LoadAssembly` defers all validation.** Before `Initialize` any non-empty string is accepted and only queued (`EngineHost.cpp:274-298`); existence and identity are checked later by the managed loader (`NativeBridge.cs:186-190`) or by hostfxr for the bootstrap. Duplicate entries are suppressed only by full-path comparison in managed code (`NativeBridge.cs:208-214`), after the manifest order has been applied.
*Why it matters:* a bad manifest is reported after the native and managed runtime have started, and the first entry's failure mode differs from all others.

**G-STARTUP-14 - Dead code and unreachable options in the shell.** `LaunchHost.cpp` defines an unused `ValueOf` helper (343-355); `GameEngine::Run`/`RequestExit` are uncalled (`Engine.cpp:758-784`); `--no-cursor-lock`/`--silent` feed config fields whose only consumers are the cursor permission and the crash prompt (`LaunchHost.cpp:415-424` -> `Engine.cpp:412-414`, `EngineHost.cpp:250`); `launch.yaml`'s startup members are unreachable (G-01).
*Why it matters:* the shell's real feature set is smaller than its surface, and dead paths hide which behaviour is actually guaranteed.

## 9. f1-relevant facts

| f1 node | as-is equivalent | Evidence |
|---|---|---|
| `Launch.exe` | `Launch_Game.exe` / `Launch_Editor.exe` (same sources, different compiled-in manifest name) | `LaunchEntry.cpp:27-29,49`; `Launch_Game.vcxproj:70`; `Launch_Editor.vcxproj:70` |
| `LaunchWindows` | `Launch::RunLaunchHost` -- there is no platform-suffixed launch function; `wWinMain` is a thin wrapper | `LaunchHost.cpp:581`; `LaunchEntry.cpp:31` |
| `PreInit / SetEnvironment` | absent as a phase; the shell resolves the exe dir, sets CWD, reads the manifest and loads the DLL. No environment variables are set | `LaunchHost.cpp:583-621`; no `SetEnvironmentVariable` call exists |
| `LoadNativeLibrary / Engine.Native.dll` | `LoadEngineHost` loads `Engine.Native.dll` -- the single native DLL, no `Engine.Native.dll` | `LaunchHost.cpp:547-578` |
| `Engine.Native.dll PreInit (InitProfiler, PreInitRender, PreInitPhysics)` | inside `EngineHost_Initialize`: profiler has an explicit init; renderer creation/init and physics policy are later (inside `GameEngine::Initialize` / lazy services); no render or physics pre-init | `EngineHost.cpp:404`; `Engine.cpp:444-456`; `PhysicsWorld.cpp:68-74` |
| `LoadEngineManagedLibraryFromLibraryList` | manifest list -> `EngineHost_LoadAssembly` (queued) -> first entry loaded by hostfxr, remaining entries via bridge slot 8 in order | `LaunchHost.cpp:676-689`; `EngineHost.cpp:294-305`; `Engine.cpp:484-504` |
| managed library list | game: `Engine.Managed.dll`, `Engine.Managed.UI.dll`, `GameAssembly.dll`; editor: + `Engine.Managed.Profiler.dll`, `Editor.dll`. No `Engine.Managed.IMGUI.dll` and no `Engine.Managed.Physics.dll` (physics bindings live in `Engine.Managed`) | manifests; `Engine.Managed/NativeBridge.cs`; `Engine.Managed/Physics/*.cs` |
| `LoadAssembly / Assembly-CSharp.dll` | hostfxr `load_assembly_and_get_function_pointer` for the bootstrap type, then `AssemblyLoadContext.LoadFromAssemblyPath` per manifest entry; the game assembly is `GameAssembly.dll` | `DotnetHost.cpp:257-263`; `NativeBridge.cs:216`; `Assembly.csproj:12` |
| `Init / InitInputAndRawInput` | no dedicated input init call; the window handle and cursor policy are pushed into `InputManager`, raw-input availability is queried/logged | `Engine.cpp:412-428` |
| `InitThreadPool` | `JobSystem::Initialize(jobs.workerCount)`; 0 = hardware-1 | `EngineHost.cpp:393`; `Jobs.cpp:218-247` |
| `InitWorkThread` | absent; there is no work thread, only the job worker pool | thread creation confined to `Jobs.cpp:59,245` |
| `InitRender / InitRenderThread` | renderer created and initialized on the main thread; no render thread and no submit queue; the managed frame driver records, the backend executes in `RenderFrame` | `Engine.cpp:444-456,582,676` |
| `InitPhysics` | absent as a call; `PhysicsWorld` is a lazy service configured from `engine.yaml`, driven per frame | `PhysicsWorld.cpp:68-74`; `Engine.cpp:171-196,581` |
| `InitEngineManagedAndAssembly` | `ScriptHost::CreateAllScriptInstances` then `CallScriptInit` per instance (OnInit). OnStart is deferred to the first update of each instance | `Engine.cpp:509-534`; `ScriptHost.cpp:208-221` |
| `Loop` | lives in the launcher: `while (EngineHost_Tick(host)) {}` | `LaunchHost.cpp:697-702` |
| `Tick / ProcessInputAndRawInput` | `GameEngine::TickFrame` begins the frame then pumps the window (`WindowHost::Update`); input is accumulated through window events, there is no separate process-input function | `Engine.cpp:568-574`; `WindowHost.cpp:64-82` |
| `UpdateTime` | `Time::AdvanceFrame(FrameTimer.Tick())` at the start of the script update; fixed-delta mode from config/CLI | `Engine.cpp:148`; `290-294` |
| `PhysicsUpdate / Update / TryMultiThreadUpdate` | `UpdatePhysics` fixed-step accumulator; script physics hook runs per step; no multi-threaded update path | `Engine.cpp:171-196` |
| `UpdateScript / Start / Tick / PhysicsTick` | `UpdateAllScripts` calls `CallScriptStart` (guarded) then `CallScriptUpdate`; `UpdateAllScriptsPhysics` is the per-step hook; `UpdateAllScriptsLate` after present | `ScriptHost.cpp:208-255`; `Engine.cpp:685` |
| `Render / SubmitToRenderThread` | `RunRenderFrame` -> managed `CallRenderFrame`, then `IGraphics::RenderFrame` on the same thread; no submit-to-thread step | `Engine.cpp:203-206,582,676` |
| `Shutdown / RequestAppExit / AppExit` | `EngineHost_Shutdown` + `EngineHost_Destroy` (reverse order); no managed `AppExit` event, but the current tree funnels every exit through `EngineHost_RequestExit` with an `EngineHostExitReason` | `LaunchHost.cpp:704-707`; `EngineHost.cpp:468-539, 627`; `Application.cpp:106-109` |

Build-product naming vs f1: the f1 artifact names `Launch.exe`, `Engine.Native.dll`, `Assembly-CSharp.dll`, `Engine.Managed.IMGUI.dll`, `Engine.Managed.Physics.dll` have no as-is counterpart; the as-is equivalents are `Launch_Game.exe`/ `Launch_Editor.exe`, `Engine.Native.dll`, `GameAssembly.dll`, and the UI/physics bindings inside `Engine.Managed.dll`. The f1 `PreInit`/`Init` split, the managed-library-list loader and the `RequestAppExit`->`AppExit` shutdown chain have no structural equivalent; the closest as-is pieces are `EngineHost_Create` (config only), `EngineHost_Initialize` (all native setup plus managed bootstrap), and the bool-flag exit described above.
