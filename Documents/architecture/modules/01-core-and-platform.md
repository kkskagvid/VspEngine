# Module Analysis: Core Runtime and Platforms (as-is)

Scope: `Engine/Source/Runtime/Core` + `Engine/Source/Runtime/Platforms`. All statements below were derived from the listed code locations; no comment or document text is treated as authoritative.

## 1. Scope and boundaries

- Covered: Core runtime (79 source files, 16,062 lines: 51 headers + 28 translation units) and Platforms (5 files, 1,980 lines: 2 headers + 3 TUs), counted over `*.h` / `*.cpp` under both directories.
- Core sub-areas: process/run flags (`Application`), service registry (`EngineServices`), typed settings (`EngineSettings`), configuration documents (`Config`, `Yaml/*`, `Json/*`), whole-file I/O (`FileSystem`, `VspPathBuilder`), logging (`Log`, `LogBackend`, `Output/*`), events (`Events/*`), input (`Input/*`), math, strings/formatting, containers/callables/allocators (`Templates/*`), jobs, profiler, time, window façade, viewport extent, platform façade (`PlatformMisc`, `NativeApi`), fatal-exit helper, and the `.vsfo` struct layout.
- Deliberately left to other modules: the startup/host path (`Runtime/Engine.Native/Src/EngineHost.cpp`, `Runtime/Engine.Native/Src/Engine.cpp`, `Runtime/Engine.Native/Src/WindowHost.cpp`) is used here only where it defines Core's call sites; the native/managed boundary exports are owned by the ScriptBackend module; `Resource/Src/VspPaths.cpp` (the path service) belongs to the Resource analyst; render/UI/physics semantics belong to their module documents.
- This document does not repeat the build-system analysis; it reports only the Core/Platforms project facts needed to explain wiring.
- The design invariant the code actually implements: only `Platforms` contains OS calls; Core declares the façade (`Core/Public/Core/PlatformMisc.h:19-187`, `Core/Public/Core/Window.h:64-113`) and contains no `<Windows.h>` include anywhere under `Engine/Source/Runtime/Core` (grep for `Windows.h` across Core returns no matches).

## 2. Inventory

### 2.1 Core — public headers by area

| Area | Files (repo path) | Role / key declarations |
|---|---|---|
| Base | `Core/Public/Core/Core.h`, `Type.h`, `Platform.h`, `Defines.h`, `RuntimePCH.h` | umbrella include (`Core.h:3-5`); `int8..uint64` aliases (`Type.h:5-13`); compiler/platform macro matrix (`Platform.h:5-36`); `RUNTIME_API` expands to nothing, `DEBUG_BREAK`, inline macros (`Defines.h:16-39`); PCH is include-free (`RuntimePCH.h:5-11`) |
| Run state | `Application.h` / `.cpp`, `Viewport.h` / `.cpp`, `Time.h` / `.cpp` | window title/size/position/focus/run flag statics (`Application.h:30-68`); backbuffer/window extents (`Viewport.h:18-33`); frame clock + fixed clock (`Time.h:33-140`) |
| Registry | `EngineServices.h` / `.cpp` | templated per-type singleton registry (`EngineServices.h:79-145`) |
| Settings/config | `EngineSettings.h` / `.cpp`, `Config.h` / `.cpp` | typed view of `engine.yaml` (`EngineSettings.h:35-202`); dotted-key lookup over parsed YAML (`Config.h:34-91`) |
| Serialization | `Yaml/YamlValue.h`, `YamlReader.h`, `YamlWriter.h` + `Internal/Yaml/YamlScalar.h`; `Json/JsonReader.h` | YAML tree/reader/writer (`YamlValue.h:33-117`, `YamlReader.h:24-41`, `YamlWriter.h:23-41`); scalar rules shared by reader/writer/typed reads (`Internal/Yaml/YamlScalar.h:17-38`); read-only JSON tree/parser (`JsonReader.h:30-115`) |
| I/O | `FileSystem.h` / `.cpp`, `VspPathBuilder.h` / `.cpp`, `NativeApi.h` | whole-file read/write/delete/mkdir (`FileSystem.h:34-65`); path assembly with dot-dot folding (`VspPathBuilder.h:35-96`); DLL load/proc-address wrappers (`NativeApi.h:16-28`) |
| Logging/output | `Logging/Log.h`, `Logging/LogBackend.h`, `Output/OutputDevice.h` | log facade + macros (`Log.h:35-73`); `LogBackend` interface and device adapter (`LogBackend.h:26-72`); Debug/Console/File/Memory devices + registry (`OutputDevice.h:19-161`) |
| Events | `Events/Event.h`, `Events/EventDispatcher.h`, `Events/WindowEvents.h`, `Events/InputEvents.h` | `EventType` / `EventCategory` and `EventCallback = std::function<void(Event&)>` (`Event.h:10-79`); type-keyed listener map (`EventDispatcher.h:14-61`); window and input event value types |
| Input | `Input/InputManager.h`, `Input/KeyCode.h`, `Input/CursorMode.h` | polled per-frame input state (`InputManager.h:36-269`); VK-valued key enum (`Input/KeyCode.h:17`); Visible/Confined/Locked vocabulary (`Input/CursorMode.h:21-31`) |
| Math | `Math/Mathf.h` + `Vector2/3/4.h`, `Matrix4x4.h`, `Quaternion.h`, `Simd.h` | Unity-shaped scalar helpers (`Mathf.h:9-122`); 16-byte SSE2 kernels with scalar fallback (`Simd.h:32-141`); `Vector3` (12 B), column-major `Matrix4x4` (64 B), `Quaternion` (`Vector3.h:35-51`, `Matrix4x4.h:32-79`, `Quaternion.h:27-50`) |
| Strings | `String/String.h`, `String/StringFormat.h`, `String/StringConv.h` | UTF-8 `String` over a code-unit wrapper (`String.h:420-604`); custom `{}` formatter (`StringFormat.h:85-95`); `StringConv.h` is an empty file (1 line) |
| Templates | `Templates/Allocator.h`, `ArrayList.h`, `Callback.h`, `Delegate.h`, `Memory.h`, `VspObject.h` | pool/size-class/linear/system allocator facade (`Allocator.h:45-328`); geometric-growth array with per-instance allocator (`ArrayList.h:26-375`); type-erased callable + uni/multicast delegate; `Memory.h:7-19` declares empty `ScopedPtr` / `RefPtr`; `Object` optional virtual-dtor base (`VspObject.h:15-20`) |
| Services | `Jobs.h` / `.cpp`, `Profiler.h` / `.cpp` | fixed worker pool + main-thread queue (`Jobs.h:56-133`); CPU zone profiler with POD snapshot (`Profiler.h:40-199`) |
| Platform façade | `PlatformMisc.h`, `Window.h` / `.cpp` | all OS services as static functions + `HighResolutionTimer` (`PlatformMisc.h:19-187`); abstract `Window` + factory registration (`Window.h:64-113`) |
| Diagnostics | `Diagnostics/ErrorHandling.h` / `.cpp` | `ProcessFailedExit` + `VSP_RETURN_EMPTY` / `VSP_FATAL_ERROR` macros (`ErrorHandling.h:44-93`) |
| Binary format | `VsfoFormat.h` | `.vsfo` shader container structs + `static_assert` sizes (`VsfoFormat.h:38-245`) |

