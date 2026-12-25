# 05 - Managed UI, Editor, Tools and Game Assembly (as-is module analysis)

Scope: the C# UI wrapper `Engine.Managed.UI`, the editor `Editor`, the optional profiler plugin `Engine.Managed.Profiler`, the build-tool library `Engine.BuildTool` and
its CLI `VspBuildTool.Managed`, the self-test assembly `VspTests`, and the game project `Assembly/GameAssembly`. Each statement is derived from executable code; comments
and `docs/*.md` were used for orientation only, and no source, project or build file was modified.

**Historical report.** This document records the managed product tree as it was before the runtime restructure: the editor, build-tool library and tests then lived under `Engine/Source/Runtime/Managed`. The current seven-module layout is recorded in [07-runtime-restructure-report.md](../07-runtime-restructure-report.md); the editor is now `Engine/Source/Editor`, the build-tool library `Engine/Source/Programs/Engine.BuildTool` and the tests `Engine/Source/Tests/VspTests`. Relative file paths in the tables below are period evidence.

**Current-state note (verification).** The legacy PowerShell acceptance scripts cited below (`RunAcceptance.*.ps1`, `AcceptanceTestHelpers.ps1`, `AnalyzeShots.ps1`, ...) and the build verifiers `Engine/Tools/Build/VerifyVisualStudioBuild.ps1` / `VerifyInteropSurface.ps1` have been removed. AutoTest (`Engine/Source/Programs/AutoTest`) is now the only verification entry point: its `build` stage (`build.solution`, `build.stage-artifacts`, `build.interop-surface`, `build.verify-smoke`) replaces the old build/staging/interop/smoke gate, and the acceptance stages replace the old `RunAcceptance.*` scripts. References to those scripts in this snapshot are period evidence, not current commands.

## 1. Scope and boundaries

| Area | Path | Files | Lines |
|---|---|---|---|
| UI wrapper | `Engine/Source/Runtime/Managed/Engine.Managed.UI/**/*.cs` | 44 | 8,437 |
| Profiler plugin | `Engine/Source/Runtime/Managed/Engine.Managed.Profiler/ProfilerPanel.cs` | 1 | 278 |
| Editor | `Engine/Source/Editor/*.cs` | 7 | 4,633 |
| Build-tool library | `Engine/Source/Programs/Engine.BuildTool/**/*.cs` | 19 | 4,989 |
| Build-tool CLI | `Engine/Source/Programs/VspBuildTool.Managed/*.cs` | 2 | 792 |
| Test assembly | `Engine/Source/Tests/VspTests/**/*.cs` | 14 | 3,142 |
| Game assembly + content | `Assembly/Assets/Scripts/**/*.cs`, `Assembly/Assets/{Shaders,Resource}`, `Assembly/Project/Config.yaml` | 11 cs + 9 content | 3,367 |

The brief's nominal counts for these modules (48 UI files, 11 Editor files, 23 BuildTool files, 15 Tests files) do not match the working tree:
these areas hold 44, 7, 19 and 14 `.cs` files respectively, plus one `.csproj` each. Out of scope, referenced only where the boundary is the point:
`Engine.Managed` (04), the native UI/Render stack (graphics document), `Launch_*`/`EngineHost` hosting (startup document), HLSLCC internals; `Engine/Binaries`,
`Engine/Intermediate` and `obj/` are artifacts. Dependency direction is one-way: UI wrapper -> engine; editor -> engine + UI wrapper; profiler -> UI wrapper;
game -> engine + UI wrapper; tests -> editor + build tool + engine + UI wrapper; `Engine.BuildTool` references nothing (Engine.BuildTool.csproj:1-25,
Engine.Managed.UI.csproj:20, Editor.csproj:18-19, Engine.Managed.Profiler.csproj:17, VspTests.csproj:24-29). No managed assembly references the editor,
profiler, tests or game; the editor is reached only by assembly-name reflection at run time.


## 2. Inventory

### 2.1 Engine.Managed.UI (UI wrapper)

| File | Lines | Role |
|---|---|---|
| `UI/UiSystem.cs` | 331 | engine-facing facade: layout load, three canvas slots, `RenderFrame` inside the engine frame, `Release`, overlay delegate |
| `UI/UiManagedModule.cs`, `UI/UiRenderer.cs` | 28 / 466 | `IManagedModule` bootstrap installing `UiFrameBridge`; device objects (shader, pipeline, dynamic VB/IB, white texture, atlas uploads, draw recording) |
| `UI/UiTypes.cs`, `UI/UiTheme.cs`, `UI/Font.cs` | 327 / 135 / 208 | `UiRect`/`UiVertex`/`UiDrawList`/`UiInputState`; theme from `ui.yaml`; native text-service handle, glyph layout, atlas sync |
| `UI/GUI/*.cs` (13 files) | 2,640 | retained tree: `UiElement`, `Canvas`, 8 widgets, `UiLayoutLoader`, `UiWidgetEvent` |
| `UI/IMGUI/*.cs` (24 files) | 4,338 | immediate layer: frame/flow layout, primitives, interaction machine, one partial per control, embedded self-test |
| `UI/Plugins/IEditorPanel.cs`, `UiNativeBridge.cs` | 29 / 337 | the editor's plugin contract; managed wrappers of the native `VspLayout_*`/`VspUI_*` ABI (declared, not consumed) |
| `Engine.Managed/UI/{TextApi,UiNativeApi,ProfilerNative}.cs` | 311 | P/Invoke declarations the wrapper calls through `Engine.Managed` (single-P/Invoke-exit rule) |

