# VspEngine

VspEngine is a Windows x64 game engine written in C++20 with a C# (.NET 10) managed layer and a Vulkan 1.3
renderer. The native runtime is a set of static libraries aggregated into one dynamic library, `Engine.Native.dll`,
which the two launcher executables load dynamically. Managed code runs inside the same process through an embedded
CoreCLR runtime and reaches the engine through a flat C ABI. Shader sources are compiled offline by the project's
own HLSL-to-SPIR-V compiler, and the editor and the game are produced from the same launcher shell, differing only
in the manifest they read.

## At a glance

| Aspect | Implementation |
|---|---|
| Platform | Windows x64, MSVC v145 toolset, C++20, .NET 10 |
| Native binary | `Engine.Native.dll` - the only native shared library; the seven runtime modules are static libraries linked into it |
| Executables | `Launch_Game.exe`, `Launch_Editor.exe` (same source), `HLSLCC.exe` (shader compiler), `BuildTool.exe` (build tool) |
| Managed assemblies | `Engine.Managed.dll`, `Engine.Managed.UI.dll`, `Engine.Managed.Profiler.dll`, `Editor.dll`, `GameAssembly.dll`, `BuildTool.dll`, `VspTests.dll` |
| Rendering | Vulkan 1.3, bindless textures, recorded command list replayed by the Vulkan backend, frames in flight |
| Physics | Fixed-step, single-threaded rigid-body solver over the scene tables |
| UI | Managed retained and immediate-mode UI; the native UI layer contributes FreeType text rasterization |
| Configuration | YAML documents staged next to the executable; required values have no compiled-in defaults |
| Build | `VspEngine.slnx` + `MSBuild/VspEngine.props` (Visual Studio / MSBuild); managed projects use the .NET SDK |

## Repository layout

| Path | Contents |
|---|---|
| `Engine/Source/Runtime/Core` | Process services, configuration, YAML/JSON readers, logging, events, input, jobs, profiler, time, math, strings, containers, platform façade |
| `Engine/Source/Runtime/Platforms` | Win32 implementation of the platform façade and the window class/message pump |
| `Engine/Source/Runtime/RHI` | Backend interface, POD RHI types, frame command list, descriptor/binding contract, GPU allocator interface, the neutral `CreateGraphicsBackend` factory and its private Vulkan backend under `RHI/Internal/RHI/Vulkan` |
| `Engine/Source/Runtime/Renderer` | Backend registry and wrapped-graphics-API forwarding, pipeline builders, mesh filter/renderer component views, and the native retained/immediate UI with FreeType text |
| `Engine/Source/Runtime/Resource` | Scene object tables and components under `Resource/Public/Resource/Scene`, path configuration service, shader asset loader, file/YAML resource façade, localisation |
| `Engine/Source/Runtime/Physics` | Rigid-body simulation and collision detection over the scene tables |
| `Engine/Source/Runtime/ScriptBackend` | Engine-facing seam over the managed runtime, the exported C ABI under `Src/CSharp/Exports`, and the .NET host under `Src/CSharp/Host` |
| `Engine/Source/Runtime/Engine.Native` | `Engine.Native.dll`: the one native image, the `EngineHost_*` C ABI, subsystem lifecycle, window host and frame driver |
| `Engine/Source/Runtime/Managed` | The three managed runtime assemblies: `Engine.Managed`, `Engine.Managed.UI`, `Engine.Managed.Profiler` |
| `Engine/Source/Launch` | The two launchers (`Launch_Game`, `Launch_Editor`), their icons/resources, manifests and runtimeconfig |
| `Engine/Source/Editor` | `Editor.dll`: the editor game module |
| `Engine/Source/Programs` | The tools and libraries beside the runtime: `BuildTool` and `HLSLCC` |
| `Engine/Source/Tests` | The test tree: `VspEngine.Tests.exe` (native checks) and `VspTests/VspTests.dll` (managed suites) |
| `Assembly` | Game project: C# scripts, shaders, UI layouts, locales and project configuration |
| `Engine/Resources` | Engine YAML configuration, HLSL built-in library, runtime shader sources, locales |
| `Engine/Tools` | Build/staging scripts and acceptance harnesses |
| `MSBuild` | The shared native build contract |

## Process and artifact model

A run consists of one launcher process, one native runtime image and a set of managed assemblies staged flat in
`Engine/Binaries/<Configuration>`:

```
Launch_Game.exe / Launch_Editor.exe     (thin shell; links no engine code)
  -> LoadLibrary("Engine.Native.dll")  (the single native image)
       -> 7 static runtime libraries linked in
       -> embedded CoreCLR (nethost + hostfxr, private .NET 10 runtime)
            -> Engine.Managed.dll        (bootstrap + engine view layer)
            -> Engine.Managed.UI.dll     (UI wrapper)
            -> Engine.Managed.Profiler.dll / Editor.dll  (editor run)
            -> GameAssembly.dll          (game run)
```

Two rules define the design. First, there is exactly one copy of every native global: all runtime modules are
static libraries, so logging backends, allocators and the service registry are single instances inside
`Engine.Native.dll`. Second, the launcher links nothing from the engine. Its only build-time dependency is the POD
C ABI header of `Engine.Native.dll`, and it loads the library dynamically.

The launcher shell reads a YAML manifest from its own directory, resolves exactly eight exports
(`EngineHost_Create`, `LoadAssembly`, `Initialize`, `Tick`, `RequestExit`, `SimulateFatalError`, `Shutdown`,
`Destroy`), drives the whole process lifecycle, and owns the main loop. The runtime library never owns the loop on
this path.

The run directory is flat: both launchers, `Engine.Native.dll` and its debug symbols, `HLSLCC.exe`, `BuildTool.exe`,
the managed assemblies, `Launch.runtimeconfig.json`, both manifests, the private .NET runtime and the staged
content directories (`Resource`, `Config`, `Shaders`, `Builtin`, `Ui`, `Locales`, `Assets`, `Project`) and
`vulkan-1.dll`.

## Startup sequence

1. `wWinMain` converts the command line to arguments and calls the launch shell with the manifest name compiled
   into that executable (`game.manifest` or `editor.manifest`).
2. The shell installs an exception filter, resolves its own directory, makes it the working directory, and parses
   the manifest. The manifest is a YAML document whose `assemblies:` sequence is the authoritative, ordered list
   of managed assemblies. The shell does not interpret the names.
3. The shell loads `Engine.Native.dll` (next to the executable first), resolves the eight C ABI functions and builds
   the POD configuration: window size/title, frame budget, fixed delta, cursor/error policy, path-configuration
   override, .NET root/runtime-config overrides, and the optional automation schedule used by acceptance runs.
4. `EngineHost_Create` allocates the host context and copies the configuration. No subsystem is started yet.
5. `EngineHost_LoadAssembly` is called once per manifest entry in order. Before initialization these calls are
   recorded only.
6. `EngineHost_Initialize` runs the native bootstrap:
   - read and validate `VspPaths.yaml` (the only hard-coded file name; it names every other path),
   - load `engine.yaml` into the generic configuration and the typed settings,
   - require the Vulkan backend and apply window/frame overrides,
   - create the log backends and crash-log directory,
   - register the platform layer (the Win32 window factory),
   - start the job-system worker pool,
   - initialize the profiler,
   - resolve the .NET runtime root and `Launch.runtimeconfig.json`,
   - construct and initialize the engine instance.
7. Engine instance initialization: reset the frame clock and fixed delta; run the engine's start-up self-checks
   (shadow matrices, bindless capacities, directional light, window events); create the window and publish it to
   the `Application`/`Viewport` façades; wire input to the window; create and initialize the Vulkan backend and
   register it with the graphics system; publish the backbuffer extent; start the managed runtime.
8. Managed runtime start-up: load nethost from the configured .NET root, resolve hostfxr, initialize it for
   `Launch.runtimeconfig.json`, obtain the assembly-loading delegate, load the first manifest assembly as the
   bootstrap, and fetch the twelve-slot managed bridge table from the configured bootstrap type/method
   (`VspEngine.NativeBridge.GetBridgeFunctionTable`). Then initialize the Interop exports and load every remaining
   manifest assembly, in order, into the same assembly load context.
9. Script initialization: the engine enumerates the concrete `ScriptBehaviour` types across the loaded assemblies,
   creates one instance of each with native GameObject/Transform/Component handles, and calls `OnInit` on every
   instance after the whole scene exists. The game module's `OnGameLoad` is discovered lazily on the first
   script-type query and runs before instance creation. `OnStart` is deferred to each instance's first update.
10. The launcher enters `while (EngineHost_Tick(host)) {}`. Each tick is exactly one frame.