### 2.2 Core translation units (28)

`Application.cpp`, `Config.cpp`, `EngineServices.cpp`, `EngineSettings.cpp`, `FileSystem.cpp`, `Time.cpp`, `Window.cpp`, `Viewport.cpp`, `Jobs.cpp`, `Profiler.cpp`, `Events/EventDispatcher.cpp`, `Input/InputManager.cpp`, `Logging/Log.cpp`, `Logging/LogBackend.cpp`, `Output/OutputDevice.cpp`, `Diagnostics/ErrorHandling.cpp`, `String/StringConv.cpp` (empty), `String/String.cpp`, `Templates/Allocator.cpp`, `Math/Mathf.cpp`, `Math/Matrix4x4.cpp`, `Math/Quaternion.cpp`, `Json/JsonReader.cpp`, `Yaml/YamlReader.cpp`, `Yaml/YamlValue.cpp`, `Yaml/YamlWriter.cpp`, `Yaml/YamlScalar.cpp`, `VspPathBuilder.cpp`.

### 2.3 Platforms (5 files)

| File | Role |
|---|---|
| `Platforms/Public/Platforms/Platforms.h:18-23` | `Platforms::Register/Unregister` entry points |
| `Platforms/Src/Platforms.cpp:19-40` | installs `CreatePlatformWindow` as `Window` factory or clears it |
| `Platforms/Src/PlatformMisc.cpp:23-793` | entire Win32 implementation of the `PlatformMisc` / `HighResolutionTimer` façade |
| `Platforms/Internal/Platforms/Windows/WindowsWindow.h:18-150` | Win32 `Window` subclass fields and helpers |
| `Platforms/Src/Windows/WindowsWindow.cpp:72-965` | window creation, mode switching, `WindowProc` / `HandleMessage` |

### 2.4 Build targets

| Target | Type | Sources | Notes |
|---|---|---|---|
| `Core` (`Core/Core.vcxproj` -> `Core.lib`) | StaticLibrary, v145, Debug/Release x64 | 27 `.cpp`, 49 headers | defines `ENGINE_ENABLE_PROFILER=1;U_STATIC_IMPLEMENTATION` and adds ICU/fmt include dirs; no `ProjectReference`; no `Core/CMakeLists.txt` exists |
| `Platforms` (`Platforms/Platforms.vcxproj` -> `Platforms.lib`) | StaticLibrary, v145 | 3 `.cpp`, 2 headers | Core project reference for build order only, `LinkLibraryDependencies=false`; the historical CMake target called `vsp_add_module(VspPlatforms ... DEPENDS VspCore)` plus Win32 system libs (`Platforms/CMakeLists.txt:1,6-8`) |

## 3. Architecture and control flow

### 3.1 Module composition and service registry

Core is a static library; `RUNTIME_API` is empty because every runtime module is linked into the single `Engine.Native.dll` image (`Defines.h:16`, `Runtime/Engine.Native/Engine.Native.vcxproj`). The only process-wide ownership mechanism is `EngineServices`:

```
EngineServices::GetService<T>(name)
  -> per-type function-local static EngineServiceEntry*  (created once; C++ magic static)
  -> EngineServices::EnsureServiceEntry(name, &Create<T>, &Destroy<T>)
       lock(table.Mutex); new EngineServiceEntry; owner thread id;
       Create<T>() = new T(); table.Entries.Add(entry)
  -> if entry.bIsDestroyed: ReviveServiceEntry()  (creates a NEW T after shutdown)
  -> ReportServiceAccess(): first lookup from a non-owner thread logs an error, once
```

Evidence: template body `EngineServices.h:88-106`; table/lock/shutdown `EngineServices.cpp:24-37,62-89`; revive `EngineServices.cpp:91-106`; foreign-thread report `EngineServices.cpp:108-130`; reverse-order destroy `EngineServices.cpp:136-189`. The table is keyed by the caller's type instantiation, not by the diagnostic name (the name is only used in log lines). There is no lookup-by-name, no removal, no entry deallocation, and no return path to a non-created service.

The 20 registered service singletons (each `Get()` simply calls `GetService<T>`):

| Service | Evidence | Owner module |
|---|---|---|
| `EngineSettings` | `EngineSettings.cpp:13-16` | Core |
| `Config` | `Config.cpp:92-95` | Core |
| `Time` | `Time.cpp:9-15` | Core |
| `Profiler` | `Profiler.cpp:180-183` | Core |
| `JobSystem` | `Jobs.cpp:191-196` | Core |
| `InputManager` | `Input/InputManager.cpp:13-19` | Core |
| `OutputDeviceRegistry` | `Output/OutputDevice.cpp:160-166` | Core |
| `Scene` | `Resource/Src/Scene/Scene.cpp:16` | Resource (scene subsystem) |
| `ShaderLibrary`, `I18N`, `VspPaths` | `Resource/Src/ShaderLibrary.cpp:159`, `Resource/Src/I18N.cpp:55`, `Resource/Src/VspPaths.cpp:73` | Resource |
| `PhysicsWorld` | `Physics/Src/PhysicsWorld.cpp:73` | Physics |
| `RenderCore`, `GraphicsSystem` | `RHI/Src/Rhi/RenderCore.cpp:24`, `Renderer/Src/GraphicsSystem.cpp:18` | RHI/Renderer |
| `UILayout`, `UiFrame`, `TextSystem` | `Renderer/Src/UI/UILayout.cpp:523`, `Renderer/Src/UI/UiFrame.cpp:72`, `Renderer/Src/UI/TextSystem.cpp:146` | Renderer (native UI) |
| `ScriptBackend`, `ScriptHost` | `ScriptBackend/Src/ScriptBackend.cpp:48`, `ScriptBackend/Src/CSharp/Exports/ScriptHost.cpp:16` | ScriptBackend |
| `DotnetHost` | `ScriptBackend/Src/CSharp/Host/DotnetHost.cpp:39` | ScriptBackend (managed host) |