### 2.2 Editor, profiler, build tool, tests, game

| File | Lines | Role |
|---|---|---|
| `Editor/EditorApplication.cs` | 1,640 | static application: Start/Draw/Shutdown, chrome, layout, plugin load, project/scene I/O, `ShaderBuild`, `PlayMode` |
| `Editor/EditorGameModule.cs` | 211 | `IGameModule`: opens the editor, seeds an empty scene, installs the built-in pipeline, shuts down |
| `Editor/EditorWindow.cs`, `EditorDockWindow.cs` | 554 / 120 | window base (rect, title bar, close box, grip, drag/resize, z-order, tabs, palette) and dock state |
| `Editor/{Hierarchy,Inspector,Project}Window.cs` | 410 / 720 / 971 | the three views; `ProjectWindow.cs` also holds `Project`, `ProjectFile`, `ProjectAssets` |
| `Engine.Managed.Profiler/ProfilerPanel.cs` | 224 | `IEditorPanel`: five frame-clock readouts, budget bar, reset |
| `Engine.BuildTool/{BuildPipeline,BuildToolOptions,BuildToolPaths,PipelineResult}.cs` | 337/108/323/69 | orchestrator; options; `VspPaths.yaml buildTool` reader; per-step results |
| `Compiler/CodeCompiler.cs` | 769 | dotnet builds, MSBuild solution build, HLSLCC compilation, shader-source staging |
| `Staging/Stager.cs`, `Packaging/{Packager,ProjectDescriptor}.cs` | 555 / 397 / 196 | run-directory staging; package copy + SHA-256 manifest; read-only descriptor |
| `Importer/{SourceImporter,MetaDocument,ImporterCatalog}.cs`, `Internal/{YamlSubset,PathUtilities,ProcessRunner}.cs` | 285/278/185; 831/287/128 | `.meta` sidecars and extension->importer table; standalone YAML codec, copy/normalisation, process capture |
| `Programs/VspBuildTool.Managed/{Program,BuildToolRunner}.cs` | 429 / 363 | CLI parser/exit codes; adapter sequencing library calls |
| `Tests/*.cs` (11) | 2,090 | 11 registered suites (3.6) |
| `Assembly/Assets/Scripts/{Game.cs, DemoProjectConfig.cs, UI/DemoHud.cs}` | 46 / 549 / 241 | game `IGameModule`; `Config/DemoProject.yaml` reader (~60 parameters); HUD layout + live canvas |
| `.../Rendering/LitCubeRenderPipeline.cs` | 1,213 | frame graph (Ground, Cube, disabled Diagnostics), engine self-tests, HUD wiring, physics scene |

## 3. Architecture and control flow

### 3.1 Editor vs game hosting: same host, different manifest

The launchers share their native code, parse the Windows command line into UTF-8 arguments and pass
them to `EngineMain`.
`GameEngine::ReadManifest` selects `editor.manifest` for `Launch_Editor.exe` and `game.manifest`
for other executable names. Both lists start with `Engine.Managed.dll` and `Engine.Managed.UI.dll`.
The runtime uses hostfxr to load the first assembly, then the managed bridge loads the remaining
assemblies in order and runs their `IManagedModule` bootstraps in the same `AssemblyLoadContext`.

```
Launch_Game.exe   -> Engine.Native.dll -> Engine.Managed.dll (bootstrap) -> Engine.Managed.UI.dll (installs UiFrameBridge)
                  -> GameAssembly.dll (Game.OnGameLoad)
Launch_Editor.exe -> ... same first two ... -> Engine.Managed.Profiler.dll (no IManagedModule) -> Editor.dll (EditorGameModule)
```

The "game module" is discovered lazily: on the first script-type query the bridge scans every loaded assembly for the first concrete `IGameModule` and calls `OnGameLoad`
(NativeBridge.cs:346-394). The native host asks for script types only after loading all manifest entries (Engine.cpp:494-513), so the editor's `EditorGameModule` is found
wherever it sits; a run whose assemblies declare no `IGameModule` is legal and renders nothing. Editor-as-application is therefore a data decision: `Editor.dll` is the
game assembly of the editor run. `EditorGameModule.OnGameLoad` opens the editor and, if the run has no pipeline, installs `BuiltinRenderPipeline` so the scene is visible
behind the editor (EditorGameModule.cs:37-71, 83-102). The editor consumes its host's scene rather than owning one: `Start` replaces the live scene only if it is empty
(EditorApplication.cs:209-233), and an empty scene is seeded with camera/sun/stage/cube (EditorGameModule.cs:110-188).

