# 04 - Managed Runtime (Engine.Managed), as-is module analysis

Covers the C# base library `Engine.Managed`, its interop layer, object model, build/staging contract and the
native-host contract it depends on. UI/editor/profiler/build-tool/test assemblies are separate documents and
appear here only as consumers. Every claim derives from code behavior; comments are not authority.

**Historical report.** This document records the managed runtime before the runtime restructure: the editor, build-tool library and tests it names as separate documents then lived under `Engine/Source/Runtime/Managed`. The current seven-module layout is recorded in [07-runtime-restructure-report.md](../07-runtime-restructure-report.md). The three managed runtime assemblies (`Engine.Managed`, `Engine.Managed.UI`, `Engine.Managed.Profiler`) keep their project paths; the editor is now `Engine/Source/Editor`, the build-tool library `Engine/Source/Programs/Engine.BuildTool` and the tests `Engine/Source/Tests/VspTests`.

## 1. Scope and boundaries

| Area | Files | Lines |
|---|---|---|
| `Engine/Source/Runtime/Managed/Engine.Managed/**/*.cs` (non-generated) | 88 | 18,340 |
| \- declaring P/Invoke | 23 | 472 `DllImport` declarations |
| \- per-feature interop surface `Impl/*.cs` | 12 | 1,092 |
| Build contract / project / CMake | `Managed.Build.props` (63), `Managed/Directory.Build.props` (8), `Engine.Managed.csproj` (50), `Managed/CMakeLists.txt` (56) | - |

Contract evidence read but not re-documented: `ScriptBackend/Src/CSharp/Exports/SceneExport.cpp`, `ScriptBackend/Public/ScriptBackend/InteropExport.h`,
`ScriptBackend/{Public/ScriptBackend,Src/CSharp/Exports}/ScriptHost`, `ScriptBackend/Src/ScriptBackend.cpp`, `ScriptBackend/Public/ScriptBackend/BridgeFunctions.h`,
`ScriptBackend/Src/CSharp/Host/DotnetHost.cpp`, `Runtime/Engine.Native/Src/{Engine,EngineHost}.cpp`, `Launch/Src/LaunchHost.cpp`,
`Engine/Resources/Resource/engine.yaml`, `Launch/Manifests/*.manifest`, `VspEngine.slnx`, `MSBuild/VspEngine.props`. Out of scope: the native code behind
each `Vsp*` export (C ABI doc), render/RHI/Vulkan/UI internals (graphics doc), native scene/physics semantics,
and the consumer assemblies `Engine.Managed.UI` (44 files/8,437 lines), `Editor` (7/4,633 in `Editor`),
`Engine.Managed.Profiler` (1/278), `Tests` (14/3,142 in `Tests/VspTests`), `Engine.BuildTool` (19/4,989 in `Programs/Engine.BuildTool`). No source, project or
build file was modified.

## 2. Inventory

| Path | Lines | Role |
|---|---|---|
| `Application.cs` | 139 | window size/title, running state, exit request, executable dir, path-config lookups, scene counts |
| `IGameModule.cs` / `IManagedModule.cs` | 28 / 32 | the two reflection-discovered extension points: game entry point; per-assembly module bootstrap |
| `NativeBridge.cs` | 652 | the ONLY native->managed entry table, assembly-load-context loader, script discovery/creation, lifecycle dispatch, render-frame entry |
| `Object/Component/GameObject/Transform/ScriptBehaviour.cs` | 53/68/111/248/83 | the managed scene object model (reference handles) |
| `SceneSerializer.cs` | 997 | scene capture/restore, JSON writer/parser, codec seam for `.assets` |
| `Impl/*.cs` | 42-221 each | one file per feature = the complete P/Invoke surface of that feature (Application, Camera, DirectionalLight, Input, Log, Material, Physics, Platform, Resource, Scene, Shader, Time) |
| `Physics.cs`, `Collider.cs`, `Rigidbody.cs`, `Physics/*` | 247/333/219/1,122 | physics facade, queries, collider/body handles, particle and soft-body wrappers |
| `Mesh/Shader/Material/Renderer/MeshFilter/MeshRenderer/Camera/DirectionalLight.cs` | 453/308/114/41/96/204/276/205 | scene-side wrappers of renderable objects |
| `Rendering/**` | 31 files, 6,261 | managed renderer: RenderPipelineManager (493), RenderGraph (1,136), BuiltinRenderPipeline (398), RenderFrameDriver (38), UiFrameBridge (41), RhiApi (265), command buffers, targets, effects, self-tests |
| `Assets/**`, `Serialization/**`, `UI/*Api.cs`, `SelfTestRegistry.cs`, `I18N/EngineConfiguration/Resource/Time/Debug/Input` | 5/1,506, 3/982, 3/311, 199, 258/274/110/57/41/304 | `.assets`+`.meta` documents, managed YAML subset, UI/profiler P/Invoke, test-suite loader, localisation, config facade, resources, clock, logging, input |