### 3.2 Initialization order (host-driven, Core participating)

The host calls, in one function `EngineHost_Initialize` (`Runtime/Engine.Native/Src/EngineHost.cpp:309-455`):

1. `VspPaths::Get().Initialize(VspPaths.yaml)` (`:332-340`) — Resource module, but it is the first Core-adjacent service touched and is required before logging/engine.yaml.
2. `Config::Get().SetDirectory(Resource dir)`, `Config::Get().LoadFile("engine.yaml")`, `EngineSettings::Get().Load("engine.yaml")` (`:344-353`); the run is refused if any required key is missing.
3. Window/graphics settings are copied from `EngineSettings` into the host config (`:365-378`); logging is initialized from `EngineSettings::Logging` (`:384`); crash-log directory is set (`:385`).
4. `Platforms::Register()` (`:389`) — installs the Win32 window factory.
5. `JobSystem::Get().Initialize(EngineSettings::Jobs.uWorkerCount)` (`:392-398`).
6. `Profiler::Get().Initialize()` (`:403-406`).
7. `GameEngine::Initialize(...)` (`:441-451`) creates the window (`Engine.cpp:385-406`), publishes `Application` / `Viewport` state, sets the cursor window and raw-input capability on `InputManager` (`Engine.cpp:408-420`), and initializes render/world/physics/scripts.

Core is therefore reached through lazy service creation; there is no `Core::Initialize` entry point.

Shutdown is explicit and reverse-ordered: engine instance destroyed, then `ScriptBackend::Shutdown`, `Profiler::Shutdown`, `JobSystem::Shutdown`, logging backends removed, `EngineServices::ShutdownAll()`, `Platforms::Unregister()` (`EngineHost.cpp:494-524`). Inside the engine destructor the cursor is released and the window destroyed before services go (`Engine.cpp:251-269`).

### 3.3 Window, OS message pump, and input event flow

There is no Core-owned message loop. The pump lives in `WindowsWindow::Update()`:

```
GameEngine::TickFrame (Runtime/Engine.Native/Src/Engine.cpp:544)
  Profiler::Get().BeginFrame(); JobSystem::Get().PumpMainThread();      (:555-556)
  BeginFrame(): RenderCore::BeginFrame + InputManager::BeginInputFrame (:568, Engine.cpp:79-93)
  WindowHost::Update() -> WindowsWindow::Update()                        (WindowHost.cpp:64-70)
      PeekMessageW / TranslateMessage / DispatchMessageW loop            (WindowsWindow.cpp:269-277)
        -> WindowsWindow::WindowProc  (sets GWLP_USERDATA on WM_CREATE)  (:604-633)
        -> HandleMessage: WM_SIZE/WM_MOVE/WM_SETFOCUS/WM_KILLFOCUS,
           WM_MOUSEx/WM_MOUSEWHEEL/WM_KEYx/WM_CHAR/WM_INPUT             (:635-965)
        -> m_EventCallback(event)  (EventCallback = std::function<void(Event&)>)
  UpdateScripts(): Time::AdvanceFrame(HighResolutionTimer::Tick())    (:148, :111-114)
  UpdatePhysics(): Time::AdvanceFixedStep per consumed fixed step     (:179-195)
  RunRenderFrame(); resize poll -> Application/Viewport publish       (:203-206, :724-746)
  EndFrame(): InputManager::EndInputFrame(); ++frame; Profiler::EndFrame (:748-755)
```

`WindowHost` (Host module) is the only subscriber the window is wired to: its constructor calls `Window::Create` then `SetEventCallback` and registers four `EventDispatcher` listeners (`WindowHost.cpp:36-62`). `WindowHost::OnEvent` dispatches the event by type and then forwards every event whose category contains `Input` to `InputManager::Get().OnEvent` (`WindowHost.cpp:72-82`). `InputManager::OnEvent` switches on `EventType` and updates the polled state (`Input/InputManager.cpp:186-249`). Window resize/move/focus/close are handled in `WindowHost` (`WindowHost.cpp:84-122`), which stores its own copy of size/position/focus and republishes position/focus into `Application`; size is republished by `GameEngine` through a per-frame client-size poll (`Engine.cpp:724-746`).

Factory indirection: `Window::Create` calls a stored `WindowFactory` function pointer (`Core/Src/Window.cpp:12-35`); `Platforms::Register` sets it to a `std::make_unique<WindowsWindow>` wrapper (`Platforms/Src/Platforms.cpp:19-35`). A window class name is `window.title + window.classNameSuffix` read at creation time from `EngineSettings` (`Platforms/Src/Windows/WindowsWindow.cpp:81-113`).

### 3.4 Configuration data flow

```
VspPaths.yaml -> VspPaths (Resource) -> Resource directory
Resource/engine.yaml --FileSystem::ReadFileText--> std::string
  -> YamlReader::ParseFile -> YamlValue tree
  -> Config (LoadedFile list keyed by file name; dotted-key WalkPath)
  -> EngineSettings::Load() performs 83 require() checks over 81 distinct keys, fills POD settings structs
  -> typed readers (Time, Window, WindowHost, JobSystem, Logging, ...)
```

Evidence: `Config.cpp:126-172` (file load/cache), `Config.cpp:17-89` (dotted path walker, array index syntax), `EngineSettings.cpp:18-200` (validation gates), `YamlReader.cpp:844-890` (parse entry). The managed side reaches the same document through Interop (`Interop/Src/ConfigExport.cpp:39-81`), including a raw `LoadFile` path.

## 4. Interfaces and contracts