### 3.2 Per-frame path (UI)

```
RenderPipelineManager frames the frame: open pass, sky, pipeline passes, post-process
  UiFrameBridge.RenderFrame?.Invoke(cb, w, h)      [RenderPipelineManager.cs:210,240]
    -> UiSystem.RenderFrame                        [UiSystem.cs:212-256]
         canvases = {layoutCanvas, immediateCanvas, EditorCanvas}; input = UiInputState.Capture()
         canvas.Update(input, w, h) for each       (retained layout + hit test)
         UiRenderer.Render(cb, canvases, w, h, input, ImmediateOverlay)
             upload atlases; build UiDrawList; re-upload+rebuild if an atlas grew
             open IMGUIUtility frame, call the editor overlay, close frame
             record one dynamic VB/IB upload + one draw per texture run
  close pass, submit
```

The interface is drawn inside the engine's frame and render pass, after the game's passes (RenderPipelineManager.cs:199-214). The engine never names `UiSystem`; it
invokes delegates installed by `UiManagedModule` (UiFrameBridge.cs:24-41), and `UiSystem.Release` is called from `RenderPipelineManager.ReleaseActivePipeline`
(RenderPipelineManager.cs:370) while the device is alive. Two paradigms share the frame and one draw list: the retained tree (two-pass Update/Draw) and the immediate
layer (no tree; id-based hot/active/focused state). The editor is an immediate overlay (`UiSystem.ImmediateOverlay`, UiSystem.cs:99-107, EditorApplication.cs:247); the
game publishes retained canvases through `UiSystem.ImmediateCanvas`/`LoadLayout` (LitCubeRenderPipeline.cs:817-841, DemoHud.cs:132-142).

### 3.3 Editor lifecycle

`Start` (EditorApplication.cs:178-253): register `.assets` codec -> create three windows -> build menu/toolbar -> load optional panel plugin -> run self-tests -> read
`<exe>/Project/Config.yaml` -> open the default scene if the live scene is empty -> pick a main camera -> load the font -> publish `Draw` as the overlay. `Draw` (283-358)
per frame: shortcuts F2/F5/F6 -> sync font atlas -> capture scene record -> shader-build trigger -> backdrop -> menu bar -> toolbar -> layout -> hierarchy -> project ->
inspector -> status bar -> plugin panels -> one report after frame 3. `Shutdown` (256-277) clears the overlay only if it is still its own and drops all static state.

### 3.4 Profiler panel (plugin model)

The editor loads plugins by hard-coded assembly name `Engine.Managed.Profiler` from its executable directory, reuses an already-loaded instance, and instantiates the
first type implementing `IEditorPanel` (EditorApplication.cs:554-619). The panel is drawn bottom-right above the status bar in a rectangle read from
`Resource/profiler.yaml` (`panel.width/height`, 80-83, 647-662). The contract has two members (`Title`, `Draw(ui, bounds, font)`, IEditorPanel.cs:18-29); a plugin
references only `Engine.Managed.UI` (Engine.Managed.Profiler.csproj:17). A missing assembly is one log line and no panel. `ProfilerNative`
(`Engine.Managed/UI/ProfilerNative.cs:12-92`, native zones behind `ScriptBackend/Src/CSharp/Exports/ProfilerExport.cpp`) is declared but never called by the panel or anything else in the
managed tree.

### 3.5 Build tool: stages and artifacts

```
BuildPipeline.Run [BuildPipeline.cs:24-244]
  1 configuration VspPaths.yaml buildTool section (BuildToolPaths.TryLoad)
  2 import        .meta sidecars for every file under Assets (SourceImporter.Import)
  3 compile       dotnet build per managed project; MSBuild solution if one is found
  4 stage         run directory from build tree + engine resources (Stager.Stage)
  5 shaders       HLSLCC per .vsf -> <run>/Shaders/*.vsfo + *.shader.json; sources copied
  6 pack          Project/Config.yaml payload + PackageManifest.yaml (SHA-256 per file)
CLI [Program.cs:135-158 -> BuildToolRunner]
  import | compile | stage | build(=compile+stage) | pack | all(=import+compile+stage+pack) | shaders
```

The CLI does not call `BuildPipeline.Run`; the only caller in the tree is `Engine/Intermediate/buildtool-smoke/Program.cs:524` (a build artifact), so `all` never compiles
shaders and no command runs the documented order. Artifacts actually produced: `.meta` YAML sidecars (fileFormatVersion, guid, type,
Importer{type,serializedVersion,settings}, references; MetaDocument.cs:214-241); `<name>.vsfo` + `<name>.shader.json` plus copied `.vsf`/`.hlsl` sources
(CodeCompiler.cs:280-353, 622-671; asserted by RunAcceptance.VspBuildTool.ps1:87-100); a flat run directory (host executables, EngineHost, all managed assemblies,
manifests, vulkan-1.dll, HLSLCC, VspBuildTool, `Config/Resource/Locales/Shaders/Ui/Assets/Project`, staged .NET runtime; Stager.cs:117-151, 297-499); a package directory
plus `PackageManifest.yaml` (Packager.cs:302-363).

