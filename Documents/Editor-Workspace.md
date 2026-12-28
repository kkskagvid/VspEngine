# Editor workspace

The Editor now opens as a docked workspace with a menu bar, tool strip, Scene and Game viewport tabs, Hierarchy, Inspector, Project, Console, and Profiler panels.

## Controls

- `F5` starts or pauses Play mode.
- `F6` stops Play mode.
- `F2` and `Ctrl+S` save the current scene.
- Scene view supports right drag orbit, middle drag pan, wheel zoom, `F` frame selection, and click selection.
- Game view shows the active game camera and forwards input to game UI only inside the image while Play mode is running.
- The Project panel contains an expandable file tree rooted at the project's asset directory beside the asset list. It filters by name or path, expands and collapses folders, and selects files directly in the browser.
- View > Reset Workspace restores the default panel sizes and visibility.

Panel widths and the bottom panel height are saved beside the loaded project configuration in `User/Workspace.json`.

The Scene camera is editor state and is never serialized into the scene. The Hierarchy capture used for drawing omits mesh geometry and material payloads. Scene saves still use the full capture.

The Console stores the most recent 1,000 managed log messages and supports severity and text filters. Native messages that do not pass through the managed `Debug` facade do not appear there.

Shader recompilation runs as a debounced background BuildTool process. The editor keeps rendering while the compiler runs and reports completion or failure in the Console and status bar.

## Current limits

Scene selection uses mesh bounding boxes. Transform gizmos, undo/redo, and free-form tab docking remain future work. Play mode continues to use the existing live scene and clock behavior, so Stop does not restore a scene snapshot.

The focused headless regression executable is built from `Engine/Source/Tests/EditorRegression/EditorRegression.csproj`. It covers workspace layouts, clipping, input focus, dropdown ownership, Scene picking math, deep hierarchies, and existing IMGUI and window controls.