- **Service acquisition contract**: `EngineServices::GetService<TService>(name)` requires a default-constructible `TService` with a private constructor and `friend class EngineServices` (`EngineServices.h:82-94`; pattern repeated in every service header, e.g. `Jobs.h:118-124`, `Profiler.h:166-172`). Returning a reference is unconditional; after `ShutdownAll` it silently constructs a new instance (`EngineServices.cpp:96-105`).
- **Config contract**: keys are dotted paths, array elements via `[n]` (`Config.cpp:17-89`); typed getters return empty/zero and report a missing/incompatible key once per file+key (`Config.cpp:195-274`); `Has` returns false for YAML null (`Config.cpp:210-214`). There is no schema file, no version field, and no reload notification.
- **Settings contract**: `EngineSettings` fields are zero/false-initialized structs and `Load` treats an empty string as a missing required string (`EngineSettings.cpp:32-44`); the key list spans window/graphics/physics/camera/time/jobs/logging/scripting/render/automation (`EngineSettings.cpp:76-177`).
- **YAML subset contract**: single document, 2-space block indentation, block mappings/sequences, plain/quoted scalars, hash comments, empty `[]` / `{}`, one optional `---`; no anchors/aliases/tags/flow collections/multi-doc; values capped at 65,536 nodes and 32 nesting levels; errors carry a line number (`YamlReader.h:24-41`, `YamlReader.cpp:138-146,204-229,297-352,699-841`).
- **JSON contract**: read-only parser, one document, 32-level depth cap, errors report a byte offset, no writer exists (`JsonReader.h:102-115`, `JsonReader.cpp:203-211,445-503`). Its only in-tree consumer is shader-container metadata (`World/Src/ShaderContainer.cpp:116`).
- **File I/O contract**: whole-file only; failures return false/0 with an empty output; read errors are not truncated results (`FileSystem.h:34-65`, `FileSystem.cpp:19-148`). Platform spellings (`fopen_s` vs `fopen`) are confined to `PlatformMisc::OpenFileForReading` (`PlatformMisc.cpp:93-113`).
- **Path contract**: `VspPathBuilder` keeps a drive/UNC prefix and folds dot and dot-dot while appending; an empty base or more than 16 components yields an unusable (empty) path (`VspPathBuilder.h:40-96`, `VspPathBuilder.cpp:52-229`).
- **Window contract**: pure-virtual `Destroy/GetProperties/GetNativeWindowHandle/GetClientSize/SetEventCallback/Update/SetDisplayMode/GetDisplayMode` plus static factory registration (`Window.h:64-113`). No resize callback object, no DPI-awareness API, no surface/preferred-format contract (renderer owns that).
- **Log contract**: `LogBackend::WriteLogEntry(level, tag, line)` receives a fully formatted line without newline; backend lifetime is borrowed (`LogBackend.h:26-72`). `OutputDevice` adds `SaveToFile` for deferred (release) logging (`OutputDevice.h:36-41,100-128`). Devices are addressable by stable name through `OutputDeviceRegistry` (`OutputDevice.h:140-160`).
- **Platform contract**: 30 static functions covering executable/module handles, environment variables, file system, DLL loading, cursor/focus/raw input, window message injection, debug output, error prompt, process termination, elapsed ms, thread/process ids (`PlatformMisc.h:19-166`), plus an instance `HighResolutionTimer` (`PlatformMisc.h:176-187`).
- **Cross-boundary consumption**: Interop exports read `Time` (`Interop/Src/NativeExport.cpp:216-261`), `Application` (`:337-370`), `InputManager` (`Interop/Src/Input.cpp:14-135`), `Config` (`Interop/Src/ConfigExport.cpp:39-81`), and `Profiler` snapshots (`Interop/Src/ProfilerExport.cpp:20-61`). These are the Core services the managed layer can observe.
- **Object model / reflection**: `Vsp::Object` is an optional base with a virtual destructor only (`VspObject.h:15-20`); no class registration, no type ids, no serializer hooks, no RTTI-based dispatch in Core. Callables are type-erased through `Callback` / `UnicastDelegate` / `MulticastDelegate` carved from a private `Allocator` (`Callback.h:13-70`, `Delegate.h:24-40`).

## 5. Threading, lifetime and ownership

- **Thread model**: one frame thread owns all Core services. `EngineServices` records the creating thread id and logs (once per service) any first lookup from another thread, but performs no synchronization on the service object itself (`EngineServices.cpp:108-130`). The service objects expose no locks and no thread-affinity checks of their own: the once-per-service log line is the only observable consequence of a foreign-thread lookup.
- **Job system**: `JobSystem` starts between 1 and 16 `std::thread` workers (`hardware_concurrency()-1` when 0), a fixed-capacity FIFO ring of 4096 worker jobs and a second 4096-slot main-thread queue, mutex + two condition variables, and one `std::thread::id` main-thread marker (`Jobs.cpp:26-178,198-274`). `Submit` / `SubmitMainThread` are safe from any thread; `PumpMainThread(64)` drains the main queue; `WaitForAll` on the main thread pumps with 1 ms waits, on other threads blocks on the condition variable (`Jobs.cpp:349-472`). Shutdown from a non-owner thread detaches workers and intentionally leaks the state (`Jobs.cpp:285-313`).
- **Actual threading use**: `JobSystem::Initialize` is called once (`EngineHost.cpp:393`) and `PumpMainThread` once per frame (`Engine.cpp:556`); `Submit`, `SubmitMainThread`, `WaitForAll` and the observer counters have **no call sites** in the repository (grep over `Engine/Source` finds only definitions, plus unrelated managed `Submit()` methods). The workers started at startup never execute user work.
- **Other threads**: no other `std::thread` construction exists in the runtime; the only atomics in the repo are in `Programs/HLSLCC` (`DxcCompilerApi.cpp:248`). There is no render thread, IO thread, or worker thread owned by Core/Platforms.
- **Synchronization primitives in Core**: `EngineServices` table mutex (`EngineServices.cpp:26`), `Log` recursive mutex around backends/history (`Log.cpp:44,235-286`), `Profiler` mutex around frame accumulators and zone registry (`Profiler.cpp:62`), `JobSystem` queue mutex/CVs. `Application`, `Viewport`, `Config`, `InputManager` have no locks.
- **Lifetime/ownership**: the registry owns every service object and destroys them LIFO in `ShutdownAll` (`EngineServices.cpp:162-181`); the log owns a default `DebugOutputDevice` and adapter when no backend is registered (`Log.cpp:57-65,243-246`); `OutputDeviceRegistry` owns the Debug/Console devices and borrows registered devices (`OutputDevice.cpp:154-166`); `WindowHost` owns the `Window` via `unique_ptr` (`Runtime/Engine.Native/Src/WindowHost.cpp:46`); `Application` / `Viewport` / crash-log dir / window factory are function-local statics with process lifetime (`Application.cpp:12-57`, `Viewport.cpp:9-12`, `ErrorHandling.cpp:25-29`, `Window.cpp:14-18`).
- **Profiler lifetime**: bounded POD tables allocated in `Initialize` (`Profiler.cpp:185-203`), a 64-entry `thread_local` zone stack per thread (`Profiler.cpp:164-167`), snapshot copy under lock (`Profiler.cpp:371-401`).
- **Teardown order** (concrete): managed instances, script backend, profiler, job system, log backends, all services (reverse creation), platform unregister (`EngineHost.cpp:494-524`). Core's own destructors are secondary because the host performs explicit shutdown; a `JobSystem` / `Profiler` destructor also calls `Shutdown` as a backstop (`Jobs.cpp:186-189`, `Profiler.cpp:175-178`).