### 3.6 Self-test harness

```
Editor run only: EditorApplication.Start -> RunSelfTests    [EditorApplication.cs:207,1015-1037]
  SelfTestRegistry.LoadSuitesFromTestAssembly()             [SelfTestRegistry.cs:91-170]
    loads <exe>/VspTests.dll by path into the bridge load context; invokes
    VspTests.RegisteredSelfTests.RegisterAll() by reflection; runs each registered suite
RegisteredSelfTests.RegisterAll registers 11 suites         [RegisteredSelfTests.cs:32-47]:
  YAML layer, project config codec, .meta codec, .assets scene codec, editor project operations,
  play mode, editor window, editor windows+chrome, shader build, immediate UI, immediate UI refusals
Game run: LitCubeRenderPipeline's first frame runs engine self-tests inline:
  PhysicsSelfTest, SoftBody.RunSelfTest, Resource.RunSelfTest, IMGUIUtility.RunSelfTest,
  Mesh known-answer checks                  [LitCubeRenderPipeline.cs:432,469,488,513]
```

Each suite returns its failed-check count and emits one `[PASS]/[FAIL]` line per check plus `SUMMARY: n of m check(s) passed`; acceptance matches those summaries by exact
count (RunAcceptance.VspEditor.ps1:125-136) and asserts editor log lines for chrome, keyboard play and shader recompilation (149-162).

## 4. Interfaces and contracts

**Managed extension points** (declared in `Engine.Managed`): `IManagedModule.OnLoad` (installed by `UiManagedModule`, UiManagedModule.cs:19-27);
`IGameModule.OnGameLoad/OnGameUnload` (implemented by `Game` and `EditorGameModule`); `IEditorPanel` (implemented by the profiler, discovered by name);
`UiFrameBridge.RenderFrame/Release` (written only by the UI wrapper, called only by `RenderPipelineManager`); `SelfTestRegistry.Register`/`GetSuites` (written only by
`VspTests`).

**Native boundary.** None of the analyzed assemblies declares P/Invoke directly; they reach it through `Engine.Managed`. The font path is `Font` -> `TextApi.VspText_*`
(TextApi.cs:18-60) -> native text service; theme/metrics/strings go through `EngineConfiguration.Get*` -> `VspConfig_*` (EngineConfiguration.cs:86-117) reading `ui.yaml`,
`editor.yaml`, `profiler.yaml`. `UiNativeBridge.cs` binds the native retained/immediate UI ABI (`VspLayout_Create/Destroy/SetProperty*/Layout/HitTest`,
`VspUI_BeginFrame/SubmitFrame/Push*/PopEvent`, UiNativeBridge.cs:14-233; exports at `ScriptBackend/Src/CSharp/Exports/UiExport.cpp`), but no code in these assemblies calls those wrappers.

**Configuration keys consumed** (missing key -> 0/empty): `ui.yaml` (`theme.*` 14 colours + 8 metrics, `text.*`, `widgets.*`, `renderer.shaderName` = UiQuad,
`renderer.maxQuadCount`, `layout.fileExtension`); `editor.yaml` (`colors.*`, `iconColors.*`, `metrics.*`, `strings.*`, `catalog.*`, `project.*`, `tools.*`);
`profiler.yaml` (`panel.*`, `metrics.*`, `labels.*`).

**Documents.** `Project/Config.yaml` is read twice with different models: `Editor.ProjectFile.TryLoad` (ProjectWindow.cs:338-422) and
`Engine.BuildTool.ProjectDescriptor.TryLoad` (ProjectDescriptor.cs:81-146). The editor reads `project.{name,version,gameAssembly,defaultScene}`,
`paths.{shaderSourceDirectory,assetDirectory,sourceDirectory,outputDirectory}`, `build.*`, `resources.saveFormat`, `packaging.*`; the build tool reads
`project.{name,version}`, `paths.{assetDirectory,shaderSourceDirectory}`, `build.*`, `packaging.*` and never `gameAssembly/sourceDirectory/outputDirectory/saveFormat`.
Editor run-directory contract: `<exe>/Project/Config.yaml` (ProjectWindow.cs:291-331), content resolved against the executable directory (207-250); the game instead uses
a CWD-relative `Config/DemoProject.yaml` (DemoProjectConfig.cs:32,304).

**Build tool CLI** (Program.cs:384-427): `import|compile|stage|build|pack|all|shaders|list`; options
`--root --paths --config --platform --output --project --assets --msbuild --hlslcc --shader-source --runtime-source --build --clean --list --dry-run --verbose --help`;
exit codes 0 success, 1 step failed/refused, 2 unusable command line (93-96). The editor drives the same executable with shader-only flags
`--shaders --config --platform --output --shader-source --hlslcc` (EditorApplication.cs:1158-1176).

## 5. Threading, lifetime and ownership

- Everything here runs on the engine's managed frame thread: no threads, tasks, locks, atomics or pools exist in the module sources (grep: no
  `Thread`/`Task`/`Parallel`/`lock`/`Interlocked`). A UI frame is one BeginFrame/EndFrame pair; a second BeginFrame is refused with a log (IMGUIUtility.cs:152-172).