Besides the 12 `Impl` files, P/Invoke classes sit beside their facades (`MeshApi` Mesh.cs:18,
`MeshFilterApi` MeshFilter.cs:10, `MeshRendererApi` MeshRenderer.cs:10, `NativeMathApi` NativeMath.cs:11,
`I18NApi` I18N.cs:18); there is no `NativeApi.cs`.

## 3. Architecture and control flow

Ownership is one-way: the native host owns the process, loop, scene and every native object; managed code is a
view storing `uint` handles and forwarding accessors to the native scene (Object.cs:20-23, Component.cs:14-48,
Transform.cs:24-37). Managed code owns only its C# objects and graphics recording.

### 3.1 Startup (native drives every step)

```
Launch_Game.exe -> Launch::LaunchEngine(commandLine)                                      [LaunchEngine.cpp]
  EngineMain(cmdline)                                                                     [EngineMain.cpp]
    GameEngine::Create -> GameEngine::Initialize -> GameEngine::Start
    ReadManifest() loads game.manifest                                                   [GameEngine.cpp]
      ScriptBackend::Initialize(runtimeconfig, dotnetRoot, Assemblies[0])                 [Engine.cpp:483-491]
        DotnetHost: nethost -> hostfxr -> load_assembly_and_get_function_pointer(
          "VspEngine.NativeBridge, Engine.Managed", "GetBridgeFunctionTable")             [DotnetHost.cpp:164-192]
        GetBridgeFunctionTable(void* table[12])                                           [NativeBridge.cs:133-152]
      Interop::Initialize()                                                               [Engine.cpp:496]
      for i=1..n: ScriptBackend::LoadAssembly(Assemblies[i])                              [Engine.cpp:498-504]
        NativeBridge.LoadAssembly: bridge ALC LoadFromAssemblyPath + IManagedModule.OnLoad [NativeBridge.cs:168-260]
      ScriptHost::CreateAllScriptInstances:
        GetScriptTypeCount -> lazy DiscoverGameModule -> IGameModule.OnGameLoad           [NativeBridge.cs:346-394,604-626]
        CreateInstance(id, goHandle, tfHandle, compHandle, typeName) -> GCHandle           [NativeBridge.cs:463-507]
        CallScriptInit -> OnInit (once, after the whole scene exists)                      [Engine.cpp:509-534]
```

`IGameModule.OnGameLoad` therefore fires as a side effect of the first script-type query inside
`CreateAllScriptInstances`, before any `ScriptBehaviour` exists and before `OnInit`; a game may create native
objects there (EditorGameModule.cs:110-188 does) and later scripts see them. `IManagedModule.OnLoad` fires per
assembly right after loading (NativeBridge.cs:223), so the UI module installs its seam before the game's
`OnGameLoad` (UiManagedModule.cs:19-28).

### 3.2 Frame path (native -> managed)

```
TickFrame                                                                     [Engine.cpp:544]
  BeginFrame(); Application.Update()
  UpdateScripts: Time.AdvanceFrame(TickFrameTimer()); UpdateAllScripts -> Start once, then Update
  UpdatePhysics: if AutoSimulation: accumulate; while(ConsumeFixedStep):
                     Time.AdvanceFixedStep(dt); UpdateAllScriptsPhysics(dt) -> OnPhysicsUpdate(dt)
  RunRenderFrame: CallRenderFrame -> RenderFrameDriver -> RenderPipelineManager.Render  [NativeBridge.cs:567-579]
  pRenderer->RenderFrame()  (native present)                                   [Engine.cpp:676]
  UpdateScriptsLate: OnLateUpdate per instance, after the presented frame      [Engine.cpp:681-685]
```

`RenderPipelineManager.Render` gathers the draw list from the native scene, resolves the scene's main
directional light into the frame lighting block, runs off-screen prepasses and the frame-prepass hook, then
draws either into the back buffer or into the engine's post-process target - always painting the engine sky and
UI inside the engine's own render pass (RenderPipelineManager.cs:105-245). Recording is immediate:
`CommandBuffer` calls `RhiApi.VspRhi_*` one-to-one and `Submit()` is `VspRhi_EndFrame()` (CommandBuffer.cs:38-219,
ScriptableRenderContext.cs:105-112). No managed render thread or deferred command list; the native renderer
presents afterwards.

## 4. Interfaces and contracts

### 4.1 Managed -> native: P/Invoke (472 declarations, 23 files)

