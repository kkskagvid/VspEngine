# Editor workspace

The Editor now opens as a docked workspace with a menu bar, tool strip, Scene and Game viewport tabs, Hierarchy, Inspector, Project, Console, and Profiler panels.

## Controls

- `F5` starts or pauses Play mode.
- `F6` stops Play mode, tears down the running scripts and restores the pre-play scene.
- `F2` and `Ctrl+S` save the current scene.
- In Scene view, click a mesh to select it. Press `F` or click Frame to center the selected object.
- Hold the right mouse button and drag to orbit. The camera keeps the point you pressed centered throughout the drag. On a mesh, it uses the nearest surface under the cursor. In empty space, it uses a point along the cursor ray at the current orbit distance. Alt + left drag also orbits.
- Middle drag pans, and the wheel or Alt + right drag zooms. In perspective, hold the right button and use WASD to move the camera and target together, Q/E for height and Shift for speed.
- Click Perspective or Orthographic in the Scene header. The highlighted button shows the active projection. Switching keeps the camera position, target and orientation fixed. Orthographic zoom is remembered until you dolly in perspective or frame a selection.
- Edit Inspector fields directly. Enter or clicking elsewhere commits a number or color. Save also commits the focused field. File > Reload Scene restores the saved values, including a Camera component's projection and orthographic size.
- Right-click a Hierarchy row to open the create/delete menu. Right-click empty Hierarchy space to create an object. Escape or clicking outside dismisses it.
- Game view shows the active game camera and forwards input to game UI only inside the image while Play mode is running.
- Click a folder in Project to see its direct subfolders and files. Click a subfolder to open it, or use the arrows in the tree to expand and collapse branches independently. Search includes descendants of the selected folder.
- View > Reset Workspace restores the default panel sizes and visibility.

Panel widths and the bottom panel height are saved beside the loaded project configuration in `User/Workspace.json`.

The Scene camera is editor state and is never serialized into the scene. The Hierarchy capture used for drawing omits mesh geometry and material payloads. Scene saves still use the full capture.

The Console stores the most recent 1,000 managed log messages and supports severity and text filters. Native messages that do not pass through the managed `Debug` facade do not appear there.

Shader recompilation runs as a debounced background BuildTool process. The editor keeps rendering while the compiler runs and reports completion or failure in the Console and status bar.

## Current limits

Scene selection uses mesh bounding boxes. Transform gizmos, undo/redo, and free-form tab docking remain future work.

The focused headless regression executable is built from `Engine/Source/Tests/EditorRegression/EditorRegression.csproj`. It covers workspace layouts, clipping, input focus, dropdown ownership, Scene picking math, deep hierarchies, and existing IMGUI and window controls.
