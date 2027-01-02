# Editor workspace

The Editor now opens as a docked workspace with a menu bar, tool strip, Scene and Game viewport tabs, Hierarchy, Inspector, Project, Console, and Profiler panels.

## Controls

- `F5` starts or pauses Play mode.
- `F6` stops Play mode, tears down the running scripts and restores the pre-play scene.
- **File > New Scene** and **Project > Scene > Create** create and open an empty scene in the selected folder. Enter a name and press Enter. Each new scene is a single `.uassets` file. Existing scenes keep their files and IDs.
- **File > Save Scene As** saves a copy as the active scene. Double-click a scene in Project or use **File > Open Selected Scene** and confirm to switch. Save edits before switching. Escape cancels the dialog.
- `F2` and `Ctrl+S` save the current scene. **File > Reload Scene** reads it back. Restarting the editor opens the configured default scene.
- On startup the Editor scans `Assembly/Assets`. Project and Inspector refresh automatically when files or folders change there. The Editor saves scene packages in the same source tree. A **Reference** label means only the identity and metadata have been imported. **Modified** means the source is newer than its package. Use **Project > Refresh** to import all supported sources.
- In Scene view, click a mesh to select it. Press `F` or click Frame to center the selected object.
- Hold the right mouse button and drag to orbit. The camera keeps the point you pressed centered throughout the drag. On a mesh, it uses the nearest surface under the cursor. In empty space, it uses a point along the cursor ray at the current orbit distance. Alt + left drag also orbits.
- Middle drag pans, and the wheel or Alt + right drag zooms. In perspective, hold the right button and use WASD to move the camera and target together, Q/E for height and Shift for speed.
- Click Perspective or Orthographic in the Scene header. The highlighted button shows the active projection. Switching keeps the camera position, target and orientation fixed. Orthographic zoom is remembered until you dolly in perspective or frame a selection.
- Edit Inspector fields directly. Enter or clicking elsewhere commits a number or color. Save also commits the focused field. File > Reload Scene restores the saved values, including a Camera component's projection and orthographic size.
- Right-click a Hierarchy row to open the create/delete menu. Right-click empty Hierarchy space to create an object. Escape or clicking outside dismisses it.
- Game view shows the active game camera and forwards input to game UI only inside the image while Play mode is running.
- Click a folder in Project to see its direct subfolders and files. Click a subfolder to open it, or use the arrows in the tree to expand and collapse branches independently. Search includes descendants of the selected folder.
- View > Reset Workspace restores the default panel sizes and visibility.

## Materials and render pipeline assets

1. Choose **Material** in Project, then **Create**. Select the new `.mat` file and choose a compiled shader in Inspector. Changing the shader resets its overrides. Edit float, vector and color properties directly. Colors accept `#RRGGBB` or `#RRGGBBAA`. Committed edits save the source and refresh its imported package.
2. For a mesh, select a scene object and choose the asset under **Mesh Renderer > Material**. Renderers share the asset. Save the scene to persist the assignment.
3. For a sky, choose the **Skybox** shader on a separate material. The [default sky material](../Assembly/Library/Materials/DefaultSkybox.mat) defines the gradient, sun direction, intensity and falloffs.
4. Choose **Render Pipeline** in Project and click **Create**, or select an existing [configuration](../Assembly/Assets/Rendering/Default.yaml). Set **Script**, **Skybox**, clear color, shadow resolution and distance, Bloom intensity and threshold. **None** shows the clear color. Use **Set Active** or the **Rendering** menu to switch configurations.

[Project/Graphics.yaml](../Assembly/Project/Graphics.yaml) stores the selected asset path relative to Assets. The asset requires a `script` field with the fully qualified class name. The optional `skybox` field accepts a project material path relative to Assets, a `Library/Materials/` path, or `null` to show the clear color. The editor and game reload graphics settings, the selected asset and its sky material between frames. A failed reload keeps the last working pipeline.

To add a pipeline, create a public, concrete `RenderPipeline` subclass with a public parameterless constructor in the game assembly. Override `Configure(RenderPipelineAsset asset)` to return mesh passes in draw order. The editor calls this method during validation as well. Rebuild the assembly and restart the editor to discover new or changed scripts. Select the class in **Script** and click **Set Active**. See [Cartoon](../Assembly/Assets/Scripts/Rendering/CartoonRenderPipeline.cs) for an outline and cel pass, [PBR](../Assembly/Assets/Scripts/Rendering/PBRRenderPipeline.cs) for a single shaded pass, and [Default](../Assembly/Library/Rendering/DefaultRenderPipeline.cs) for material-driven rendering.

The [shader library](../Assembly/Library/ShaderLibrary) contains shared `<Vsp/...>` includes and the engine's runtime shaders. The two examples use [TestSurface](../Assembly/Assets/Shaders/TestSurface.vsf) and set `UseMaterialShader` to false to keep their own passes while reading the mesh material's color and surface properties.

## Workspace state

Panel widths and the bottom panel height are saved beside the loaded project configuration in `User/Workspace.json`.

The Scene camera is editor state and is never serialized into the scene. The Hierarchy capture used for drawing omits mesh geometry and material payloads. Scene saves still use the full capture.

The Console stores the most recent 1,000 managed log messages and supports severity and text filters. Native messages that do not pass through the managed `Debug` facade do not appear there.

Shader recompilation runs as a debounced background BuildTool process. The editor keeps rendering while the compiler runs and reports completion or failure in the Console and status bar.

## Current limits

Scene selection uses mesh bounding boxes. Transform gizmos, undo/redo, and free-form tab docking remain future work.

The focused headless regression executable is built from `Engine/Source/Tests/EditorRegression/EditorRegression.csproj`. It covers workspace layouts, clipping, input focus, dropdown ownership, Scene picking math, deep hierarchies, and existing IMGUI and window controls.