| Convention | Value | Evidence |
|---|---|---|
| Library | literal `"EngineHost"` re-declared per file (24 copies) | ApplicationImpl.cs:23, SceneImpl.cs:23, UiNativeApi.cs:20 |
| Calling convention | `CallingConvention.Cdecl` on every declaration | SceneImpl.cs:25, LogImpl.cs:25 |
| Symbol naming | `Vsp<Feature>_<Verb>`, one managed declaration per native export, same order | SceneExport.cpp:51-86 vs SceneImpl.cs:25-53 |
| Export macro (native) | `CSHARP_EXPORT` = `extern "C" __declspec(dllexport)` on MSVC | InteropExport.h:6-9 |
| Strings in | `[MarshalAs(UnmanagedType.LPUTF8Str)] string` (UTF-8, NUL-terminated) | SceneImpl.cs:32-35, LogImpl.cs:26-38 |
| Strings out | caller `byte[]` + capacity; native copies at most capacity-1 and NUL-terminates, returns bytes without terminator | SceneExport.cpp:23-40; Object.cs:41-51, Application.cs:45-62 |
| Bulk data | `float[]`/`uint[]` with `[In]/[Out]`, caller-sized | SceneImpl.cs:59-95, Mesh.cs:92-106 |
| Handles | `uint` scene objects/components; `ulong` UI widgets; `IntPtr` managed GCHandle | SceneImpl.cs:26-170, UiNativeApi.cs:24-39, NativeBridge.cs:463-468 |
| Structs | only native-allocated PODs (UI draw list/event, push constants) | UiNativeApi.cs:126-153, BuiltinRenderPipeline.cs:59-67 |
| UTF-16 case | localisation writes UTF-16 into `char[]` with `CharSet.Unicode` | I18N.cs:63-78,177-197 |
| Resolver | none: no `SetDllImportResolver`/custom `NativeLibrary` under `Managed/` | absent (grep) |

Failure is return-code + log: 0/negative means failed and the reason was already logged natively
(Material.cs:32-38, Resource.cs:89-108, Application.cs:107-118).

### 4.2 Native -> managed: the 12-slot function table

All entry points are `[UnmanagedCallersOnly]` statics; one call fetches the whole table, so exactly one copy of
`Engine.Managed.dll` exists per runtime (NativeBridge.cs:115-152; DotnetHost.cpp:176-222).

| Slot | Entry point | Signature (managed) |
|---|---|---|
| 0 | CreateInstance | `IntPtr(int instanceId, uint go, uint tf, uint comp, IntPtr typeNameUtf16)` |
| 1 / 2 | GetScriptTypeCount / GetScriptTypeName | `int()` / `void(int, IntPtr utf16Buffer, int units)` |
| 3 / 4 / 5 | CallOnInit / CallOnStart / CallOnUpdate | `void(IntPtr gchandle)` |
| 6 | DestroyInstance | `void(IntPtr gchandle)` |
| 7 | CallRenderFrame | `void()` |
| 8 | LoadAssembly | `int(IntPtr utf16Path)` |
| 9 | ReleaseRenderPipeline | `void()` |
| 10 / 11 | CallOnLateUpdate / CallOnPhysicsUpdate | `void(IntPtr)` / `void(IntPtr, float fixedDelta)` |

The order is duplicated in the managed writer (NativeBridge.cs:140-151), the native reader
(DotnetHost.cpp:204-215) and the native struct layout (BridgeFunctions.h:76-102). Native sizes the table from
`scripting.bridgeFunctionCount` and refuses fewer than 12 (DotnetHost.cpp:167-171; engine.yaml:98 = 12).
Bootstrap identity is configuration: `scripting.bootstrapTypeName = "VspEngine.NativeBridge, Engine.Managed"`,
`scripting.bootstrapMethodName = GetBridgeFunctionTable` (engine.yaml:96-97), fetched with
`UNMANAGEDCALLERSONLY_METHOD` (DotnetHost.cpp:257-263). Strings here are UTF-16 (`char_t` = `wchar_t`):
assembly path/type name via `Marshal.PtrToStringUni` (NativeBridge.cs:170,472), type names written with
`Marshal.WriteInt16` (:431-453).

### 4.3 Extension points (reflection-discovered, no registration call)

| Contract | Implementor | Discovery |
|---|---|---|
| `IGameModule` (`OnGameLoad`/`OnGameUnload`) | `Assembly.Game`, `VspEditor.EditorGameModule` | first concrete type across loaded assemblies at first script-type query (NativeBridge.cs:346-394) |
| `IManagedModule` (`OnLoad`) | `VspEngine.UI.UiManagedModule` | every concrete type of each assembly at load (NativeBridge.cs:239-260) |
| `ScriptBehaviour` hooks (OnInit/OnStart/OnUpdate/OnLateUpdate/OnPhysicsUpdate/OnDestroy) | game/editor scripts | every concrete subclass, cached per loaded-assembly set (NativeBridge.cs:604-626) |
| `ISceneAssetCodec` / `IEditorPanel` | SceneAssetCodec; ProfilerPanel | explicit static assignment by editor (SceneSerializer.cs:34-37, EditorApplication.cs:878) / plugin loaded by path (EditorApplication.cs:554-626) |