## 6. Build products and wiring

- `Core.lib` and `Platforms.lib` are static libraries written to `Engine/Intermediate/Object/<Config>_x64/lib`; only non-static targets land in `Engine/Binaries/<Configuration>` (`MSBuild/VspEngine.props:78-80,112-114`).
- Both projects import `MSBuild/VspEngine.props` (`Core/Core.vcxproj`, `Platforms/Platforms.vcxproj`), which provides C++20, C11, UTF-8 source handling, conforming mode, warning level 3, `ExceptionHandling Sync`, no PCH, and the Debug/Release CRT choice (`VspEngine.props:129-144,164-193`).
- Both projects define `ENGINE_ENABLE_PROFILER=1` and `U_STATIC_IMPLEMENTATION`; every other native runtime project defines `ENGINE_ENABLE_PROFILER=1` too, so the profiler is compiled in across the image (`Core/Core.vcxproj:70`, `Runtime/Engine.Native/Engine.Native.vcxproj:70`, etc.).
- Core also lists the ICU and fmt include directories (`Core/Core.vcxproj`), although no Core source file includes ICU or fmt and `RuntimePCH.h:1-11` contains no third-party include or define; the include paths are unused configuration.
- Platforms links/uses `user32`, `gdi32`, `shell32`, `ole32`, `advapi32`, `dbghelp` only on Windows (`Platforms/CMakeLists.txt:6-8`, historical CMake); the MSVC path gets the system libs from `Runtime/Engine.Native/Engine.Native.vcxproj`.
- The final native image links `Core.lib` and `Platforms.lib` explicitly alongside all other runtime libs (`Runtime/Engine.Native/Engine.Native.vcxproj`).
- **CMake coverage is asymmetric**: 16 other runtime module directories under `Engine/Source/Runtime` contain a `CMakeLists.txt` (verified by glob), Platforms among them, but `Engine/Source/Runtime/Core/CMakeLists.txt` does not exist. The CMake path therefore cannot define the `VspCore` target on which `VspPlatforms/CMakeLists.txt:1` and the other modules' `DEPENDS VspCore` rely.
- There is no export header and no DLL boundary in either project (`RUNTIME_API` empty, `Defines.h:16`); both are linked into `Engine.Native.dll`, the only native shared library (owned by the startup analyst).

## 7. Key implementation details