- The editor is process-global and single-instance: all state is `static` (EditorApplication.cs:90-116), `Start` is idempotent (178-184), `Shutdown` clears only what it
  created (256-277) and removes the overlay only if the delegate is still its own. `EditorGameModule` owns the fallback pipeline and clears
  `RenderPipelineManager.ActivePipeline` before shutting the editor down (EditorGameModule.cs:194-209); `Game.OnGameUnload` does the same (Game.cs:39-45).
- `UiRenderer` owns the device objects (`Dispose`, UiRenderer.cs:279-293); `Font` owns a native handle plus an atlas texture (Font.cs:196-206); canvases own no device
  resources (UiSystem.cs:290-297). The plugin instance is only dereferenced on `Shutdown` (EditorApplication.cs:274); there is no plugin unload.
- `SelfTestRegistry` caches "load attempted" for the process lifetime (SelfTestRegistry.cs:60-98); `Project.Publish` is global mutable state that suites save/restore
  (EditorUiSelfTest.cs:215-273); `PlayMode` writes global `Time.TimeScale` and snapshots it on entry (EditorApplication.cs:1400-1448).

## 6. Build products and wiring

Every managed project is a `net10.0`/x64 library with no runtimeconfig and no TFM/RID/config output subdirectory; output is flat in `Engine/Binaries/<Configuration>/`
(Managed.Build.props:27, 55-58). Only the CLI is an executable (VspBuildTool.Managed.csproj:22-25, 38-41). `Engine.Managed` runs a shader-compile MSBuild target after
build (Engine.Managed.csproj:44-48); the game stages its own content in five post-build targets - shaders, UI layouts, locales, project config, project config+assets
(Assembly.csproj:48, 65, 75, 94, 116).

| Assembly | Product | Links |
|---|---|---|
| Engine.Managed | Engine.Managed.dll | native exports via its own DllImports |
| Engine.Managed.UI | Engine.Managed.UI.dll | Engine.Managed |
| Engine.Managed.Profiler | Engine.Managed.Profiler.dll | Engine.Managed.UI |
| Editor | Editor.dll (`VspEditor`) | Engine.Managed, Engine.Managed.UI; `InternalsVisibleTo VspTests` (Editor.csproj:32-34) |
| Engine.BuildTool | Engine.BuildTool.dll | none |
| VspBuildTool | VspBuildTool.exe + .dll + runtimeconfig | Engine.BuildTool |
| VspTests | VspTests.dll | Editor, Engine.BuildTool, Engine.Managed, Engine.Managed.UI |
| GameAssembly | GameAssembly.dll | Engine.Managed, Engine.Managed.UI |

The two build descriptions agree only partially: `.slnx` adds managed `BuildDependency` edges to `Launch_Game` (Profiler, Editor, Assembly) and `Launch_Editor` (Profiler,
Editor, Assembly, VspBuildTool) (VspEngine.slnx:46-55) and always includes `VspTests.csproj`; `Managed/CMakeLists.txt` builds `VspTests` only under `ENGINE_BUILD_TESTS`
and declares `DEPENDS ManagedEditor ManagedGameAssembly` although `VspTests.csproj` has no reference to `Assembly` (CMakeLists.txt:44-47). The top-level `CMakeLists.txt`
and `CMake/` those files reference are absent from the working tree. Run-directory staging is described three times: `VspPaths.yaml buildTool.stageFiles` (107-134; all
managed assemblies, HLSLCC, VspBuildTool, Engine.BuildTool, vulkan-1.dll, both Launch executables and manifests - but no `VspTests.dll`), the managed `Stager`
(Stager.cs:29-151), and `Engine/Tools/Build/StageRuntime.ps1` (called by native CMake and VS post-build).

```
Engine.Managed <- Engine.Managed.UI <- Engine.Managed.Profiler, Editor
VspTests -> {Editor, Engine.BuildTool, Engine.Managed, Engine.Managed.UI}
GameAssembly -> {Engine.Managed, Engine.Managed.UI};  Engine.BuildTool -> (nothing)
```

## 7. Key implementation details

- **UI draw pipeline.** Each quad's clip-space corners are computed on the CPU (`NativeMath.BuildOrthographicPixelSpace`, UiTypes.cs:244-249, Canvas.cs:118-122); a frame
  is one VB/IB upload and one draw per run of quads sharing a bindless texture slot (UiTypes.cs:131-185, UiRenderer.cs:299-366). Capacity is `renderer.maxQuadCount` =
  4096 quads; overflow is truncated and logged (51-57, 308-316). The pipeline is depth-tested, depth-write off, no culling, alpha-blended (373-424).
- **Fonts.** Shaping/rasterisation are native; the managed font caches a glyph-quad buffer and re-uploads the coverage atlas when the native version changes
  (Font.cs:118-194); a glyph first rasterised while building the list forces an upload plus a second list build in the same frame (UiRenderer.cs:208-243).