### 4.4 Formats and configuration consumed

* Scene: JSON scene document (SceneSerializer.cs:449-566, version 1 at :176-180) and YAML `.assets`/`.sceneasset`
  via `AssetDocument`+`SceneAssetCodec` (AssetDocument.cs:49-62, SceneAssetCodec.cs:31-43); asset metadata is
  `.meta` YAML with file-format version 2 and importer-settings version 2 (AssetMetaData.cs:36-57).
* Config: dotted keys in `engine.yaml`, `ui.yaml`, `editor.yaml`, `profiler.yaml`, `render.managed.yaml`, parsed
  natively and read through `EngineConfiguration` (EngineConfiguration.cs:51-63,86-117); arrays, colours and
  vectors are emulated as `key[i]` (:185-254). Localisation catalogs are one YAML per locale, resolved
  current -> fallback -> key (I18N.cs:232-247).

## 5. Threading, lifetime and ownership

Threading: the managed layer creates no threads and uses no async - no match for
`new Thread|Task.Run|ThreadPool|Parallel.|async|await` under `Engine/Source/Runtime/Managed`. Every entry point
runs on the engine's frame thread (Engine.cpp:580-582). The assumption is baked into unlocked static buffers:
`EngineConfiguration.stringBuffer` (EngineConfiguration.cs:79), `I18N.textBuffer`/`localeBuffer` (I18N.cs:128-129),
per-facade scratch arrays (Transform.cs:28-29, Physics.cs:115-119).

Native object lifetime: the native scene owns every game object, transform, component, mesh, material, shader,
camera, light, collider and rigidbody. A wrapper stores only a `uint` (Object.cs:20); managed code registers no
ownership, refcount or finalizer. Release is explicit and partial: GameObject.Destroy (GameObject.cs:105-110),
Mesh.Destroy (Mesh.cs:447-450), Material.Destroy (Material.cs:109-113), Camera.Destroy (Camera.cs:258),
Collider.Destroy (Collider.cs:196-200), Rigidbody.Destroy (Rigidbody.cs:214), DirectionalLight.Destroy
(DirectionalLight.cs:176), MeshFilter/MeshRenderer Destroy (:90/:199). `Shader` has no Destroy/`Dispose` at all
(Shader.cs:75-308); `Object`/`Component`/`Transform` implement neither `IDisposable` nor a finalizer
(Object.cs:15-53, Component.cs:14-67, Transform.cs:24-248).

Wrapper identity: no managed ID map. Accessors allocate new wrappers for the same handle (Transform.Parent
:171-178, Camera.All :59-72, GameObject.Parent :83-102) and `Object` overrides neither `Equals` nor `GetHashCode`
(Object.cs:15-53); only `Component` caches owner/transform (Component.cs:16-17,55-66). `IsValid` is
`NativeHandle != 0` (Object.cs:23): it says whether this wrapper was destroyed, not whether the native object
lives; `VspObject_IsValid` is declared but never called (SceneImpl.cs:26).

Script instance lifetime: one instance per concrete script type per run, created once (ScriptHost.cpp:43-81);
`InstanceID` is a host-generated monotonic id (ScriptHost.h:10-12, ScriptHost.cpp:91); the handle is a strong,
non-pinned `GCHandle` stored as `IntPtr` (NativeBridge.cs:496-499), whose only copy the host keeps
(ScriptHost.h:33-43). `DestroyInstance` runs `OnDestroy` then `GCHandle.Free()` (NativeBridge.cs:549-560); the
native side then destroys the script's game object (ScriptHost.cpp:183-206).

Teardown: `EngineHost_Shutdown` destroys `GameEngine`, whose destructor runs
`Interop::Shutdown(); ScriptHost::Shutdown(); ScriptBackend::ReleaseRenderPipeline()` - the last reaching
`IGameModule.OnGameUnload` while the backend is alive (Engine.cpp:227-249, NativeBridge.cs:585-596) - and only
then `ScriptBackend::Shutdown() -> DotnetHost::Shutdown() -> hostfxr_close` (EngineHost.cpp:497-518,
DotnetHost.cpp:290-318). The managed runtime is never closed from managed code.

## 6. Build products and wiring