- **Allocation strategy**: `ArrayList` owns an `Allocator` per instance, not a global heap override. `Allocator` routes payloads by size: up to 1024 B to a 13-class pool allocator, up to 64 KiB to a chained-block linear allocator, larger to direct system allocations (`Allocator.h:258-328`). Pool slabs, linear blocks and direct blocks get their raw memory from the pluggable `Vsp::IMemoryBackend` seam (`Core/Memory/MemoryBackend.h`: `Allocate(nSizeInBytes, nAlignment)`, `Free`, `GetName`; `GetMemoryBackend()` returns the backend new allocators capture, and `SetMemoryBackend(IMemoryBackend*)` installs a runtime override, returning the previous one, with `nullptr` restoring the built-in default). The built-in default is oneTBB's scalable allocator (tbbmalloc): `TbbMallocMemoryBackend.cpp` is the only translation unit that includes `<oneapi/tbb/scalable_allocator.h>` and calls `scalable_aligned_malloc` / `scalable_aligned_free`; no public header exposes tbbmalloc, and `MSBuild/VspEngine.props` links its import library and stages its DLL with the run output. `PoolAllocator`, `LinearAllocator` and `SystemAllocator` capture the active backend at construction (per-instance pinning), so a later `SetMemoryBackend` only affects allocators created afterwards and existing allocations remain freeable through the backend they captured; a runtime-installed backend must outlive those allocators. `PortableMemoryBackend.cpp` is the `std::malloc`/`free` (over-aligned) portability fallback, selected with the MSBuild property `VspMemoryBackend=Portable` (default `TbbMalloc`; the portable build does not link or stage tbbmalloc and leaves the allocator front-end unchanged). Every allocation has a 16-byte header carrying payload size and backend id so `Free` is O(1) (`Allocator.h:10-33`). A contiguous mode (`Allocator::CreateContiguous`) serves everything from one block chain (`Allocator.h:270-271`, `ArrayList.h:41-44`). Array growth is geometric (x1.5 + 8), relocates, and on failure returns a never-owned static fallback element after `DEBUG_BREAK` (`ArrayList.h:176-182,289-321`). No allocation tracking, leak reporting, or global `operator new` override exists; `new`/`delete` are used directly for services and `std::nothrow` for jobs/profiler state (`Jobs.cpp:209`, `Profiler.cpp:194`).
- **Memory helpers are stubs**: `Templates/Memory.h:7-19` declares `ScopedPtr` and `RefPtr` with no members/behavior; there is no ref-counted pointer in Core.
- **String model**: `String` content is UTF-8 bytes held in `StringWrapper<char>`, which stores an `ArrayList<char>` with a permanent NUL terminator (`String.h:56-124,400-403,588-604`). UTF-16/32/wide conversions are explicit and malformed input becomes U+FFFD (`String.h:497-518`); the only `malloc` / `free` in Core strings are the temporary transcode buffers (`String/String.cpp:116-124,153-161`). Hashing is FNV-1a over UTF-8 bytes (`String.h:585-586`).
- **Formatting**: `VspFormat` is a home-grown brace scanner plus a `VspFormatter<T>` customization point supporting strings, bools, integrals, floats, pointers and custom types, with hex and fixed-float specs and argument indices (`String/StringFormat.h:19-95`); no fmt or std::format dependency remains in the built code.
- **Math**: value types are aggregate/constexpr; `Matrix4x4` is column-major with translation at elements 12..14 and Vulkan clip conventions (`Matrix4x4.h:14-31`); `Simd.h` exposes elementwise 4-lane kernels with SSE2 intrinsics when available and identical C++ loops otherwise, never taking `__m128` in a signature (`Simd.h:32-141`). `Vector3` / `Vector2` copy into a padded local before a kernel because they are smaller than 16 bytes (`Vector3.h:19-33`). Singular operations return a zero/identity value and log an error (`Matrix4x4.cpp:22,80,120,142,162,292`, `Quaternion.cpp:49,70,169,212`). `Mathf::Epsilon` is `std::numeric_limits<float>::min()` and `s_approxEpsilon` is 8x that (`Mathf.cpp:11-12`), so `Approximately` near zero reduces to the 1e-6 relative term (`Mathf.cpp:262-265`). `Mathf`'s default-argument overloads fetch `Time::Get().GetDeltaTime()` internally (`Mathf.cpp:195-237`).
- **Config/YAML parser architecture**: two passes. `BuildLines` turns NUL-terminated UTF-8 text into a vector of significant lines (strips BOM, rejects tabs and odd indentation, strips trailing comments outside quotes, accepts one document marker, rejects multi-doc) carrying 1-based line numbers (`YamlReader.cpp:699-841`); then an indentation-driven recursive-descent parser builds `YamlValue` mappings/sequences/inline scalars with depth and node-count limits and line-numbered errors (`YamlReader.cpp:111-124,138-146,204-352`). Typed reads accept quoted numbers and reject words (`YamlValue.cpp:122-212`). `YamlWriter` is the inverse, always block style, insertion-order members, prefixed by a fixed notice line (`YamlWriter.cpp:288-335`). JSON is a separate cursor-based recursive-descent parser with byte-offset errors and a 32-depth cap, reader only (`JsonReader.cpp:183-211,203,445-503`); `JsonValue` duplicates `YamlValue`'s enum/member layout (`JsonReader.h:30-99` vs `YamlValue.h:33-117`).
- **Logging backends/output devices**: `Log` formats one line with level, elapsed milliseconds, tag and message, appends it to a bounded (64-entry) history, fans it out to borrowed `LogBackend` objects, and auto-installs a debugger backend if none is registered; a Fatal entry additionally emits the full crash report text (`Log.cpp:235-286`). Devices: Debug device calls `OutputDebugStringA`, Console device writes to stdout, File device appends via `fopen_s("ab")`, Memory device keeps a bounded in-memory buffer (newest 1 MiB, byte-trimmed) that can be saved on demand (`OutputDevice.cpp:18-148`).
- **Error/assert handling**: the failure convention is log plus return empty/zero/false, expressed by `VSP_RETURN_EMPTY` / `VSP_RETURN_VOID` (39 in-tree call sites plus the macro definition) and `VSP_LOG_ERROR` (`ErrorHandling.h:80-93`). `ProcessFailedExit` logs Fatal, flushes, saves the memory log to a crash file, shows a modal message box unless disabled, then calls `ExitProcess(1)` (`ErrorHandling.cpp:40-128`, `PlatformMisc.cpp:658-687`). It is the only hard-kill path and it has no production caller: `VSP_FATAL_ERROR` is never used, only defined (`ErrorHandling.h:84-85`), while `ProcessFailedExit`'s only callers are its own overload (`ErrorHandling.cpp:130-133`). In debug builds `DEBUG_BREAK()` is `__debugbreak()`; in release it compiles to nothing (`Defines.h:18-27`), which is the only assert-like mechanism besides container range checks.
- **Window/OS specifics**: WNDCLASSEXW registration with icons from resource ids 105/101 and no background brush; three initial display modes (windowed centred on the primary work area, borderless monitor-sized, exclusive fullscreen via `ChangeDisplaySettingsExW` with borderless fallback) (`WindowsWindow.cpp:92-246`). Runtime mode switching saves `WINDOWPLACEMENT` state and restores desktop display mode on leaving fullscreen and on destroy (`WindowsWindow.cpp:294-590,248-267`). Message handling coalesces drag-resize: `WM_ENTERSIZEMOVE` suppresses intermediate sizes and `WM_EXITSIZEMOVE` reports the settled client size (`WindowsWindow.cpp:660-729`); `WM_DISPLAYCHANGE` is forwarded as a resize (`:776-792`); a locked-cursor window is hidden and recentred per frame, with focus gating (`InputManager.cpp:133-184`); raw input registers mouse AND keyboard devices (`PlatformMisc.cpp:600-640`) but the input message handler forwards only non-absolute relative mouse deltas (`WindowsWindow.cpp:844-894`).
- **Input state**: fixed 256-key / 8-button arrays with down/pressed/released triples, per-frame edges plus delta/wheel cleared by `EndInputFrame`, a 64-slot typed-character ring that drops new characters when full, raw-input capability flag and fallback to cursor-derived delta, scripted-mouse position ring (capacity 4) and engine-recentre detection, and cursor locking that requires focus + host policy + requested Locked mode (`InputManager.h:36-269`, `InputManager.cpp:25-184,420-536,612-635`).
- **Profiler data model**: 64 named zones max, 48-byte inline names, per-frame accumulators (call count, total/min/max ns) published as a plain `ProfilerFrameSnapshot` POD (frame index, frame ms, zone array, complete-frame flag) that Interop blits as-is; zone names are registered on first use and handles are index+1, stable for the session; nesting uses a 64-deep thread-local stack and mismatched `EndZone` calls are ignored (`Profiler.h:40-199`, `Profiler.cpp:40-167,285-365`).
- **Time model**: `AdvanceFrame` applies fixed-step override, time scale, NaN/negative guard and the configured stall clamp, and updates unscaled/scaled elapsed time, frame count and smoothed FPS; a separate fixed clock is advanced once per simulation step and reset with the frame clock; `Time` reads its policy from `EngineSettings` in its constructor, i.e. the service must be created after settings are loaded (`Time.cpp:9-124`).
- **VsfoFormat**: a header-only definition of the `.vsfo` shader container (48-byte header, 324-byte index entries, reflection records, magic 0x4F465356, major.minor 2.1, 4-byte section alignment, `static_assert` sizes); writer is HLSLCC, reader is `World/ShaderContainer` (`VsfoFormat.h:38-245`, `Programs/HLSLCC/VsfoWriter.cpp:267-280`, `World/Src/ShaderContainer.cpp:48-128`).

## 8. Observed gaps and underspecified details

**G-CORE-01 — Core has no CMake target.** `Engine/Source/Runtime/Core/CMakeLists.txt` is absent while 16 other runtime module directories (including Platforms) have one (glob over `Engine/Source/Runtime/**/CMakeLists.txt`), and `Platforms/CMakeLists.txt:1` plus every `DEPENDS VspCore` reference requires the missing target. Impact: a CMake configure/build of the runtime cannot succeed; only the VS project graph is complete.

**G-CORE-02 — The job system has no clients.** `JobSystem::Submit`, `SubmitMainThread`, `WaitForAll` and all observer counters are never called (grep over `Engine/Source` returns only definitions/headers; `Jobs.cpp:349-472,478-511`). Only `Initialize` (`EngineHost.cpp:393`) and `PumpMainThread` (`Engine.cpp:556`) are called. Impact: N worker threads are created and parked for every run; there is no parallel workload, hence no determinism/threading validation of the pool.