- **Retained layout.** `UiLayoutLoader` accepts 4 element types (Text, Button, Image, Panel), colours as theme role names or `#RGB/#RRGGBB/#RRGGBBAA`, and binds elements
  to code by `name` (UiLayoutLoader.cs:60-260; `UiSystem.FindElement`, UiSystem.cs:187-200). Layouts resolve against `<exe>/Ui` (`Application.UiLayoutDirectory`,
  UiSystem.cs:299-314).
- **Immediate layer.** Identity is a caller-supplied `int`; one widget is hot/active/focused at a time; a press becomes a drag past `theme.clickDragThreshold`
  (IMGUIUtility.cs:50-102, IMGUIUtility.Interaction.cs:52-90). Controls are partial-class files (Button, Toggle, Slider, Scrollbar, InputField, Dropdown, ListBox, Menu,
  TabBar, TreeNode, Panel, Window, ColorPicker, NumericField, ImageButton, Label, Text, Image, VerticalSlider) plus a flow-layout cursor (IMGUIUtility.cs:216-282).
- **Editor windows.** A window owns its rectangle, drag, resize, z-order and visibility; the base class draws chrome then calls the subclass's `OnGUI` with `Ui`, `Font`
  (nullable) and `ContentBounds` set (EditorWindow.cs:266, 307-367). Interaction ids are per-window via a caller-supplied base id (EditorApplication.cs:57-58). Layout is
  a hard-coded left column (hierarchy over project) plus right inspector, falling back to one column when narrow (EditorApplication.cs:383-426).
- **Play mode is a clock setting.** No world copy or snapshot: `Play` snapshots `Time.TimeScale` and sets 1, `Pause` sets 0, `Stop` restores the snapshot and resets
  counters; seconds accumulate from `Time.UnscaledDeltaTime`, frames from `Time.FrameCount` (EditorApplication.cs:1392-1638). `Step` runs the clock for one frame and
  clears itself on the next frame number (1560-1569).
- **Editor shader trigger.** The editor hashes object handles, parent handles, names and component type names into a scene signature (EditorApplication.cs:1252-1269) and
  runs `VspBuildTool.exe --shaders ...` when the signature differs or play starts; the signature is stored even when the build fails, to avoid retrying every frame
  (1064-1077, 1112-1209). `project.build.compileShadersAtBuild` gates it (1104).
- **Asset identity.** The build tool mints a GUID once and never regenerates a usable one; it migrates legacy `.vmeta` to `.meta` and only reports orphan sidecars
  (SourceImporter.cs:68-124, 140-240; MetaDocument.cs:64-85). Importer defaults come from a static extension table (ImporterCatalog.cs:33-181); the settings are written
  to the sidecar and read nowhere else in the repository (no hits for filterMode/scale/compression/unitsPerMeter outside the importer).
- **Packaging and tool process handling.** The package is assembled in a temporary sibling directory, hashed from the finished tree, then moved into place; the manifest
  records project name/version, generator, UTC timestamp, counts and per-file path/bytes/sha256 (Packager.cs:104-152, 302-363). Every build step returns a result object;
  tools are located by probing environment, vswhere and Program Files; a missing tool is a result, not an exception; external arguments are passed as `ArgumentList`
  entries (ProcessRunner.cs:11-40, CodeCompiler.cs:543-620).

## 8. Observed gaps and underspecified details

**Hosting and editor**

- **G-EDITOR-01 - The editor is reachable only as the whole application.** `EditorApplication.Start` is called only by `EditorGameModule.OnGameLoad`
  (EditorGameModule.cs:48) and `game.manifest:3-6` never loads `Editor.dll`, so the "game opened the editor over its own run" case handled by `Start`/`Shutdown`
  (EditorApplication.cs:209-218, 263-268) has no entry point.
- **G-EDITOR-02 - Layout freezes after the first click.** Any press inside any window sets `hasMovedAWindow` (EditorApplication.cs:361-371) and `LayoutWindows` then
  returns before assigning any rectangle (383-393); after the first interaction the editor never re-lays-out on resize (only `ClampToViewport` bounds windows). The flag
  is set by a click, not a move.
- **G-EDITOR-03 - Docking is state without a layout engine.** `DockSide/DockedBounds/DockTo/Undock` exist (EditorDockWindow.cs:44-90) but no code lays windows out by dock
  side; the default layout ignores `DockSide` (EditorApplication.cs:383-426) and only self-tests call `DockTo` (EditorWindowSelfTest.cs:287-310). A dragged-out window can
  never be docked back except by API call.
- **G-EDITOR-04 - The plugin model is one hard-coded plugin.** The editor searches exactly `Engine.Managed.Profiler` (EditorApplication.cs:556) and returns the first
  `IEditorPanel` (593-609); a second plugin assembly or a second panel in the same assembly is ignored. The editor also reads `profiler.yaml panel.*` unconditionally when
  the plugin is absent (80-83).