Shutdown is driven by the launcher after the loop: `EngineHost_Shutdown` then `EngineHost_Destroy`, then the DLL is
released. The runtime tears down in reverse order: managed instances and scene objects while the renderer and
managed runtime are alive, managed runtime closure, profiler and job system, log backends, then the service
registry (reverse creation order), then the platform layer.

## Frame architecture

`GameEngine::TickFrame` is the frame. Order matters and is part of the behavior:

1. Open the profiler frame and drain the main-thread job queue.
2. Apply the frame budget (exit after N frames when configured).
3. `BeginFrame`: open the frame command list and the input window.
4. Pump window messages; window/input events update the input state for this frame.
5. Stop early if the window closed.
6. Update scripts: advance the frame clock (wall clock or a configured fixed delta), then for each script instance
   call `OnStart` once and `OnUpdate` every frame.
7. Update physics if automatic simulation is enabled: accumulate frame time, consume 0..N fixed steps, and after
   each step run the scripts' `OnPhysicsUpdate` with the fixed delta. Scripts therefore run before physics, and a
   velocity or force set by a script is consumed by that frame's steps.
8. Render: the managed frame driver records the frame into the native command list and closes it.
9. The Vulkan backend plays the recorded list back, submits and presents on the same thread.
10. Run `OnLateUpdate` (after presentation).
11. Execute scheduled frame captures, then poll for a window resize and apply it to the backend.
12. Close the input window, increment the frame counter, close the profiler frame.
13. Continue unless the window closed, the application requested exit, or the frame budget is exhausted.

The frame is opened and closed by the engine, not by the render pipeline: the frame's command list, input window,
clock and presentation are engine-owned, while the passes recorded into the frame belong to the active managed
render pipeline.

## Threading model

The process runs the engine on one frame thread. Every engine service is owned by the thread that created it, and
the service registry reports (but does not synchronize) a lookup from another thread. As a consequence, scene,
physics, resource, input and rendering state are single-threaded by design.

The only threads the runtime creates are the job-system workers (1-16, default hardware concurrency minus one).
The job system has a FIFO worker queue, a separate main-thread queue drained once per frame, and wait-all
support. In the shipped paths the workers are started but no production subsystem submits jobs; the main-thread
queue pump is the only call the frame makes into it.

There is no dedicated render thread, work thread or physics thread. Managed recording, native playback, submit and
present all happen on the frame thread. The managed layer creates no threads and relies on frame-thread-affine
static buffers. GPU synchronization uses per-frame fences and semaphores; one-time uploads, resource destruction,
readbacks and swapchain recreation currently wait for the device, so resource churn serializes against the GPU.

## Native / managed boundary

There are two directions across the boundary.

Native to managed uses a single twelve-slot table of `[UnmanagedCallersOnly]` function pointers, fetched once from
the bootstrap assembly: create/destroy script instance, enumerate script types, six lifecycle calls
(`OnInit`, `OnStart`, `OnUpdate`, `OnPhysicsUpdate`, `OnLateUpdate`, `OnDestroy`), load assembly, render one
frame, release render-pipeline resources. The slot order is part of the ABI. The remaining manifest assemblies are
loaded through the load-assembly slot into the bootstrap assembly's own `AssemblyLoadContext`, so every module
shares one copy of `Engine.Managed.dll` and one set of engine types. A dependency resolver maps simple assembly
names from the executable directory.

Managed to native is a flat C ABI exported from `Engine.Native.dll`: 472 `Vsp<Feature>_<Verb>` functions grouped by
domain (scene, transform, mesh, material, shader, RHI, physics, camera, light, UI, text, input, time, platform,
logging, configuration, paths, localisation, profiler). The managed side declares them in 23 files, all binding
library `"Engine.Native"` with the C calling convention. Data crossing the boundary is
POD only: 32-bit scene handles, 64-bit UI handles, `GCHandle` pointers for script instances, UTF-8 strings passed
in with a caller-owned NUL-terminated buffer, UTF-8 written out into caller buffers with capacity, and POD structs.
Failures are returned as zero/false/null after a native log line; exceptions do not cross either direction.

Extension points are reflection-discovered rather than registered:

- the manifest selects managed assemblies and their order;
- `IManagedModule.OnLoad` runs per assembly immediately after it loads (the UI wrapper uses it to install its frame
  seam);
