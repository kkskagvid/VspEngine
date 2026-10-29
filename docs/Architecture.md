# VspEngine Architecture

This document describes the module design the repository now implements. It is
the reference for where code belongs, what may depend on what, and how a run is
assembled.

## 1. Module map

```
Engine/Source/Runtime/
  Core/            logging, math, containers, platform API, errors/exit, events,
                   jobs, profiler API+impl, CPU allocators, time, application state
  Platforms/       implementation of the platform API (window factory, Win32
                   services); registers itself with Core at startup
  RHI/             Device/Buffer/Texture/CommandList interfaces, command
                   recording, shader binding model, GPU allocator API
  VulkanRHI/       Vulkan implementation of RHI (all Vulkan/VMA-style types are
                   Internal/); exposes only CreateVulkanBackend()
  Resource/        resource handles, loading, shader containers, VFS/paths,
                   localisation, serialization
  World/           scene data model: entities, components, transforms, cameras,
                   lights, colliders/bodies, asset objects a scene references
  Physics/         physics implementation (narrowphase, world solver, soft
                   bodies, particles); operates on World data
  UI/              native UI: text shaping, retained layout engine, DrawList,
                   widget command buffer
  Render/          render front end (GraphicsSystem), component views, UIRenderer
  Scripting/
    DotnetHost/    managed runtime host: hostfxr bootstrap, assembly loading,
                   bridge function table; knows no business system
    Interop/       C ABI exports + ScriptHost (scene <-> managed script bridge),
                   handle mapping, callback dispatch
  EngineHost/      EngineHost.dll: aggregation layer, lifecycle orchestration,
                   EngineHost_* C ABI
  Launch/          Launch_Game.exe / Launch_Editor.exe application shells
Engine/Source/Programs/
  HLSLCC/          offline shader compiler
  VspBuildTool/    project build driver
Engine/Source/Runtime/Managed/
  Engine.Managed/          managed base library; the SOLE P/Invoke exit
  Engine.Managed.UI/       UI wrapper (WidgetCommand/LayoutHandle/event dispatch)
  Engine.Managed.Profiler/ optional profiler panel plugin
  Editor/                  Editor.dll (editor main program)
  Tests/                   VspTests.dll
Assembly/                  GameAssembly.dll (user game logic)
```

## 2. Build product

* **EngineHost.dll** is the only dynamic library of the native runtime. It links
  every runtime static library, so Core and every global (service registry,
  logging backends, allocators) exists exactly once.
* **Launch_Game.exe** and **Launch_Editor.exe** are isomorphic application
  shells. They `LoadLibrary("EngineHost.dll")`, resolve the six
  `EngineHost_*` functions, read a manifest, and own the main loop.
* The managed assemblies are normal .NET libraries; each has exactly one
  direction of dependency:
  ```
  GameAssembly.dll -> Engine.Managed.UI.dll -> Engine.Managed.dll
  Editor.dll       -> Engine.Managed.UI.dll -> Engine.Managed.dll
  Engine.Managed.Profiler.dll -> Engine.Managed.UI.dll
  ```
  Only `Engine.Managed.dll` declares `DllImport`; it binds to
  `EngineHost.dll`.

## 3. Dependency rules

| Module | May depend on | Must not |
| --- | --- | --- |
| Core | — (third-party ICU/fmt only) | any runtime module; Vulkan headers |
| Platforms | Core | any other module |
| RHI | Core | backend (Vulkan) types |
| VulkanRHI | RHI, Core | expose Vulkan types outside Internal/ |
| Resource | World, RHI, Core | expose VFS/serialization details publicly |
| World | Core | RHI, Render, Physics, resource loading |
| Physics | World, Core | RHI, Resource, Render |
| UI | Core, Resource, RHI | Render |
| Render | World, Resource, RHI, UI, Core | own World data (it only pulls) |
| DotnetHost | Core | any business system |
| Interop | DotnetHost + every business system | be depended on by any module |
| EngineHost | all | be linked by Launch (Launch loads it dynamically) |

The rules are enforced at compile time: every module target exposes only its
`Public/` include directory, while `Internal/` is added `PRIVATE` to that
target. An out-of-bounds include therefore fails the build, not a review.

## 4. Startup and shutdown order

`EngineHost_Initialize` runs the subsystems in dependency order:

```
Core
  -> Platforms (registers the window factory with Core)
  -> Jobs
  -> Event
  -> Profiler (when ENGINE_ENABLE_PROFILER)
  -> RHI (selects VulkanRHI, creates the window + device)
  -> Resource
  -> World
  -> Physics (attached to World)
  -> Render (attaches to World + Resource + RHI + UI)
  -> DotnetHost (hostfxr + bridge table from the first manifest assembly)
  -> Interop (ScriptHost: creates native objects for managed scripts)
  -> managed assemblies (manifest order; every entry after the bootstrap)
```