* Every managed project is a `Microsoft.NET.Sdk` library, `net10.0`, `x64`, nullable, latest language, with no
  runtimeconfig/deps file, staged flat into `Engine/Binaries/<Configuration>/` with no TFM/RID/configuration
  folder appended (Managed.Build.props:26-61). `$(MSBuildThisFileDirectory)` resolves from the props file, so
  the game project shares the contract by importing the same file (Assembly/Directory.Build.props:11;
  Managed/Directory.Build.props:7); obj/bin are excluded and output lives outside the source tree (:46,55-57).
* Products: `Engine.Managed`, `Engine.Managed.UI`, `Engine.Managed.Profiler`, `Editor`, `Engine.BuildTool`,
  `VspTests` (each csproj:6), game `GameAssembly` (Assembly.csproj:12; namespace stays `Assembly`). `Engine.Managed`
  grants `InternalsVisibleTo("Engine.Managed.UI")` (Engine.Managed.csproj:30-32) so the UI module calls the
  internal P/Invoke wrappers in `UI/TextApi.cs`/`UI/UiNativeApi.cs` without a second `DllImport` exit;
  `Engine.Managed.UI.csproj:19-21` references downward only; the editor grants IVT to tests (Editor.csproj:32).
* Post-build: shader compilation through `Tools/Build/CompileShaders.ps1` with `ContinueOnError="true"`
  (Engine.Managed.csproj:45-48; game equivalent Assembly.csproj:48-51); the game also stages shaders, locales,
  UI layouts and config (Assembly.csproj:48-131).
* Real build: `VspEngine.slnx` (97 lines) contains the six managed projects and the game (:59-96) and gives both
  launch executables BuildDependency on them (:45-57). Native projects import `MSBuild/VspEngine.props`, which
  puts static libraries in `Engine/Intermediate/Object/.../lib` and every non-static output - `Engine.Native.dll`,
  `Launch_*.exe`, all managed assemblies - in `Engine/Binaries/<Configuration>` (VspEngine.props:112-115); that is
  why `DllImport("EngineHost")` resolves beside the executable.
* The CMake description is unusable: `Managed/CMakeLists.txt:16-56` calls `vsp_add_managed_project`, defined
  nowhere; there is no top-level `CMakeLists.txt` and no `CMake/` directory; and
  `Runtime/{Launch,EngineHost,DotnetHost}/CMakeLists.txt` name directories absent from the actual `Runtime/Host/`
  layout. CMake is dead text; `.slnx`/MSBuild is the working build.
* Manifest chain: `Launch/Manifests/{game,editor}.manifest` are copied into the run directory by the launch
  project (Launch_Game.vcxproj:83-89); Launch parses the `assemblies:` list (LaunchHost.cpp:125-244) and resolves
  each name against the executable directory (:678-686); EngineHost records the list (EngineHost.cpp:296,419) and
  `GameEngine::Initialize` uses entry 0 as bootstrapper (Engine.cpp:477-504). game.manifest = Engine.Managed.dll,
  Engine.Managed.UI.dll, GameAssembly.dll (game.manifest:3-6); editor.manifest adds Engine.Managed.Profiler.dll and
  ends with Editor.dll (editor.manifest:3-7). `Launch/Config/Launch.runtimeconfig.json` (`net10.0`, framework
  10.0.10) is the host's and is copied next to the executables (Launch_Game.vcxproj:88).

## 7. Key implementation details

* Handle scheme: opaque 32-bit scene-table handles, with `GetLiveCount()+Get...Handle(index)` as the only
  enumeration API (SceneImpl.cs:137-164). No generation field, so a destroyed handle is indistinguishable by
  value; the native UI uses 64-bit `ulong` layout handles instead (UiNativeApi.cs:24-39; slot+generation per
  Engine.Managed.UI/UiNativeBridge.cs:9-22) - the sub-systems lack a shared handle discipline.
* Assembly load context: hostfxr loads the bootstrap; all further modules load into that same ALC via
  `LoadFromAssemblyPath` for shared type identity (NativeBridge.cs:194-224). A `Resolving` handler resolves
  simple-name dependencies from the executable directory, installed once (:293-321); a duplicate path is success
  and is not loaded twice (:203-214); a new assembly invalidates the script-type cache (:218).
* Type discovery is lazy and order-dependent: `DiscoverGameModule` runs on the first
  `GetScriptTypeCount/Name/CreateInstance`; duplicate `IGameModule` implementations are logged and the first in
  manifest order wins; a run with none is legal (NativeBridge.cs:346-394,604-626). `FindScriptType` matches exact
  full names across assemblies (:629-641).
* Exception policy is inconsistent: load/create/render boundaries catch and log
  (NativeBridge.cs:226-230,501-506,569-579,585-596); the six lifecycle entry points do not (:510-560). A throw in
  `OnUpdate` escapes an `[UnmanagedCallersOnly]` frame. Nothing is thrown into native code; managed code sees
  native failure as a zero return plus a log line.