- the single concrete `IGameModule` is discovered lazily and receives `OnGameLoad`/`OnGameUnload`;
- every concrete `ScriptBehaviour` subclass becomes one script instance;
- the active render pipeline (`RenderPipeline`/`RenderPipelineManager`) receives the frame;
- the editor discovers one `IEditorPanel` plugin by assembly name;
- scene persistence can be extended through a scene-asset codec.

## Runtime modules

| Module | Responsibility |
|---|---|
| Core | Service registry that owns process singletons and their teardown order; typed settings and dotted-key YAML configuration; logging with pluggable backends and output devices; window/input event types; polled input state; job system; CPU zone profiler; frame/fixed clocks; math, strings, containers and allocator; platform façade declarations. |
| Platforms | Windows implementation of the platform façade, the Win32 window class, display-mode switching and the message pump. It registers the window factory that Core uses. |
| RHI | Backend-agnostic interfaces and POD types, the global frame command list (`RenderCore`), the descriptor-set/binding contract shared with the shader compiler, the GPU allocator interface, and the neutral `CreateGraphicsBackend` factory. The Vulkan backend (instance/device selection, swapchain, render passes, pipelines, descriptor sets, render targets, GPU allocator, command-list playback, submit/present, capture) is private under `RHI/Internal/RHI/Vulkan`, so no public RHI header exposes a Vulkan type. |
| Renderer | Active-backend registry and forwarding of the wrapped graphics API, pipeline-state builders, and the MeshFilter/MeshRenderer component views over Resource scene storage. It also owns the native retained layout tree, immediate-mode command buffer, draw list, FreeType font rasterization and text registry; that native pipeline is present but not driven, because the shipped interface is drawn by managed code. |
| Resource | Nine append-only scene handle tables (game objects, transforms, components, meshes, shaders, materials, cameras, rigid-bodies, colliders) under `Resource/Public/Resource/Scene`. A 32-bit handle encodes kind, slot generation and slot index; stale handles stop resolving instead of aliasing. Scene graph, transform maths, camera projection, directional lights, mesh data, material/shader metadata and collider geometry live here, alongside the path configuration service, shader asset loader and cache, whole-file/YAML resource façade and ICU localisation catalog service. |
| Physics | A simulation that is a view over the scene: gather, integrate, broadphase, narrowphase, sequential-impulse solve, sleep bookkeeping. Persistent motion state lives in scene rigid-bodies; per-step caches live in the physics world and are cleared each step. Contacts are queryable; raycasts are supported. |
| ScriptBackend | Engine-facing seam over the managed runtime: it owns the runtime lifecycle and forwards opaque script-instance calls, hosts the nethost/hostfxr bootstrap under `Src/CSharp/Host`, and contains the entire exported C ABI and the script host under `Src/CSharp/Exports`. |

`Runtime/Engine.Native` composes those seven archives into a runnable process: `Engine.Native.dll` is the one
native image (the eight-function `EngineHost_*` C ABI, subsystem lifecycle, window host and frame driver) and links
all seven archives explicitly with `/WHOLEARCHIVE:ScriptBackend.lib` so the P/Invoke-only exports survive linking.
`Engine/Source/Launch` is the launcher shell (manifest parser, DLL resolution, command line, configuration POD and
the Create/LoadAssembly/Initialize/Tick/RequestExit/SimulateFatalError/Shutdown/Destroy loop), and
`Engine/Source/Editor`, `Programs/BuildTool` and `Programs/HLSLCC` are the
managed/editor/tooling programs. `Engine/Source/Tests/VspTests` holds the registered self-test suites.

## Managed layer

`Engine.Managed.dll` is the engine view layer and the bootstrap assembly. It holds the shared bridge table, the
assembly-load-context loader, script discovery and lifecycle dispatch, the render-frame entry point, the managed
render pipeline and render graph, scene wrappers, serialization, and façades for configuration, input, time,
logging, localisation and resources. Scene wrappers store only a native handle and forward every accessor; the
native scene owns the objects. Release is explicit through `Destroy` methods rather than finalizers.

`Engine.Managed.UI.dll` implements the interface: retained canvases with a YAML layout loader, an immediate-mode
widget layer, a theme, and a UI renderer that batches quads by bindless texture slot and records one dynamic
vertex/index upload plus one draw per batch into the engine frame. It installs its frame and release delegates
through `IManagedModule`, so the engine never references the UI assembly.