`EngineHost_Shutdown` destroys them in reverse order. The frame loop is
`EngineHost_Tick`; it returns false when the window closes, the application
asks to exit, or `maxFrameCount` is reached.

## 5. Manifest and C ABI

A run is defined by a manifest next to the executable:

```json
{ "assemblies": [ "Engine.Managed.dll", "Engine.Managed.UI.dll", "GameAssembly.dll" ] }
```

The array is a string list; order is load order; `Engine.Managed.dll` must be
first because it is the bootstrap assembly. EngineHost and Launch never
interpret assembly semantics - they pass each path to
`EngineHost_LoadAssembly`. The two manifests are
`Engine/Source/Runtime/Launch/Manifests/game.manifest` and
`editor.manifest`.

The whole boundary is the C ABI in
`Engine/Source/Runtime/EngineHost/Public/EngineHost/EngineHost.h`:
POD arguments, UTF-8 strings owned by the caller, no STL, no exceptions. The
optional automation schedule (synthetic keys/mouse/resize and framebuffer
captures, used by acceptance runs) crosses the same boundary as borrowed POD
arrays and is copied by `EngineHost_Create`.

## 6. Frame and build

One frame (managed render pipeline inside a native frame):

1. `BeginFrame` - input window opens; render command list resets; profiler frame opens.
2. Window messages are pumped (input events -> InputManager).
3. Managed scripts update, physics runs its fixed steps, jobs pump.
4. The managed frame driver records the frame through the wrapped RHI.
5. The backend submits/presents; `OnLateUpdate` runs; capture hooks run.
6. Resize handling, `EndFrame`, profiler frame closes.

### Building

```
cmake -S . -B Build -G "Visual Studio 18 2026" -A x64
cmake --build Build --target Launch_Game --config Debug
```

Output is staged into `Engine/Binaries/<Config>/`:
`EngineHost.dll`, `Launch_Game.exe`, `Launch_Editor.exe`, the managed
assemblies, `game.manifest`/`editor.manifest`, `Launch.runtimeconfig.json`,
`Resource/`, `Shaders/` and the game's content directories. Run
`Launch_Game.exe --frames N` for a deterministic smoke run.

CMake options:

* `ENGINE_ENABLE_PROFILER` (default ON) - build the profiler API + managed profiler.
* `ENGINE_BUILD_TESTS` (default ON) - build VspTests.
* `ENGINE_BUILD_PROGRAMS` (default OFF) - build HLSLCC / VspBuildTool.
## 7. Implementation notes

### Bootstrap contract

The manifest only carries assembly paths, so the managed bootstrap type is a
fixed contract rather than a hardcoded assembly list: the FIRST manifest entry
must export `VspEngine.NativeBridge.GetBridgeFunctionTable`
(`[UnmanagedCallersOnly]`). `DotnetHost` loads that first assembly with
hostfxr and resolves the table; every further manifest entry is loaded through
slot 8 of the table into the same AssemblyLoadContext. EngineHost and Launch
never name a game, editor or engine assembly themselves.

### Known deviations from the ideal dependency table

These are deliberate, documented trade-offs of the current implementation:

1. **Resource -> World.** The scene's asset objects (Mesh, Material, Shader)
   are native scene data in this engine, so Resource depends on World while it
   loads them. World itself depends only on Core and never touches RHI,
   rendering or resource loading.
2. **Managed IMGUI still renders through Engine.Managed's RHI wrappers.** The
   native UI module now owns the retained layout engine, the DrawList, the
   WidgetCommand buffer, the event router and the C ABI
   (`VspLayout_*` / `VspUI_*`), and `Engine.Managed.UI` exposes the matching
   managed wrapper (`LayoutHandle`, `WidgetCommandBuffer`, event dispatch,
   `VspEngine.UI.NativeUi`). Migrating every existing IMGUI widget onto the
   WidgetCommand path is a follow-up; the old path still goes through the SINGLE
   P/Invoke exit in Engine.Managed, so the boundary rule is intact.
3. **UIRenderer is available but not yet called by the managed frame driver.**
   `VspRender::UIRenderer` renders a DrawList into an already-open render pass.
   The managed pipeline creates its UI shader/pipeline from its own shader
   assets; wiring `UIRenderer::Render` into it is a follow-up.
4. **GPU allocator: buffers only.** `IGpuAllocator` is implemented by
   `VulkanGpuAllocator` (block suballocation, coalescing) and used by the
   buffer path with a dedicated-memory fallback; images still allocate their
   memory dedicated.
5. **HLSLCC/VspBuildTool** are built by CMake when `ENGINE_BUILD_PROGRAMS` is
   ON (the default) but are not linked into the runtime.