* Serialization is split: `SceneSerializer` owns the walk/restore and emits JSON (:196-268,449-566); the `.assets`
  encoding crosses the `ISceneAssetCodec` seam (SceneAssetCodec.cs:31-43). Capture reads renderables from the
  native renderable list and cameras from `Camera.All()`, never names (:275-315); restore creates objects, then
  parents, then components (:732-803). `.assets` preserves parent record index and components
  (SceneAssetCodec.cs:89-104,151-172); JSON does not (G-MANAGED-01).
* `EngineConfiguration` never parses YAML in managed code: it calls `VspConfig_LoadFile/GetString/GetFloat/GetInt/
  GetBool/Has` with a dotted key, loads a document at most once (:74,126-135,264-273) and emulates
  arrays/colours/vectors as indexed scalar reads (:185-254).
* `NativeMath`/`NativeMathApi` mirrors native vector/matrix/quaternion maths through 37 declarations and per-call
  scratch arrays (NativeMath.cs:11-453), while `System.Numerics` is used directly everywhere else
  (Transform.cs:240-247); only four call sites use the native facade, so engine-exact conventions cross a heavy
  interop boundary instead of being used in place.
* Self tests: `SelfTestRegistry` loads `VspTests.dll` by absolute path into the bridge ALC and invokes
  `VspTests.RegisteredSelfTests.RegisterAll` by reflection (SelfTestRegistry.cs:91-170); a missing test assembly is
  normal and logged once (:107-138); only the editor triggers it (EditorApplication.cs:1023-1024), so game runs
  never execute managed self tests (native self tests are a separate export, Resource.cs:78-109). Wrappers are
  hand-written with no generator or global cache and allocate per call where convenient (`Camera.All`,
  `Rigidbody.Get` scanning, Rigidbody.cs:62-70).

## 8. Observed gaps and underspecified details

G-MANAGED-01 - JSON scene round-trip loses hierarchy and components. `ToJson` writes `parentGameObjectHandle`
(run-local), omits `parentRecordIndex` and components, yet writes `localToWorld` (SceneSerializer.cs:460-480);
`TryParseScene` reads the handle, substitutes `Identity`, reads no components and never sets `ParentRecordIndex`
(:537-557); `RestoreScene` restores only from `ParentRecordIndex`/`Components` (:772-800). So `SaveScene`/
`TryLoadScene` (:426-446,569-583) are lossy while the `.assets` codec round-trips (SceneAssetCodec.cs:89-104,151-172).
Both are public API.

G-MANAGED-02 - Wrapper validity is not native validity and scene handles have no generation. `IsValid` is
`NativeHandle != 0` (Object.cs:23) and `VspObject_IsValid` is declared but unused (SceneImpl.cs:26).
`GameObject.Destroy` zeroes only its own wrapper (GameObject.cs:105-110), so every other wrapper stays "valid"
and forwards calls the scene silently drops (SceneExport.cpp:56-69,88-116); a recycled slot can be addressed by a
stale handle. Selections, recorded scenes and handle-keyed dictionaries hold handles across frames.

G-MANAGED-03 - No ownership or finalization of scene-side native objects; release is asymmetric. The `Object`
hierarchy has no `IDisposable`/finalizer (Object.cs:15-53); release happens only through explicit `Destroy` or
destroying the owner. `Shader` (Shader.cs:75-308) has no release path although `Material` does
(Material.cs:109-113); a long-running editor that loads and drops shaders/meshes/materials leaks until exit.

G-MANAGED-04 - Lifecycle callbacks do not contain exceptions. `CallOnInit/OnStart/OnUpdate/OnLateUpdate/
OnPhysicsUpdate/DestroyInstance` are bare calls (NativeBridge.cs:510-560) while CreateInstance (:501-506),
LoadAssembly (:226-230), CallRenderFrame (:569-579) and ReleaseRenderPipeline (:585-596) catch everything. A
throwing script hook unwinds into native code through an `[UnmanagedCallersOnly]` frame, which the runtime treats
as fatal - user script bugs can kill the process.

G-MANAGED-05 - Freed `GCHandle` values are never invalidated. `DestroyInstance` frees the handle
(NativeBridge.cs:554-559) but keeps no registry, and `GetInstanceFromHandle` calls `GCHandle.FromIntPtr` on
whatever pointer arrives (:643-650): a double destroy or late call operates on a freed handle. The native instance
table is the only guard (ScriptHost.cpp:19-29) and is removed in the same call (:198-205).