**G-CORE-03 — The profiler is never instrumented.** No `VSP_PROFILE_SCOPE` / `VSP_PROFILE_FUNCTION` / `ProfileScope` use exists outside `Profiler.h:202-207`; the only calls are `BeginFrame` / `EndFrame` (`Engine.cpp:555,753`) and Interop snapshot reads. Impact: every published frame has zero zones regardless of `ENGINE_ENABLE_PROFILER=1`; the profiler UI can only show an empty frame.

**G-CORE-04 — The fatal-error path is unreachable.** `VSP_FATAL_ERROR` has no call site; `ProcessFailedExit` is called only by its own string overload (`ErrorHandling.cpp:130-133`). The crash prompt, Fatal history dump, and release `MemoryOutputDevice` save therefore never execute from engine code. All real failures are return-empty errors. Impact: a "fatal" is by convention only; a corrupt shader/device/window failure cannot end the process through the documented path.

**G-CORE-05 — The service registry cannot shrink and silently resurrects.** `EnsureServiceEntry` always allocates a new entry and appends it (`EngineServices.cpp:62-89`); entries are never freed; no lookup/removal by name exists. After `ShutdownAll`, any lookup constructs a fresh service while `HasShutDown` stays true and shutdown has already passed (`EngineServices.cpp:91-106,208-211`). A service whose construction failed stays in the table marked destroyed and is retried on every subsequent lookup. Impact: use-after-shutdown is hidden instead of reported; late services leak past the documented teardown point; the diagnostic service name cannot be used to address a service.

**G-CORE-06 — Window geometry is stored in four unsynchronized places.** `WindowHost` keeps its own size/position/focus (`Runtime/Engine.Native/Src/WindowHost.cpp:84-122`), `GameEngine::Impl` keeps window width/height (`Engine.cpp:48-49,129-136`), `Application` keeps title/size/position/focus statics (`Application.cpp:12-57`), `Viewport` keeps window/backbuffer extents (`Viewport.cpp:9-12`). `Application::PublishWindowSize` is only called from the per-frame client-size poll (`Engine.cpp:401-406,731-733`), not from `WindowHost::OnWindowResize`, which merely stores and logs (`WindowHost.cpp:84-97`). Impact: between a resize message and the next frame the four mirrors disagree; any code reading `Application` / `Viewport` from an event handler sees stale values.

**G-CORE-07 — Win32 destroy/close handling is defective.** The `WM_DESTROY` / `WM_QUIT` handlers call `::CloseWindow(hWnd)` on a window that is already being destroyed and fire `WindowCloseEvent`; the `WM_QUIT` case is unreachable because `WM_QUIT` is never dispatched to a window procedure; `WM_CLOSE` only calls `PostQuitMessage(0)` and does not emit `WindowCloseEvent` (`WindowsWindow.cpp:644-658`). `WindowHost::OnWindowClose` therefore clears its run flag from `WM_DESTROY` (`WindowHost.cpp:119-122`). Impact: the close path depends on destroy order, has a dead case label, and calls a window API that does not belong in the destroy path instead of reporting the close through the documented event.

**G-CORE-08 — Raw keyboard is registered but discarded.** `PlatformMisc::SetRawInputEnabled` registers both a mouse and a keyboard `RAWINPUTDEVICE` (`PlatformMisc.cpp:613-633`), yet the input message handler drops every non-mouse raw event and resolves modifier sides from key-down scan codes instead (`WindowsWindow.cpp:869-894`, `:34-55`). Impact: keyboard device registration is dead capability; the advertised raw-input path cannot produce keyboard events, and `IsRawInputAvailable` reports a generic true.

**G-CORE-09 — Two different definitions of "focused".** `PlatformMisc::IsWindowFocused` requires the window to be the active window and to hold focus (`PlatformMisc.cpp:454-479`), while `CentreCursorInWindow` requires the window to be the foreground window (`PlatformMisc.cpp:521-539`). `InputManager::ApplyCursorMode` uses the first to decide the lock (`InputManager.cpp:140-141`) and then calls the second to recentre (`InputManager.cpp:73-87`). Impact: the pointer can be reported locked while recentring silently refuses, so a mouse-look frame can accumulate a delta that is never reset.

**G-CORE-10 — Math helpers are numerically surprising and time-coupled.** `Mathf::Epsilon` is the smallest normal float (`Mathf.cpp:11-12`), so `Approximately(a,b)` near zero degenerates to the 1e-6 relative test (`Mathf.cpp:262-265`). The three `SmoothDamp` / `SmoothDampAngle` default-delta overloads call `Time::Get()` internally (`Mathf.cpp:195-237`), making a stateless math header depend on a live engine service. Impact: callers get framework-dependent math; calling it before `Time` is constructible creates the service early (and after shutdown revives it, see G-CORE-05).

**G-CORE-11 — Config/serialization layer is duplicated and weakly validated.** `YamlValue` and `JsonValue` are parallel near-copies (same Type enum, scalar fields, member arrays, fallback accessors): `YamlValue.h:33-117` vs `JsonReader.h:30-99`; JSON has no writer, YAML has reader+writer. `EngineSettings::Load` requires `physics.collider.defaultShape` three times into the same field (`EngineSettings.cpp:119-121`). `Config::LoadFile` is exported to managed code (`Interop/Src/ConfigExport.cpp:81`), so post-startup documents bypass the typed validation the startup path enforces. Impact: multiple sources of truth for document semantics; duplicate missing-key reports; runtime configs that never passed `EngineSettings::Load`.

**G-CORE-12 — The shader container format is duplicated in tool and runtime.** `Core/Public/Core/VsfoFormat.h` and `Programs/HLSLCC/VsfoFormat.h` are 245-line copies (content-identical apart from line endings and one differing comment reference), each compiled into its own binary; the runtime reader includes the Core copy (`World/Public/World/ShaderContainer.h:10`) while the writer includes its local copy (`Programs/HLSLCC/VsfoWriter.cpp:7`). Impact: a format change can be applied to one side only, silently breaking the build artifact consumed at load time; the static asserts protect layout but not divergence.

**G-CORE-13 — Public surface contains dead or stub APIs.** `Templates/Memory.h:7-19` declares empty `ScopedPtr` / `RefPtr`; `String/StringConv.h` is a bare pragma-once file and its `.cpp` is empty yet both are compiled into Core (`Core/Core.vcxproj`); `VspObject` is a base nothing in Core requires (`VspObject.h:15-20`); `VsfoFormat.h` lives in Core although Core never reads a container (its readers are World/HLSLCC); the crash-prompt toggle, device save-to-file, and the non-Windows branch of the high-resolution timer have no first-party callers. Impact: headers and link tables advertise capability that does not exist; dead TUs increase build and review surface.