`Editor.dll` is the editor application. In an editor run it is the game assembly: `EditorGameModule.OnGameLoad`
starts the editor, seeds an empty scene, installs the built-in pipeline, and publishes an immediate-mode overlay
drawn inside the engine frame. The editor provides dockable windows (hierarchy, project, inspector), project and
scene I/O, play mode implemented as clock control, a shader-build trigger, an optional profiler panel loaded by
assembly name.

`BuildTool.exe` implements the build tool: import (`.meta` sidecars and GUIDs),
compile (managed projects and the MSBuild solution), stage (run directory), compile shaders through HLSLCC, and
package (payload plus a SHA-256 manifest). `VspTests.dll` carries the managed test suites and `VspEngine.Tests.exe` the
native ones; both live under `Engine/Source/Tests`, are built by the solution, and are run by the acceptance
harness - no production image links or loads them. `GameAssembly.dll` is the game: its `IGameModule` installs the game render
pipeline and builds the demo scene, and its content (shaders, layouts, locales, project configuration) owns the
game's visual identity.

## Rendering architecture

Rendering is recorded, not immediate. The managed frame driver builds the frame in managed code and records a POD
command list through the C ABI: render-target switches, render passes, viewport/scissor, pipeline and buffer
bindings, draw constants, material bytes, and draw/draw-indexed calls. The Vulkan backend then plays the list back
into a single command buffer per frame in flight, writes the frame's camera, lighting and shadow uniform data,
submits and presents.

- Descriptor contract: set 0 has fixed bindings for camera, per-draw, sampler, material, frame globals, lighting,
  shadow and a pool of user blocks; set 1 is a bindless sampled-image array whose capacity is chosen from the
  device's limits (4096/8192/65535).
- Frame state: camera matrices, light direction/intensity/colour, shadow distance and shadow-map slot are frame
  state, so two draws of one frame cannot disagree about them.
- Swapchain: double-buffered by default with frames in flight from configuration, mailbox first then FIFO, deferred
  recreation on resize or out-of-date acquire/present.
- Render targets: offscreen colour/depth attachments with sampled final layouts, exposed as bindless slots, and
  multiview passes with one render pass per view count.
- Shadowing: the native layer computes light-space matrices and publishes the shadow block; the shadow depth
  prepass itself is recorded by the managed pipeline.
- Managed pipeline: `RenderPipelineManager` owns the active pipeline, gathers renderables from the native scene,
  resolves the frame light, runs off-screen prepasses and per-pipeline passes in a render graph, applies
  post-processing, draws the sky, invokes the UI seam inside the engine's render pass, and releases pipeline
  resources while the backend is still alive.

Shaders are compiled offline. `.vsf` files declare HLSL passes, properties, keyword groups and variant rules.
`HLSLCC.exe` compiles each pass/variant to SPIR-V with a bundled DXC, renumbers resources to the engine's
descriptor contract, extracts reflection, and writes a `.vsfo` container plus debug sidecar files. The runtime
loads only `.vsfo`, validates every stage's bindings against the binding contract, and caches shaders by name;
there is no runtime shader compilation.

### Changing the 3D render pipeline

Open **Rendering** in the editor and select **Default**, **Cartoon** or **PBR**. The checkmark
and status bar show the active graph. The menu saves the selection to `Assets/Rendering/Active.txt`
beside the executable. Both launchers poll that file and the selected YAML every 250 ms.
For a permanent project change, edit `Assembly/Assets/Rendering` before building. For a live change,
edit the staged files under `Engine/Binaries/Debug/Assets/Rendering`. A build can replace staged edits.

To make another style, copy `Cartoon.yaml` to `Ink.yaml` and put `Ink` in `Active.txt`.
The editor lists files on startup. It can also force a reload from the Rendering menu. An invalid
asset keeps the previous graph running. At startup the engine falls back to its SceneView forward pass.

```yaml
sky: true
shadowResolution: 1024
shadowDistance: 24
bloomIntensity: 0
passes:
  - name: Silhouette
    shader: Surface3D
    pass: Outline
    cull: Front
    extrusion: 0.04
    red: 0.03
    green: 0.02
    blue: 0.06
  - name: Paint
    shader: Surface3D
    pass: Toon
    bands: 4
    rim: 0.36
```