- **G-EDITOR-05 - The project model and codec are embedded in the project window.** `ProjectWindow.cs` (971 lines) contains `Project` (122), `ProjectFile` (285),
  `ProjectAssets` (504) and the window (635); the build tool re-declares the descriptor model and `PackagingEntry` (ProjectDescriptor.cs:8 vs ProjectWindow.cs:60) with
  divergent key sets (Section 4), so a descriptor member's effect depends on which tool reads it.
- **G-EDITOR-06 - The shader-build trigger ignores content that affects shaders.** The signature covers handles, parents, names and component type names only
  (EditorApplication.cs:1252-1269); material colours/keywords, lights and stored shader names cannot trigger a rebuild. The editor also requires `VspBuildTool.exe` and
  `HLSLCC.exe` beside the executable and only logs when they are missing (1129-1143). `AddTab/TabCount/ActiveTabIndex` (EditorWindow.cs:195-208) have no caller, so the
  tab-bar branch (370-383) is never exercised in a real run.

**UI wrapper**

- **G-MUI-01 - A second, unused native UI stack is declared in the managed tree.** `UiNativeBridge.cs` wraps the whole native `VspLayout_*`/`VspUI_*` ABI
  (UiNativeBridge.cs:98-336) and `ScriptBackend/Src/CSharp/Exports/UiExport.cpp` exports it, but no managed code references those wrappers; the live path is the managed `Canvas`/`UiRenderer`.
  The native UI module and `Render/UIRenderer` likewise have no callers, so two retained-mode implementations and two renderers exist with one used. The declared native
  profiler reader (`ProfilerNative`, `ProfilerExport.cpp`) is in the same state: no managed caller.
- **G-MUI-02 - The engine's UI shader is project content, not engine content.** `UiRenderer` loads shader `UiQuad` (UiRenderer.cs:49,105-109; `renderer.shaderName` at
  Engine/Resources/Resource/ui.yaml:119), but `Engine/Resources/Shaders/Runtime` contains no `UiQuad.vsf`; the only source is `Assembly/Assets/Shaders/UiQuad.vsf`
  (compiled to `UiQuad.vsfo`, asserted by RunAcceptance.VspBuildTool.ps1:88). A project without that shader gets no interface, and the editor's overlay depends on the
  game's content.
- **G-MUI-03 - Test code ships inside runtime assemblies.** `IMGUIUtility` carries a 755-line self-test partial (`IMGUIUtility.SelfTest.cs:26-755`) inside
  `Engine.Managed.UI`; the game pipeline executes it plus engine self-tests on first frame (LitCubeRenderPipeline.cs:432-528), and `Engine.Managed` also contains
  rendering self-test files. Shipped binaries carry test logic and a second execution path distinct from the registered-suites harness.

**Build tool**

- **G-TOOLS-01 - The 5-step pipeline has no production caller and `all` omits shaders.** `BuildPipeline.Run` is called only from a build artifact
  (`Engine/Intermediate/buildtool-smoke/Program.cs:524`); the CLI dispatches individual library calls (Program.cs:135-158) and `RunEverything` runs
  import->compile->stage->pack with no shader step (BuildToolRunner.cs:179-197).
- **G-TOOLS-02 - The tool cannot rebuild the tool chain it belongs to.** `CollectManagedProjectPaths` enumerates `Engine/Source/Runtime/Managed/**/*.csproj`, `Engine/Source/Programs/**/*.csproj` and `Engine/Source/Tests/**/*.csproj` (including `Tests/VspTests.csproj`) plus `Assembly/Assembly.csproj`, skipping `Engine.BuildTool.csproj` because the running tool has it loaded (`Engine/Source/Programs/Engine.BuildTool/Compiler/CodeCompiler.cs:26-37, 439-476`);
  `VspBuildTool.Managed.csproj` is never built. `compile` can therefore produce a run whose build tool is older than the sources it built.
- **G-TOOLS-03 - Three staging implementations disagree about the run directory.** `StageRuntime.ps1` stages engine `Config/Locales/Resource` and project content with
  project override (Engine/Tools/Build/StageRuntime.ps1); the game's csproj copies only project content (Assembly.csproj:48-128); `Stager` fills each destination from
  exactly one source, preferring the flat run tree (Stager.cs:297-347). A flat run tree already contains project-created `Config/DemoProject.yaml` and
  `Locales/<project>.yaml`, so `VspBuildTool stage` into a fresh directory copies those and skips `Engine/Resources/Config/VspPaths.yaml` and the engine locales.
- **G-TOOLS-04 - A normal stage does not produce a testable run.** `buildTool.stageFiles` lists every managed assembly except `VspTests.dll` (VspPaths.yaml:107-134); the
  test assembly reaches a run directory only because acceptance builds it there (RunAcceptance.VspEditor.ps1:49,70-74; AcceptanceTestHelpers.ps1:77-98).
  `VspBuildTool stage` output silently disables suite loading (SelfTestRegistry.cs:107-113).