**G-CORE-14 — Exception and third-party build contract does not match the code's assumptions.** `ErrorHandling.h:8-42` describes a runtime built with exceptions disabled and `_HAS_EXCEPTIONS=0`; the shared props set `ExceptionHandling Sync` (`/EHsc`) for every native project (`MSBuild/VspEngine.props:136`), both Core projects define only `ENGINE_ENABLE_PROFILER` / `U_STATIC_IMPLEMENTATION` (`Core/Core.vcxproj`, `Platforms/Platforms.vcxproj`), and `Jobs.cpp:243-253` catches `std::system_error`. Core also keeps ICU/fmt include directories that no Core source includes and that the PCH does not reference (`Core/Core.vcxproj` vs `RuntimePCH.h:1-11`). Impact: "never throws" is a code convention with no compiler enforcement; a stray exception in container/callable paths would unwind into code written as if it could not.

**G-CORE-15 — Core has an undeclared link dependency on Platforms (layering inversion).** `Core/Public/Core/PlatformMisc.h` declares the façade and Core code calls it 23 times (the remaining mentions are comments; e.g. `EngineServices.cpp:78,119`, `FileSystem.cpp:23,117,127`, `InputManager.cpp:77,107,140`), while the only implementation is `Platforms/Src/PlatformMisc.cpp` under `#if VSP_PLATFORM_WINDOWS` (`:9-13`). `Core/Core.vcxproj` declares no project reference/dependency on Platforms; the cycle is resolved only because `Runtime/Engine.Native/Engine.Native.vcxproj` links both. `PlatformMisc` also carries window-message injection and process termination (`PlatformMisc.h:77-96,139-145`), which are host/test concerns rather than platform primitives. Impact: Core cannot be linked/tested standalone; the "platform module" boundary exists in the include graph but not in the build graph.

## 9. f1-relevant facts

- **LaunchWindows / PreInit**: no Core or Platforms equivalent. There is no `PreInit` function, no environment setup, and no native-library load in the Core startup path; `Platforms::Register` is the only pre-init call (`EngineHost.cpp:389`). Environment-variable and DLL-loading primitives exist but are generic: `PlatformMisc::SetEnvironmentVariableValue` / `GetEnvironmentVariableValue` (`PlatformMisc.cpp:65-87`) and `NativeApi::LoadNativeLibrary` / `GetNativeProcAddress` over `LoadLibraryW` / `GetProcAddress` (`NativeApi.h:16-28`, `PlatformMisc.cpp:289-329`).
- **InitProfiler**: present as `Profiler::Get().Initialize()` called by the host at init step 5 (`EngineHost.cpp:403-406`). It only allocates tables; no init-time instrumentation exists (G-CORE-03).
- **InitThreadPool**: present and name-matched: `JobSystem::Get().Initialize(EngineSettings::Jobs.uWorkerCount)` at init step 3 (`EngineHost.cpp:392-398`, `Jobs.cpp:198-274`). It has no submitters (G-CORE-02).
- **InitWorkThread**: absent. There is no dedicated work thread; `JobSystem` is the only thread creator and its main-thread queue is drained by the frame thread (`Jobs.cpp:412-438`, `Engine.cpp:556`).
- **InitInputAndRawInput**: absent as an init function. Input is a lazily-created service; the window handle and cursor-lock policy are injected by `GameEngine::Initialize` (`Engine.cpp:408-420`), and raw input is switched on later through `InputManager::SetRawInputEnabled` (reachable from ScriptBackend, `ScriptBackend/Src/CSharp/Exports/Input.cpp:106`). The per-frame equivalent of f1's ProcessInputAndRawInput is the Win32 message pump inside the frame window (`WindowsWindow.cpp:269-277`, `Engine.cpp:568-569`).
- **InitRender / InitRenderThread / SubmitToRenderThread**: no render thread is created in Core or Platforms; `std::thread` appears only in `Jobs.cpp:59,245`. Rendering submission is owned by Render/RHI (see the graphics module document); the only Core interaction is `RenderCore::BeginFrame` / `EndFrame` ordering (`Engine.cpp:91,582`).
- **Loop**: no Core loop. The loop is the host's `EngineHost_Tick` to `GameEngine::TickFrame` (`EngineHost.cpp:458-466`, `Engine.cpp:544-756`). f1's UpdateTime maps to `Time::AdvanceFrame(TickFrameTimer())` inside script update (`Engine.cpp:148,111-114`); f1's PhysicsUpdate fixed-step accumulation uses Core's fixed clock (`Engine.cpp:179-195`); TryMultiThreadUpdate has no Core/Jobs implementation because no jobs exist.
- **Shutdown / RequestAppExit / AppExit**: `Application::RequestExit` only clears a run flag (`Application.cpp:106-109`) and `GameEngine::RequestExit` sets its own flag then forwards (`Engine.cpp:777-784`); the actual process exit is the launcher's path (startup module). `ProcessFailedExit` / `PlatformMisc::TerminateProcess` is the only hard termination and is uncalled (G-CORE-04). `EngineHost_Shutdown` performs the ordered teardown listed in section 5 (`EngineHost.cpp:468-525`).
- **Artifact names vs f1**: Core/Platforms produce static libraries `Core.lib` / `Platforms.lib`, not any f1 artifact; there is no `Engine.Native.dll` in this tree — the single native shared library is `Engine.Native.dll` (`Runtime/Engine.Native/Engine.Native.vcxproj`, and the startup document). f1's LoadEngineManagedLibraryFromLibraryList has no Core counterpart; the managed host layout/bootstrap contract exists only as `ScriptBackendSettings` keys read from the `scripting` section of `engine.yaml` (`EngineSettings.h:146-153`, `EngineSettings.cpp:157-162`), consumed by `ScriptBackend`'s .NET host (`ScriptBackend/Src/CSharp/Host/DotnetHost.cpp`).
- **Reference-structure mismatch**: f1's PreInit/Init split has no as-is analogue: Core has no phase functions at all. The nearest existing seams for a future split are `Platforms::Register`, `JobSystem::Initialize`, `Profiler::Initialize`, `Config::LoadFile` plus `EngineSettings::Load`, and `InputManager::SetCursorWindowHandle` — all currently called inline from the host's single `EngineHost_Initialize` (`EngineHost.cpp:327-451`).