Each list entry draws scene meshes in order using a unique `name`, compiled `shader` file stem,
case-sensitive `pass` name and optional zero-based `variant`. `Surface3D` provides `Forward`, `Outline`,
`Toon` and `PBR`. Set `shadowResolution` to zero to disable the shadow prepass. The other supported
resolutions are powers of two from 128 through 4096. Positive `bloomIntensity` enables bloom
with optional `bloomThreshold`. UI is drawn after compositing.

Passes accept `layer` (0 through 31, all by default), `cull` (Back, Front, None), `depth`
(CompareOperation, default LessOrEqual), `writeDepth`, `blend`, `red`, `green`, `blue`, `alpha`,
`ambient`, `roughness`, `metallic`, `bands`, `rim` and `extrusion`. Mesh materials can override
`_BaseColor`, `_Roughness` and `_Metallic`. Negative surface overrides inherit the pass values.
For flat artwork place a plane on a dedicated layer in the 3D scene and use a two-sided
pass with `cull: None`. Use an orthographic camera for a flat view.

To introduce new shading math, compile a project `.vsf` with BuildTool and reference its stem
and pass. Use the vertex and constant layouts in `Engine/Resources/Shaders/Runtime/Surface3D.hlsl`
(position and normal, 24-byte stride). Restart after replacing a cached shader binary.
The YAML controls mesh passes and existing frame features. Custom offscreen algorithms can
still use the C# `RenderPipeline` API.

## World and physics

The scene is a handle registry, not a pointer graph. Every object lives in an append-only table; a handle packs
kind, slot generation and slot index, and lookup checks the full handle, so a destroyed object's handle stops
resolving. Game objects own one transform and a fixed set of component kinds (script, mesh filter, mesh renderer,
directional light), while cameras, rigid-bodies and colliders are separate object kinds with their own tables.
The scene tracks one main camera and one main directional light. World matrices are computed lazily up the parent
chain.

Physics is a fixed-step simulation layered over the scene. The frame accumulates elapsed time and consumes whole
fixed steps (bounded by a maximum number of substeps); each step gathers the scene's bodies and colliders,
integrates motion with semi-implicit Euler, sweeps an all-pairs broadphase, tests shapes, resolves contacts with
sequential impulses, and updates sleeping/grounded state. Contact response is linear-only; mesh colliders act as
level geometry; contacts and raycasts are the query surface. Automatic simulation can be disabled so a game can
step the world itself.

## Configuration and content

Configuration is data, staged next to the executable:

- `VspPaths.yaml` is the bootstrap. It is the one file name the runtime searches for; it names the executable/engine
  roots, the .NET root candidates and host library, assembly search directories, shader/UI/locale/font directories,
  the log directory, resource directory, Vulkan loader paths and HLSLCC locations.
- `engine.yaml` holds the typed native settings: window, graphics, physics, camera, time, jobs, logging, the
  managed-runtime bootstrap contract, render defaults and automation timing. Required keys are validated at start-up
  and a missing key refuses the run.
- Subsystem documents hold limits and defaults: `render.yaml` (RHI limits, allocator blocks, swapchain, device
  selection), `ui.yaml` and `ui-native.yaml` (UI theme, limits, fonts), `editor.yaml`, `profiler.yaml`,
  `render.managed.yaml`, `hlslcc.yaml`.
- The manifests (`game.manifest`, `editor.manifest`) are the only place that decides which managed assemblies a run
  loads and in which order.
- Run-level overrides come from the launcher command line and `engine.yaml`. (An older revision also staged a
  `launch.yaml` configuration document that no host ever read; it was removed as dead configuration - see the
  compatibility note under "Build and staging".)

Content is staged flat: engine resources, engine configuration, compiled shaders and the game project's assets,
layouts, locales and project configuration. The game project's content overrides engine defaults of the same name.
Scene persistence lives in managed code; the editor's asset format carries the full hierarchy and components, while
the simpler JSON scene document is a subset.

## Build and staging

The build is Visual Studio/MSBuild. `VspEngine.slnx` groups the projects into `/Runtime/` (the seven native
libraries and three managed runtime assemblies), `/Programs/`, `/Tests/` and `/Game/`. Every native project imports
`MSBuild/VspEngine.props`, which fixes the repository layout through the `VspRuntimeRoot`, `VspProgramsRoot` and
`VspTestsRoot` source roots, the compiler contract (C++20/C11, UTF-8, conforming mode, warning level 3, /MD or /MDd,
no PCH), the third-party include/library roots, the run directory (`Engine/Binaries/<Configuration>`) and the
static-library directory (`Engine/Intermediate/Object/<Configuration>_x64/lib`). The seven runtime static libraries
are linked into `Engine.Native.dll`; executables and every managed assembly land directly in the run directory. Managed
projects use the .NET SDK with a shared props file that flattens output into the same directory and stages content
next to the executables.