- **G-TOOLS-05 - The native build is out of the tool's hands, though the tool names it.** `CodeCompiler` invokes MSBuild on the configured solution when found in the
  repository root and refuses solutions inside build-output directories (CodeCompiler.cs:454-541); it never invokes CMake. The CLI help and acceptance scripts describe
  the native tree as CMake-built (Program.cs:397; RunAcceptance.VspBuildTool.ps1:41-44; RunAcceptance.VspEditor.ps1:66), so `compile` either runs a VS-18-only `.slnx`
  through MSBuild or builds no native code.
- **G-TOOLS-06 - Dry-run does not stop compilation.** `--dry-run` is implemented only in import, stage and pack (SourceImporter.cs:35; Stager.cs:65-151;
  Packager.cs:41-89); `CodeCompiler` has no dry-run parameter (no `DryRun` under Compiler/), so a dry run of the pipeline would still run `dotnet build`/`MSBuild`
  (BuildPipeline.cs:117-141).
- **G-TOOLS-07 - The packager ships editor binaries and non-reproducible metadata.** The descriptor's `packaging.files` includes `Editor.dll` and
  `Engine.Managed.Profiler.dll` (Assembly/Project/Config.yaml:39-42) but not `VspBuildTool.exe`/`Engine.BuildTool.dll` (31-42), so a packaged editor loses its shader
  build; the manifest embeds `generatedAtUtc` (Packager.cs:345-351), so identical payloads produce different manifests.
- **G-TOOLS-08 - A declared test dependency is unused and a declared build dependency is wrong.** `VspTests.csproj:27` references `Engine.BuildTool`, but no test under
  `Tests/` references the `VspEngine.BuildTool` namespace (grep: none); CMake declares `ManagedTests DEPENDS ManagedGameAssembly` while the project has no `Assembly`
  reference (Managed/CMakeLists.txt:47, VspTests.csproj:24-29). The build tool's API is effectively untested while the graph says otherwise.
- **G-TOOLS-09 - Acceptance suite matching is not one-to-one.** The editor script matches suites by `SUMMARY: n of m` strings, and two expectations are the identical
  `SUMMARY: 12 of 12 check(s) passed` (RunAcceptance.VspEditor.ps1:126,130); one passing suite satisfies both entries, so a suite that never ran while its 12-check
  sibling passed is not caught.

## 9. f1-relevant facts

| f1 node | As-is | Evidence |
|---|---|---|
| `Launch.exe` -> `LaunchWindows` -> `PreInit` -> `SetEnvironment` | `Launch_Game.exe` and `Launch_Editor.exe` share the launcher. The engine selects the assembly list by executable name. | `LaunchWindows.cpp`, `GameEngine.cpp` |
| `LoadNativeLibrary` -> `Engine.Native.dll` | `Engine.Native.dll` (single shared library) via `LoadLibrary`; different name | LaunchHost.cpp:524-566 |
| `LoadEngineManagedLibraryFromLibraryList` -> `Engine.Managed.dll, Engine.Managed.UI.dll, Engine.Managed.IMGUI.dll, Engine.Managed.Physics.dll, Engine.Managed.Profiler.dll` | manifests list Engine.Managed (bootstrap via hostfxr), Engine.Managed.UI, optional Profiler, then GameAssembly or Editor. **No Engine.Managed.IMGUI.dll and no Engine.Managed.Physics.dll exist**: IMGUI is namespace/files inside Engine.Managed.UI; physics wrappers are inside Engine.Managed (Physics/*.cs) | game.manifest:3-6, editor.manifest:3-7; project list |
| `LoadAssembly` -> `Assembly-CSharp.dll` | `GameAssembly.dll` (project `Assembly/Assembly.csproj`, namespace `Assembly`); the editor run loads `Editor.dll` as its application assembly | Assembly.csproj:12; editor.manifest:7 |
| `InitEngineManagedAndAssembly` | no single step: UI wrapper installs its frame bridge at load (`IManagedModule`), then the first script-type query lazily calls the one `IGameModule.OnGameLoad`; there is no dedicated assembly/game init API | UiManagedModule.cs:21-27; NativeBridge.cs:346-394 |
| `Shutdown` -> `RequestAppExit` -> `AppExit` | editor menu calls `Application.RequestExit()` (EditorApplication.cs:1000-1004); module teardown is `OnGameUnload` -> `RenderPipelineManager.ReleaseActivePipeline` -> `UiFrameBridge.Release` -> `NativeBridge.UnloadGameModule` | EditorGameModule.cs:194-209; RenderPipelineManager.cs:360-375; NativeBridge.cs:574-590 |
| f1 artifact names | as-is: Engine.Native.dll, Engine.Managed.dll, Engine.Managed.UI.dll, Engine.Managed.Profiler.dll, Editor.dll, GameAssembly.dll, VspTests.dll (acceptance-built), VspBuildTool.exe, Engine.BuildTool.dll, HLSLCC.exe, game.manifest/editor.manifest | VspPaths.yaml:107-134; VspBuildTool.Managed.csproj:22-41 |

f1 mismatch to reconcile: f1 fixes the managed library list in code and includes IMGUI and Physics modules; as-is takes the list from data (manifest), loads the UI
wrapper conditionally and has no IMGUI/Physics assemblies. f1 has no editor node at all, while as-is has a dedicated editor application path.