G-MANAGED-06 - The bridge ABI is position-indexed with no version or slot-count negotiation, and its delegate
convention is inconsistent. Managed always writes 12 slots (NativeBridge.cs:133-152); native checks only "at least
`scripting.bridgeFunctionCount`" plus per-pointer null (DotnetHost.cpp:167-222; BridgeFunctions.h:92-101), and
nothing reports how many slots were written. The managed delegates are declared
`[UnmanagedFunctionPointer(CallingConvention.StdCall)]` (:78-100) while entry points use
`[UnmanagedCallersOnly]`/platform default (DotnetHost.cpp:257-263) - unobservable on x64, wrong elsewhere.

G-MANAGED-07 - Two scene encodings and two parent-link models. JSON is handle-based and lossy; `.assets` is
index-based and complete but still emits the live handle as `parent` beside `parentIndex` (SceneAssetCodec.cs:80-92)
and accepts both on read (:151-152). A reader must know which field is authoritative and no deprecation or
migration rule exists for `parent`.

G-MANAGED-08 - Three YAML implementations of one subset. `Engine.Managed.Serialization` ships `YamlReader` (503),
`YamlWriter` (253), `YamlValue` (226); native `Core/Config` parses the same documents for `EngineConfiguration`
(EngineConfiguration.cs:86-117); `Engine.BuildTool/Internal/YamlSubset.cs` is a third. Only the managed copy serves
`.assets`/`.meta`, so one format has three quoting/error behaviours.

G-MANAGED-09 - The P/Invoke surface is hand-maintained and unchecked. 472 declarations in 23 files, each file
re-declaring `private const string LibraryName = "EngineHost"` (ApplicationImpl.cs:23, SceneImpl.cs:23,
UiNativeApi.cs:20); matching is conventional only (`Vsp<Feature>_<Verb>`). No generated binding, no compile-time
check against an export list, no `SetDllImportResolver`: a native rename or signature change is found at the first
call at runtime, not at build time.

G-MANAGED-10 - Single-thread assumptions are implicit and unenforced. Static scratch buffers
(EngineConfiguration.cs:79; I18N.cs:128-129) and per-facade scratch arrays (Transform.cs:28-29) make every facade
non-reentrant; the native job system exists (Engine.cpp:555-556) and nothing in the managed API asserts frame-thread
affinity. A call from a second thread to `I18N.Translate` or `EngineConfiguration.GetString` corrupts interleaved
results.

G-MANAGED-11 - The only scene walk is an un-snapshotted index enumeration. `GetLiveCount()` then
`Get...Handle(index)` is used in every walk (SceneSerializer.cs:210-213, RenderPipelineManager.cs:453-456,
Mesh.All :201-214, Rigidbody.All :44-57); mutation between the loops shifts indices, so each caller must defend
itself - `DirectionalLight.All` trims (DirectionalLight.cs:79-84) while `Mesh.All`/`Rigidbody.All` do not - and
`Rigidbody.Get` builds the whole array for one lookup (Rigidbody.cs:62-70).

G-MANAGED-12 - The managed type hierarchy does not mirror the native component model. `Camera`, `Collider` and
`Rigidbody` derive from `Object` (Camera.cs:32, Collider.cs:41, Rigidbody.cs:22) even though the scene stores them
as components, while `DirectionalLight` derives from `Component` (DirectionalLight.cs:33); component-generic
helpers cannot accept them (`Renderer.GetMaterial(Component)`, Renderer.cs:18), and `Component.OnHandlesAssigned`
(Component.cs:55-66) is called only for `ScriptBehaviour` (NativeBridge.cs:498).

G-MANAGED-13 - No managed shutdown hook and static state that is never reset. The bridge table has no shutdown slot
(NativeBridge.cs:115-152); `loadedAssemblies`, `cachedScriptTypes`, `gameModule`, `hasDiscoveredGameModules`,
`hasHookedDependencyResolver` (:58-67) are process-lifetime statics with no reset, and the runtime is torn down
externally by `hostfxr_close` (DotnetHost.cpp:290-318). A second initialization in one process, or a future managed
reload, would observe stale state; scripts live only in the native table, so managed code cannot enumerate or close
them.

G-MANAGED-14 - Build-time shader compilation cannot fail the build. `Engine.Managed.csproj:45-48` runs
`CompileShaders.ps1` with `ContinueOnError="true"` (game equivalent Assembly.csproj:48-51), while the engine loads
shaders only from `<run>/Shaders` (Shader.cs:98-122). A build can succeed with no shader container; the failure
appears as an empty window at run time.

## 9. f1-relevant facts