`Engine/Tools/Build/StageRuntime.ps1` is the staging implementation for the native side: engine resources,
configuration, locales, compiled shaders, the game project's content and the Vulkan loader. The managed build stages
game shaders, layouts, locales, project configuration and assets through the game project. `BuildTool` provides
the same operations as a CLI library (import, compile, stage, shaders, pack) and is also invoked by the editor for
shader rebuilds; its `all` command runs the HLSLCC shader step as part of the compile. The private .NET runtime is
staged under `Engine/Binaries/dotnet` and found through `VspPaths.yaml`.

SHADERS ARE PART OF THE BUILD, NOT AN OPTIONAL EXTRA. The managed projects compile the engine's runtime shaders
(`Engine/Resources/Shaders/Runtime`) and the game's shaders (`Assembly/Assets/Shaders`) with HLSLCC after they
build. A failed HLSLCC step FAILS the build, and a post-build assertion fails the build when a `.vsf` source has no
compiled `.vsfo` container in `<run>/Shaders`. The explicit opt-out for a docs-only build is
`-p:VspSkipShaderCompilation=true` (or `BuildTool all --no-shaders`).

### Launch arguments

Both launchers forward their command line to `Core/Application`. Debug and Release accept `--width`,
`--height`, `--title`, `--dotnet-root`, `--runtime-config` and `--log-directory`.

Only Debug accepts `--silent`, `--no-cursor-lock`, `--fatal-exit`, `--frames`, `--fixed-delta-time`,
`--key`, `--mouse`, `--resize` and `--capture`. Release ignores these switches. Use Debug for Launch
acceptance runs that rely on a frame limit. Embedded hosts configure the engine through `EngineHostConfig`.

### Compatibility note: removed build description and dead surface

`VspEngine.slnx` plus `MSBuild/VspEngine.props` is the ONE build description. An older revision also carried a
CMake description. That description could not be configured from the tracked tree (there was no top-level
`CMakeLists.txt` or `CMake/` helper directory) and has been removed: the per-module `CMakeLists.txt` files, the
`Engine/Source/Runtime/{EngineHost,DotnetHost}` compatibility directories and the CMake-era static-library
directory `Engine/Binaries/<Configuration>/lib` are gone, and the build tool and acceptance scripts no longer
describe a CMake build. A checkout of an older revision still has them; nothing in the current tree references them.

The same revision removed dead surface that advertised behaviour the engine did not provide:

- the unused launch-shell helper `ValueOf`;
- `launch.yaml`, staged but never loaded by any host, with its required path key and staging entry; run-level
  overrides come from the launcher command line and `engine.yaml`;
- Core's empty `ScopedPtr`/`RefPtr` templates (`Templates/Memory.h`) and the empty `String/StringConv`
  translation unit, with their `Core.vcxproj` entries;
- the soft-body and particle subsystems: the native solvers, the `VspSoftBody_*`/`VspParticleSystem_*` exports,
  the managed wrappers and the demo's self-test call. Physics is the engine's fixed-step rigid-body solver; there is
  no soft-body or particle API to call.

## Architectural invariants

- One native shared library and one copy of every engine global; runtime modules are static libraries.
- One native frame thread owns the engine services; cross-thread use is reported, not synchronized.
- The launcher links no engine code and owns the process and the main loop; `Engine.Native.dll` is a runtime library.
- The manifest entries are the only assembly-loading contract; the first entry is the managed bootstrap, and all
  assemblies share one load context.
- Only POD data and opaque handles cross the native/managed boundary; failures are return codes, never exceptions.
- The frame is engine-owned (`BeginFrame`..`EndFrame`); the active managed pipeline records within it, and the
  backend presents it on the same thread.
- Scripts update before physics steps; physics runs in fixed steps; `OnLateUpdate` runs after presentation.
- Scene objects are addressed by generation-checked handles and owned by the native scene, not by managed wrappers.
- Configuration required at start-up has no compiled-in defaults; a missing required key refuses the run.
- The UI is drawn by the managed UI layer inside the engine frame; the native text service provides glyph
  rasterization.