| f1 node | as-is equivalent | Status |
|---|---|---|
| `Launch.exe` / `LaunchWindows` | `Launch_Game.exe` and `Launch_Editor.exe` share sources. The runtime selects the manifest from the executable name. | partial (rename) |
| `PreInit.SetEnvironment` | Launch resolves DOTNET_ROOT and the executable directory before host creation (DotnetHost.cpp:86-131) | present, native-only |
| `LoadNativeLibrary` (`Engine.Native.dll`) | LoadLibrary(`Engine.Native.dll`)+GetProcAddress (LaunchHost.cpp:561-566) | equivalent, artifact renamed |
| `LoadEngineManagedLibraryFromLibraryList` (Engine.Managed.dll, Engine.Managed.UI.dll) | manifest `assemblies:` + EngineHost_LoadAssembly per entry + NativeBridge.LoadAssembly into one ALC (LaunchHost.cpp:664-686; Engine.cpp:498-504) | equivalent, YAML manifest instead of a list API |
| `Engine.Managed.IMGUI.dll` | absent: IMGUI is a sub-namespace of `Engine.Managed.UI/UI/IMGUI/*` (18 files) | nothing to load; split needed if f1 names it |
| `Engine.Managed.Physics.dll` | absent: physics wrappers live inside `Engine.Managed` (Physics.cs, Collider.cs, Rigidbody.cs, Physics/*) | nothing to load; split needed |
| `Engine.Managed.Profiler.dll` | present; manifest entry only in editor.manifest:6 | equivalent |
| `LoadAssembly` (`Assembly-CSharp.dll`) | `GameAssembly.dll` (Assembly.csproj:12; game.manifest:6) | rename required |
| `Engine.Native.PreInit` (InitProfiler/PreInitRender/PreInitPhysics) | no managed pre-init: managed code first runs when the bootstrap table is fetched, after native renderer init (Engine.cpp:451-496) | nothing on the managed side |
| `Init.InitEngineManagedAndAssembly` | ScriptBackend::Initialize + assembly loads + CreateAllScriptInstances + OnInit + lazy IGameModule.OnGameLoad (Engine.cpp:483-534; NativeBridge.cs:346-394) | partial: no single named step; game init is a side effect of a type-count query |
| `InitThreadPool` / `InitWorkThread` | native JobSystem exists (Engine.cpp:555-556); managed never dispatches to it (no threads/async under Managed/) | managed side absent |
| `InitRenderThread` | absent: managed recording is immediate `VspRhi_*` on the frame thread, `Submit()==VspRhi_EndFrame()` (CommandBuffer.cs:219; ScriptableRenderContext.cs:105-112); presentation in native RenderFrame (Engine.cpp:676) | absent as an f1 render thread; `SubmitToRenderThread` is not a managed boundary |
| `InitPhysics` | native PhysicsWorld; managed `Physics` is a facade only (Physics.cs:113-247) | equivalent through the ABI; no managed init |
| `Tick.ProcessInputAndRawInput` / `UpdateTime` | managed polls input via InputImpl on demand (Input.cs:7-115) inside Application.Update (Engine.cpp:569); `Time.AdvanceFrame` runs first in UpdateScripts (Engine.cpp:148-151) | equivalent, different placement |
| `PhysicsUpdate.Update.TryMultiThreadUpdate` | single-threaded fixed-step loop (Engine.cpp:171-196) | absent |
| `UpdateScript.Start/Tick/PhysicsTick` | Start once before first Update (ScriptHost.cpp:208-221), Update per frame, OnPhysicsUpdate per fixed step, plus OnLateUpdate after present (Engine.cpp:685) | equivalent + extra hook |
| `Render.SubmitToRenderThread` | managed records then `VspRhi_EndFrame`; native renderer presents later (Engine.cpp:675-679) | equivalent, synchronous on the frame thread |
| `Shutdown.RequestAppExit/AppExit` | `Application.RequestExit` -> native request (Application.cs:72); shutdown native-driven (EngineHost.cpp:468-522); `OnGameUnload` from `ReleaseRenderPipeline` (NativeBridge.cs:585-596) | partial: no managed AppExit callback |
| Build artifacts | Engine.Managed.dll, Engine.Managed.UI.dll, Engine.Managed.Profiler.dll, GameAssembly.dll; missing Engine.Managed.IMGUI.dll and Engine.Managed.Physics.dll; native library Engine.Native.dll not Engine.Native.dll | mixed: 2 match, 2 missing, 2 renamed |

Additional blocker to reconcile: `IGameModule` is discovered lazily on the first script-type query, so there is no
explicit f1-style init call; and the native teardown loop
`for (i = 0; i < size; ++i) DestroyScriptInstance(instances[i].id)` removes entries while iterating
(ScriptHost.cpp:267-274), so roughly half the script instances never receive `OnDestroy`/`GCHandle.Free()` unless
the table holds one element - a native bug that breaks the managed lifetime contract of section 5.
