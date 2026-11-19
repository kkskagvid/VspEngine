using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.Loader;

using VspEngine;
using VspEngine.Assets;
using VspEngine.Rendering;
using VspEngine.UI;
using VspEngine.UI.IMGUI;
using VspEngine.UI.Plugins;

namespace VspEditor
{
	/// <summary>
	/// THE EDITOR'S ENTRY POINT, named by whoever wants it open.
	///
	/// The editor is a separate managed module (Editor.dll) next to the engine,
	/// so its lifetime is explicit: the run that loads it calls
	/// <see cref="Start"/>, the engine keeps owning WHEN the frame is drawn because
	/// this class only publishes an overlay of the engine's UI frame
	/// (<see cref="UiSystem.ImmediateOverlay"/>), and <see cref="Shutdown"/> takes
	/// the overlay back and forgets the editor's state.
	///
	/// WHAT STARTING DOES, in order: it registers the .assets scene codec, it runs
	/// every editor self-test, it opens the project the run staged, it reads that
	/// project's default scene, and it publishes the editor's views. A step that
	/// fails is LOGGED and does not stop the others: an editor that cannot read its
	/// project still opens.
	///
	/// THE VIEWS ARE THREE WINDOWS - <see cref="HierarchyWindow"/>,
	/// <see cref="InspectorWindow"/> and <see cref="ProjectWindow"/> - laid out by
	/// this class and drawn by the windows themselves, which is what "the drawing
	/// lives in OnGUI" means. This class owns the chrome around them (the menu bar,
	/// the toolbar and the status bar), the layout, the selection and the editor's
	/// own services: the project, the scene file, the play state and the shader
	/// build the editor asks VspBuildTool for.
	///
	/// Nothing here decides that this run IS the editor: its configuration
	/// (--editor) is what made Editor.dll the application, and
	/// <see cref="EditorGameModule"/> is what calls in once the engine loaded it.
	///
	/// Nothing throws.
	/// </summary>
	public static class EditorApplication
	{
		// -----------------------------------------------------------------
		// The editor's windows and its chrome
		// -----------------------------------------------------------------

		// The id the first window is submitted with. Each window uses a STRIDE of ids
		// because EditorDockWindow needs three of its own (the close box, the title
		// bar and the grip) - two windows sharing one id would be one window to the
		// immediate layer.
		private const int WindowIdBase = 2100;
		private const int WindowIdStride = 16;
		private const int MenuIdBase = 7000;
		private const int ToolbarButtonIdBase = 7600;
		// THE LAYOUT IS CONFIGURATION (Resource/editor.yaml, "metrics"): how wide the
		// columns open, how narrow they may get and how much air a window keeps
		// around it. A deployment retunes the editor's arrangement by editing the
		// document; the ids below stay code because they are the widget identity of
		// THIS frame's controls, not a look.
		private static readonly float WindowPadding =
			EngineConfiguration.GetFloat(EngineConfiguration.EditorFileName, "metrics.windowPadding");
		private static readonly float MinimumLeftColumnWidth =
			EngineConfiguration.GetFloat(EngineConfiguration.EditorFileName, "metrics.minimumLeftColumnWidth");
		private static readonly float MinimumRightColumnWidth =
			EngineConfiguration.GetFloat(EngineConfiguration.EditorFileName, "metrics.minimumRightColumnWidth");
		private static readonly float DefaultLeftColumnWidth =
			EngineConfiguration.GetFloat(EngineConfiguration.EditorFileName, "metrics.defaultLeftColumnWidth");
		private static readonly float DefaultRightColumnWidth =
			EngineConfiguration.GetFloat(EngineConfiguration.EditorFileName, "metrics.defaultRightColumnWidth");

		// The rectangle the editor gives a panel PLUGIN. Its size belongs to the
		// plugin's own document (Resource/profiler.yaml, "panel"), because the plugin
		// knows what it has to show; the editor only places it.
		private static readonly float PluginPanelWidth =
			EngineConfiguration.GetFloat(EngineConfiguration.ProfilerFileName, "panel.width");
		private static readonly float PluginPanelHeight =
			EngineConfiguration.GetFloat(EngineConfiguration.ProfilerFileName, "panel.height");

		// How many frames the editor draws before it reports what its views drew: the
		// first frames lay the windows out, and a report taken then would describe an
		// editor that had not drawn a row yet.
		private const int ReportAfterFrameCount = 3;

		private static HierarchyWindow? hierarchyWindow;
		private static InspectorWindow? inspectorWindow;
		private static ProjectWindow? projectWindow;

		private static readonly List<Menu> menus = new List<Menu>();
		private static readonly List<string> toolbarButtonLabels = new List<string>(8);
		private static readonly List<Action> toolbarButtonActions = new List<Action>(8);

		private static Font? editorFont;

		// THE OPTIONAL PANEL PLUGINS the run staged next to the executable (the
		// Profiler among them). Loaded once when the editor starts, drawn every
		// frame inside the editor's own frame; the editor never references a plugin
		// assembly at compile time - only the IEditorPanel contract.
		private static IEditorPanel? profilerPanel;

		private static SceneRecord currentScene = new SceneRecord();
		private static uint selectedGameObjectHandle;
		private static bool hasReportedViews;
		private static int drawnFrameCount;
		private static int lastMenuRowCount;
		private static int lastToolbarButtonCount;
		private static float leftColumnWidth = DefaultLeftColumnWidth;
		private static float rightColumnWidth = DefaultRightColumnWidth;
		private static bool hasMovedAWindow;
		private static int topWindowOrder;
		private static bool hasAutoSelected;

		/// <summary>False stops it drawing; the state it holds is kept.</summary>
		public static bool IsVisible { get; set; } = true;

		/// <summary>True while the editor is started and its overlay is published.</summary>
		public static bool IsRunning => hierarchyWindow != null;

		/// <summary>Windows the editor hosts.</summary>
		public static int WindowCount =>
			(hierarchyWindow != null ? 1 : 0) + (inspectorWindow != null ? 1 : 0) + (projectWindow != null ? 1 : 0);

		/// <summary>True when an optional panel plugin was loaded and is drawn each frame.</summary>
		public static bool HasProfilerPanel => profilerPanel != null;

		/// <summary>The caption of the loaded plugin panel, or empty when none is loaded.</summary>
		public static string ProfilerPanelTitle => profilerPanel?.Title ?? string.Empty;

		/// <summary>Menus the menu bar offers.</summary>
		public static int MenuCount => menus.Count;

		/// <summary>The object the hierarchy has selected (0 = none).</summary>
		public static uint SelectedGameObjectHandle => selectedGameObjectHandle;

		/// <summary>Objects the scene held when the hierarchy last drew.</summary>
		public static int HierarchyObjectCount => hierarchyWindow?.ObjectCount ?? 0;

		/// <summary>Rows the hierarchy tree actually drew.</summary>
		public static int HierarchyRowCount => hierarchyWindow?.RowCount ?? 0;

		/// <summary>How many levels deep the drawn rows go.</summary>
		public static int HierarchyDeepestDepth => hierarchyWindow?.DeepestDepth ?? 0;

		/// <summary>Fields the inspector drew last frame.</summary>
		public static int InspectorFieldCount => inspectorWindow?.FieldCount ?? 0;

		/// <summary>Rows the project view drew last frame.</summary>
		public static int ProjectItemCount => projectWindow?.ItemCount ?? 0;

		/// <summary>Assets the asset browser found.</summary>
		public static int ProjectAssetCount => projectWindow?.AssetCount ?? 0;

		/// <summary>Rows the menu bar drew last frame (its titles, and an open drop-down).</summary>
		public static int MenuRowCount => lastMenuRowCount;

		/// <summary>Buttons the toolbar offers (and drew, once a frame has run).</summary>
		public static int ToolbarButtonCount => toolbarButtonLabels.Count;

		/// <summary>The scene the views were shown, captured this frame.</summary>
		public static SceneRecord CurrentScene => currentScene;

		/// <summary>The project the editor has open.</summary>
		public static Project CurrentProject => Project.Current;

		// -----------------------------------------------------------------
		// Lifetime
		// -----------------------------------------------------------------

		/// <summary>
		/// Starts the editor: registers its codec, runs its self-tests, opens the
		/// project and its default scene, and publishes the overlay.
		/// </summary>
		public static bool Start()
		{
			if (IsRunning)
			{
				Debug.LogWarning("Editor: the editor is already running; Start() is ignored.");
				return true;
			}

			// The engine's scene serializer writes .assets through whatever codec is
			// registered; this is where the editor makes sure one is there.
			EnsureSceneCodec();

			// THE WINDOWS AND THE CHROME COME FIRST, and the suites come second: a suite
			// that asks the editor what it hosts ("three windows", "five menus") has to
			// be able to see them, and a suite that draws a window of its own already
			// knows how.
			hierarchyWindow = new HierarchyWindow(EngineConfiguration.GetString(
				EngineConfiguration.EditorFileName, "strings.hierarchyWindowTitle"), default);
			inspectorWindow = new InspectorWindow(EngineConfiguration.GetString(
				EngineConfiguration.EditorFileName, "strings.inspectorWindowTitle"), default);
			projectWindow = new ProjectWindow(EngineConfiguration.GetString(
				EngineConfiguration.EditorFileName, "strings.projectWindowTitle"), default);
			BuildChrome();

			// THE OPTIONAL PANELS COME FROM PLUGINS, not from this assembly: a run
			// that staged none simply has no panel, and one that staged the Profiler
			// gets it drawn under the windows below.
			profilerPanel = LoadEditorPanelPlugin();

			RunSelfTests();

			bool didLoadProject = LoadDefaultProject();

			// Open the scene the project names. The live scene is only replaced when it
			// is EMPTY: an editor that opened on the game's running scene must not
			// destroy it.
			bool replaceExistingScene = VspEngine.Application.GameObjectCount == 0;
			if (!LoadDefaultScene(replaceExistingScene, out string sceneError))
			{
				Debug.LogWarning("Editor: the project's default scene could not be opened: " + sceneError);
			}

			// A SCENE THAT SHIPS CAMERAS BUT NEVER SAID WHICH ONE IS THE MAIN ONE gets its
			// first camera selected, ONCE, and the editor says so. A frame is rendered
			// through a SELECTED camera (VspEngine.Camera.Main), and a project that ships
			// a camera is a project that means to be looked through.
			if (VspEngine.Camera.GetMainCamera() == null)
			{
				VspEngine.Camera[] sceneCameras = VspEngine.Camera.All();
				if (sceneCameras.Length > 0)
				{
					VspEngine.Camera.Main = sceneCameras[0];
					Debug.Log("Editor: the project's scene named no main camera, so the editor selected its first "
						+ "camera ('" + sceneCameras[0].Name + "') as the one the run is rendered through.");
				}
			}

			// A COMPACT FACE: the type size is the editor's own configuration
			// (Resource/editor.yaml, "metrics.fontPixelSize").
			editorFont = Font.LoadDefault(
				EngineConfiguration.GetFloat(EngineConfiguration.EditorFileName, "metrics.fontPixelSize"));

			hasReportedViews = false;
			drawnFrameCount = 0;
			hasMovedAWindow = false;
			hasAutoSelected = false;
			selectedGameObjectHandle = 0;
			LastCompiledSceneSignature = null;

			UiSystem.ImmediateOverlay = Draw;

			Debug.Log("Editor: the editor is running as an overlay of the engine's UI frame (project '"
				+ Project.Current.ProjectName + "' " + (didLoadProject ? "loaded" : "using defaults")
				+ ")." + (editorFont != null && editorFont.IsValid ? "" : " No font was loaded, so its views draw without text."));
			return true;
		}

		/// <summary>Stops the editor: takes the overlay back and forgets its state.</summary>
		public static void Shutdown()
		{
			if (!IsRunning)
			{
				return;
			}

			// Only give the overlay back when it is still ours: a game that replaced it
			// after starting the editor owns it now.
			if (UiSystem.ImmediateOverlay == (UiSystem.ImmediateOverlayCallback)Draw)
			{
				UiSystem.ImmediateOverlay = null;
			}

			hierarchyWindow = null;
			inspectorWindow = null;
			projectWindow = null;
			editorFont = null;
			profilerPanel = null;
			hasReportedViews = false;
			Debug.Log("Editor: stopped.");
		}

		/// <summary>
		/// Draws the editor into the frame the immediate-mode layer has open. The
		/// engine calls this once per frame, after the interface the game drew.
		/// </summary>
		public static void Draw(IMGUIUtility ui, UiInputState input, int width, int height)
		{
			if (!IsRunning || ui == null || !ui.IsFrameOpen || !IsVisible || width <= 0 || height <= 0)
			{
				return;
			}

			HandleShortcuts();

			// THE EDITOR'S FONT ATLAS IS SYNCED HERE, once per frame, before anything is
			// drawn with it: a font rasterizes glyphs on demand and hands out the atlas
			// that holds them as a texture, and until that upload happened every run of
			// text in this editor is DROPPED - no glyph quad, no error, no text.
			editorFont?.SyncAtlas();

			// THE SCENE, CAPTURED ONCE for everything that draws this frame: the
			// hierarchy reads it, the inspector reads it beside the live object, and the
			// shader build compares it with the one it last compiled for.
			currentScene = SceneSerializer.CaptureScene();
			UpdateShaderBuildForScene();

			// AN EDITOR THAT OPENS WITH NOTHING SELECTED SELECTS THE SCENE'S FIRST OBJECT,
			// ONCE: an inspector that shows nothing on the first frame is an editor that
			// looks broken. It happens ONCE, so the user's selection - including
			// "nothing" - is what the editor keeps afterwards.
			if (!hasAutoSelected && selectedGameObjectHandle == 0u && currentScene.Objects.Count > 0)
			{
				hasAutoSelected = true;
				selectedGameObjectHandle = currentScene.Objects[0].GameObjectHandle;
			}

			// THE BACKDROP: what is behind a gap between two panels and what a window
			// that does not cover its rectangle shows through.
			ui.Rectangle(new UiRect(0.0f, 0.0f, width, height), EditorColors.WindowBackground);

			DrawMenuBar(ui, width);
			DrawToolbar(ui, width);

			LayoutWindows(width, height);

			// WHAT THE SELECTION IS, resolved through the engine's public handle
			// accessor: the editor is a separate assembly and never sees the engine
			// internals. A handle that names nothing selects nothing.
			GameObject? selectedObject = GameObject.FromHandle(selectedGameObjectHandle);

			// EACH WINDOW DRAWS ITSELF: the chrome, the drag, the close box AND the body
			// its OnGUI supplies - so what a caller does per frame is ONE Draw per
			// window, in the order the windows are stacked. A press that lands in one
			// raises it, which is what puts the window a person clicked in front.
			//
			// THE HIERARCHY FIRST: a click in the tree is what the inspector then shows,
			// so it is drawn - and read back - before the inspector.
			hierarchyWindow!.Scene = currentScene;
			hierarchyWindow.SelectedGameObjectHandle = selectedGameObjectHandle;
			hierarchyWindow.Draw(ui, editorFont, WindowIdBase, WindowPadding);
			RaiseWindowIfPressed(hierarchyWindow);
			selectedGameObjectHandle = hierarchyWindow.SelectedGameObjectHandle;
			selectedObject = GameObject.FromHandle(selectedGameObjectHandle);

			projectWindow!.Draw(ui, editorFont, WindowIdBase + WindowIdStride, WindowPadding);
			RaiseWindowIfPressed(projectWindow);

			inspectorWindow!.SelectedObject = selectedObject;
			inspectorWindow.Scene = currentScene;
			inspectorWindow.Draw(ui, editorFont, WindowIdBase + (WindowIdStride * 2), WindowPadding);
			RaiseWindowIfPressed(inspectorWindow);

			DrawStatusBar(ui, width, height, selectedObject);

			// THE PLUGIN PANELS ARE DRAWN LAST, on top of the editor's own chrome: a
			// panel is an extra view, not a replacement for one.
			DrawEditorPanelPlugins(ui, width, height);

			++drawnFrameCount;
			ReportWhatTheViewsDrew();
		}

		/// <summary>Raises a window that took the frame's press, which is what "clicked comes to the front" means.</summary>
		private static void RaiseWindowIfPressed(EditorWindow window)
		{
			if (!window.WasPressedThisFrame)
			{
				return;
			}

			++topWindowOrder;
			window.ZOrder = topWindowOrder;
			hasMovedAWindow = true;
		}

		/// <summary>
		/// The arrangement: the Hierarchy over the Project on the left, the Inspector down
		/// the right, all of them inside the chrome. A target too narrow for the two
		/// columns falls back to ONE, because a column narrower than its own content is
		/// worse than a taller stack.
		///
		/// A window a person has MOVED keeps the position it was moved to: the layout only
		/// runs while no window has been dragged, which is what makes an arrangement a
		/// DEFAULT rather than something the editor keeps undoing.
		/// </summary>
		private static void LayoutWindows(int width, int height)
		{
			float top = EditorColors.MenuBarHeight + EditorColors.ToolbarHeight + (EditorColors.PanelGap * 2.0f);
			float columnHeight = MathF.Max(60.0f, height - top - EditorColors.StatusBarHeight - EditorColors.PanelGap);
			float leftWidth = Math.Clamp(leftColumnWidth, MinimumLeftColumnWidth, MathF.Max(MinimumLeftColumnWidth, width * 0.4f));
			float rightWidth = Math.Clamp(rightColumnWidth, MinimumRightColumnWidth, MathF.Max(MinimumRightColumnWidth, width * 0.45f));

			if (hasMovedAWindow)
			{
				return;
			}

			float hierarchyHeight = columnHeight * 0.45f;
			hierarchyWindow!.Bounds = new UiRect(EditorColors.PanelGap, top, leftWidth, hierarchyHeight);
			projectWindow!.Bounds = new UiRect(
				EditorColors.PanelGap,
				top + hierarchyHeight + EditorColors.PanelGap,
				leftWidth,
				MathF.Max(40.0f, columnHeight - hierarchyHeight - EditorColors.PanelGap));

			if (width - leftWidth - (EditorColors.PanelGap * 4.0f) >= MinimumRightColumnWidth)
			{
				inspectorWindow!.Bounds = new UiRect(
					width - rightWidth - EditorColors.PanelGap,
					top,
					rightWidth,
					columnHeight);
			}
			else
			{
				// ONE COLUMN: the inspector goes UNDER the project, so every window keeps
				// a usable width.
				float stackTop = top + columnHeight + EditorColors.PanelGap;
				inspectorWindow!.Bounds = new UiRect(
					EditorColors.PanelGap,
					stackTop,
					leftWidth,
					MathF.Max(60.0f, height - stackTop - EditorColors.StatusBarHeight));
			}

			hierarchyWindow.ClampToViewport(width, height, EditorColors.PanelGap);
			projectWindow.ClampToViewport(width, height, EditorColors.PanelGap);
			inspectorWindow.ClampToViewport(width, height, EditorColors.PanelGap);
		}

		// -----------------------------------------------------------------
		// The chrome
		// -----------------------------------------------------------------

		/// <summary>Builds the menu bar and the toolbar once, so a frame draws and runs them, never creates them.</summary>
		private static void BuildChrome()
		{
			menus.Clear();
			toolbarButtonLabels.Clear();
			toolbarButtonActions.Clear();

			Menu fileMenu = new Menu("File");
			fileMenu.Items.Add(new MenuItem("Save Scene (F2)", () => SaveScene()));
			fileMenu.Items.Add(new MenuItem("Reload Scene", ReloadScene));
			fileMenu.Items.Add(new MenuItem("Exit", RequestExit));
			menus.Add(fileMenu);

			Menu editMenu = new Menu("Edit");
			editMenu.Items.Add(new MenuItem("Delete Selection", DeleteSelection));
			menus.Add(editMenu);

			Menu gameObjectMenu = new Menu("GameObject");
			gameObjectMenu.Items.Add(new MenuItem("Create Empty", CreateEmptyObject));
			gameObjectMenu.Items.Add(new MenuItem("Create Cube", CreateCube));
			gameObjectMenu.Items.Add(new MenuItem("Create Camera", CreateCameraObject));
			gameObjectMenu.Items.Add(new MenuItem("Create Directional Light", CreateLightObject));
			menus.Add(gameObjectMenu);

			Menu viewMenu = new Menu("View");
			viewMenu.Items.Add(new MenuItem("Hierarchy", ToggleHierarchyWindow));
			viewMenu.Items.Add(new MenuItem("Inspector", ToggleInspectorWindow));
			viewMenu.Items.Add(new MenuItem("Project", ToggleProjectWindow));
			menus.Add(viewMenu);

			Menu playMenu = new Menu("Play");
			playMenu.Items.Add(new MenuItem("Play / Pause (F5)", TogglePlay));
			playMenu.Items.Add(new MenuItem("Stop (F6)", StopPlay));
			playMenu.Items.Add(new MenuItem("Step", StepPlay));
			menus.Add(playMenu);

			// The toolbar: the controls reached for constantly, in the order a hand finds
			// them - the play controls first, then what edits the scene.
			AddToolbarButton("Play", TogglePlay);
			AddToolbarButton("Pause", PausePlay);
			AddToolbarButton("Stop", StopPlay);
			AddToolbarButton("Save", () => SaveScene());
			AddToolbarButton("Cube", CreateCube);
			AddToolbarButton("Light", CreateLightObject);
		}

		private static void AddToolbarButton(string label, Action action)
		{
			toolbarButtonLabels.Add(label);
			toolbarButtonActions.Add(action);
		}

		/// <summary>Draws the menu bar and remembers how many rows it drew.</summary>
		private static void DrawMenuBar(IMGUIUtility ui, int width)
		{
			// The View menu's ticks follow the windows: a menu that said a window was
			// shown while it was closed would be lying about the editor's own state.
			menus[3].Items[0].IsChecked = hierarchyWindow?.IsVisible ?? false;
			menus[3].Items[1].IsChecked = inspectorWindow?.IsVisible ?? false;
			menus[3].Items[2].IsChecked = projectWindow?.IsVisible ?? false;

			UiRect barBounds = new UiRect(0.0f, 0.0f, width, EditorColors.MenuBarHeight);
			ui.MenuBarControl(MenuIdBase, barBounds, menus, editorFont);
			lastMenuRowCount = ui.DrawnMenuItemCount;
		}

		/// <summary>Draws the toolbar: the play controls and the scene's create actions.</summary>
		private static void DrawToolbar(IMGUIUtility ui, int width)
		{
			UiRect barBounds = new UiRect(0.0f, EditorColors.MenuBarHeight, width, EditorColors.ToolbarHeight);
			ui.Rectangle(barBounds, EditorColors.HeaderBackground);

			lastToolbarButtonCount = 0;
			float buttonLeft = 6.0f;
			float buttonHeight = EditorColors.ToolbarHeight - 8.0f;
			for (int buttonIndex = 0; buttonIndex < toolbarButtonLabels.Count; ++buttonIndex)
			{
				UiRect buttonBounds = new UiRect(buttonLeft, barBounds.Top + 4.0f, 70.0f, buttonHeight);
				++lastToolbarButtonCount;
				if (ui.ButtonControl(ToolbarButtonIdBase + buttonIndex, buttonBounds, toolbarButtonLabels[buttonIndex], editorFont))
				{
					toolbarButtonActions[buttonIndex]?.Invoke();
				}
				buttonLeft += 74.0f;
			}
		}

		/// <summary>The status bar: what is open, what is selected and what the simulation is doing.</summary>
		private static void DrawStatusBar(IMGUIUtility ui, int width, int height, GameObject? selectedObject)
		{
			UiRect barBounds = new UiRect(0.0f, height - EditorColors.StatusBarHeight, width, EditorColors.StatusBarHeight);
			ui.Rectangle(barBounds, EditorColors.HeaderBackground);

			string selectedName = (selectedObject != null && selectedObject.IsValid) ? selectedObject.Name : "(none)";
			string statusText = "Project: " + Project.Current.ProjectName
				+ "   |   Scene: " + currentScene.Objects.Count + " object(s)"
				+ "   |   Selected: " + selectedName
				+ "   |   " + PlayMode.Describe();
			ui.Label(editorFont, statusText, new System.Numerics.Vector2(8.0f, barBounds.Top + 3.0f), EditorColors.TextDim);
		}

		// -----------------------------------------------------------------
		// The optional panel plugins
		// -----------------------------------------------------------------

		/// <summary>
		/// Loads the optional editor panel plugins that sit next to the executable
		/// (for example Engine.Managed.Profiler.dll).
		///
		/// WHY A LOAD CONTEXT AND NOT A PROJECT REFERENCE. A plugin is not part of the
		/// editor: a run that carries no plugin must still be a working editor, and a
		/// plugin must be able to use the UI wrapper without the editor or the engine
		/// depending on it. It is therefore loaded by NAME from the run directory,
		/// into the SAME load context as the editor (the one the native bridge loaded
		/// every manifest assembly into) - loading it anywhere else would give it a
		/// second copy of Engine.Managed and its IEditorPanel would not be the
		/// editor's IEditorPanel.
		///
		/// A plugin the native host already loaded through the manifest is reused,
		/// not loaded twice. A missing plugin is ordinary (the log says so once); a
		/// broken one is reported. Nothing here throws.
		/// </summary>
		private static IEditorPanel? LoadEditorPanelPlugin()
		{
			const string PluginAssemblyName = "Engine.Managed.Profiler";

			AssemblyLoadContext loadContext =
				AssemblyLoadContext.GetLoadContext(typeof(EditorApplication).Assembly) ?? AssemblyLoadContext.Default;

			Assembly? pluginAssembly = null;
			foreach (Assembly candidateAssembly in loadContext.Assemblies)
			{
				if (string.Equals(candidateAssembly.GetName().Name, PluginAssemblyName, StringComparison.Ordinal))
				{
					pluginAssembly = candidateAssembly;
					break;
				}
			}

			if (pluginAssembly == null)
			{
				string executableDirectory = Path.GetDirectoryName(typeof(EditorApplication).Assembly.Location) ?? string.Empty;
				string pluginPath = Path.Combine(executableDirectory, PluginAssemblyName + ".dll");
				if (executableDirectory.Length == 0 || !File.Exists(pluginPath))
				{
					Debug.Log("Editor: no editor plugin was found ('" + PluginAssemblyName
						+ ".dll' is not next to the executable), so no plugin panel is drawn.");
					return null;
				}

				try
				{
					pluginAssembly = loadContext.LoadFromAssemblyPath(pluginPath);
				}
				catch (Exception exception)
				{
					Debug.LogError("Editor: the plugin '" + pluginPath + "' could not be loaded: " + exception.Message);
					return null;
				}
			}

			foreach (Type candidateType in GetPluginTypes(pluginAssembly))
			{
				if (!candidateType.IsClass || candidateType.IsAbstract ||
					!typeof(IEditorPanel).IsAssignableFrom(candidateType))
				{
					continue;
				}

				try
				{
					IEditorPanel? panel = Activator.CreateInstance(candidateType) as IEditorPanel;
					if (panel != null)
					{
						Debug.Log("Editor: loaded the panel plugin '" + panel.Title + "' from '"
							+ pluginAssembly.GetName().Name + ".dll'.");
						return panel;
					}
				}
				catch (Exception exception)
				{
					Debug.LogError("Editor: the panel plugin '" + candidateType.FullName + "' could not be created: "
						+ exception.Message);
				}
			}

			return null;
		}

		/// <summary>The types of a plugin assembly, tolerating a type that could not be loaded.</summary>
		private static Type[] GetPluginTypes(Assembly pluginAssembly)
		{
			try
			{
				return pluginAssembly.GetTypes();
			}
			catch (ReflectionTypeLoadException exception)
			{
				List<Type> loadableTypes = new List<Type>();
				foreach (Type? candidateType in exception.Types)
				{
					if (candidateType != null)
					{
						loadableTypes.Add(candidateType);
					}
				}
				return loadableTypes.ToArray();
			}
		}

		/// <summary>
		/// Draws every loaded plugin panel in the bottom-right corner, above the status
		/// bar. A target too small for the panel draws none of it rather than a
		/// clipped one.
		/// </summary>
		private static void DrawEditorPanelPlugins(IMGUIUtility ui, int width, int height)
		{
			if (profilerPanel == null)
			{
				return;
			}

			float left = width - PluginPanelWidth - EditorColors.PanelGap;
			float top = height - EditorColors.StatusBarHeight - PluginPanelHeight - EditorColors.PanelGap;
			if (left <= 0.0f || top <= 0.0f)
			{
				return;
			}

			profilerPanel.Draw(ui, new UiRect(left, top, PluginPanelWidth, PluginPanelHeight), editorFont);
		}

		// -----------------------------------------------------------------
		// What the editor reports
		// -----------------------------------------------------------------

		/// <summary>
		/// THE ONE LINE THE EDITOR REPORTS ITSELF WITH, once per run: what each view
		/// drew, how many windows there are and what the chrome offered.
		/// </summary>
		private static void ReportWhatTheViewsDrew()
		{
			if (hasReportedViews || drawnFrameCount < ReportAfterFrameCount)
			{
				return;
			}

			hasReportedViews = true;
			Debug.Log("Editor: hierarchy " + HierarchyObjectCount
				+ " object(s) (deepest parent chain " + HierarchyDeepestDepth + " level(s)), inspector "
				+ InspectorFieldCount
				+ " field(s), project " + ProjectItemCount
				+ " item(s) (" + ProjectAssetCount + " asset(s)), "
				+ WindowCount + " draggable window(s)"
				+ ", a menu bar of " + MenuCount + " menu(s) and " + lastMenuRowCount + " row(s)"
				+ " and a toolbar of " + lastToolbarButtonCount + " button(s)"
				+ ", by the immediate-mode UI layer.");
		}

		// -----------------------------------------------------------------
		// The keys
		// -----------------------------------------------------------------

		/// <summary>
		/// THE KEYBOARD: F5 is the play/pause toggle every editor has, F6 ends the
		/// session and F2 saves the scene. All three go through the same calls the menu
		/// and the toolbar make, so a key and a click cannot do different things.
		/// </summary>
		private static void HandleShortcuts()
		{
			if (Input.GetKeyDown(KeyCode.F5))
			{
				TogglePlay();

				// A line of the EDITOR'S own, naming the key: the engine's play state
				// reports its own transitions, and the editor's self-test exercises the
				// same transitions, so "a session started" is not by itself proof that a
				// key reached the editor. This is.
				Debug.Log("Editor: the play control was triggered from the keyboard (F5); the simulation is now "
					+ PlayMode.Describe() + ".");
			}

			// F2 SAVES THE SCENE the editor is editing: the same call the menu and the
			// toolbar make, so a scene written from a key and one written from a click
			// are the same file.
			if (Input.GetKeyDown(KeyCode.F2))
			{
				SaveScene();
			}

			if (Input.GetKeyDown(KeyCode.F6))
			{
				// The session's own numbers are read BEFORE the stop resets them: a stop
				// that reported zeros would forget the session it just ended.
				long sessionFrameCount = PlayMode.PlayedFrameCount;
				float sessionSeconds = PlayMode.PlayedSeconds;
				StopPlay();

				Debug.Log("Editor: the play control was triggered from the keyboard (F6); the session it ended ran "
					+ sessionFrameCount + " frame(s) in " + PlayMode.FormatSeconds(sessionSeconds) + " second(s).");
			}

			PlayMode.AccumulatePlayClock();
		}

		/// <summary>Play, pause or resume, and a shader build when a session starts running.</summary>
		private static void TogglePlay()
		{
			PlayMode.Toggle();
			RecompileShadersForPlayIfNeeded();
		}

		/// <summary>Freezes a running session; a session that is not running is reported by the play state.</summary>
		private static void PausePlay() => PlayMode.Pause();

		/// <summary>Ends the session, putting the time scale back the way it was found.</summary>
		private static void StopPlay() => PlayMode.Stop();

		/// <summary>Lets exactly one frame through a paused session.</summary>
		private static void StepPlay() => PlayMode.Step();

		/// <summary>
		/// THE ROADMAP'S SECOND TRIGGER: a GAME THAT IS BEING PLAYTESTED gets its shaders
		/// recompiled, through VspBuildTool, BEFORE the session it will run in. It happens
		/// when a session starts RUNNING - the transition into play - and not on every
		/// toggle, so pausing does not rebuild what playing just built.
		/// </summary>
		private static void RecompileShadersForPlayIfNeeded()
		{
			if (PlayMode.IsPlaying)
			{
				ShaderBuild.Recompile("a play session started");
			}
		}

		// -----------------------------------------------------------------
		// The project and the scene
		// -----------------------------------------------------------------

		/// <summary>Opens the project the run staged; a missing file is a reported fallback to the defaults.</summary>
		public static bool LoadDefaultProject()
		{
			string projectPath = ProjectFile.GetStagedProjectPath();
			if (ProjectFile.TryFindStagedProject(out string foundPath, out string _))
			{
				projectPath = foundPath;
			}

			if (!File.Exists(projectPath))
			{
				Debug.LogWarning("Editor: no staged project could be opened; the editor opens with the built-in project "
					+ "defaults and looks for '" + projectPath + "' (the editor never writes it).");
				Project fallback = Project.Defaults.Clone();
				fallback.FilePath = projectPath;
				Project.Publish(fallback);
				return false;
			}

			return ProjectFile.Load(projectPath);
		}

		/// <summary>
		/// Reads the project's default scene. With <paramref name="replaceExistingScene"/>
		/// the live scene is emptied and restored from the file; without it the file is
		/// only read and reported, which is what an editor that opened on a scene the game
		/// just built must do to avoid destroying it.
		/// </summary>
		public static bool LoadDefaultScene(bool replaceExistingScene, out string errorText)
		{
			errorText = string.Empty;
			string scenePath = Project.Current.GetDefaultScenePath();
			if (string.IsNullOrEmpty(scenePath))
			{
				errorText = "the project does not name a default scene";
				Debug.LogError("Editor: " + errorText + ".");
				return false;
			}

			EnsureSceneCodec();
			if (!SceneSerializer.TryLoadSceneAssets(scenePath, out SceneRecord record, out errorText))
			{
				return false;
			}

			Debug.Log("Editor: read the project's default scene '" + scenePath + "' (" + record.Objects.Count + " object(s)).");

			if (replaceExistingScene)
			{
				if (!SceneSerializer.RestoreScene(record, true, out errorText))
				{
					return false;
				}
				Debug.Log("Editor: the live scene was replaced by the project's default scene.");
			}
			else
			{
				Debug.Log("Editor: the live scene was left as it is (it already holds objects).");
			}
			return true;
		}

		/// <summary>Writes the LIVE scene to the project's default scene asset.</summary>
		public static bool SaveSceneToDefaultScene(out string errorText)
		{
			errorText = string.Empty;
			string scenePath = Project.Current.GetDefaultScenePath();
			if (string.IsNullOrEmpty(scenePath))
			{
				errorText = "the project does not name a default scene";
				Debug.LogError("Editor: " + errorText + ".");
				return false;
			}

			EnsureSceneCodec();
			if (!SceneSerializer.SaveSceneAssets(scenePath, out errorText))
			{
				return false;
			}

			Debug.Log("Editor: the live scene was written to '" + scenePath + "'.");
			return true;
		}

		/// <summary>THE SCENE IS SAVED, and the editor says what happened: a save that failed silently is a person's work lost.</summary>
		public static bool SaveScene()
		{
			if (!SaveSceneToDefaultScene(out string errorText))
			{
				Debug.LogError("Editor: the scene could not be saved: " + errorText);
				return false;
			}

			Debug.Log("Editor: saved the scene to the project's default scene.");
			return true;
		}

		/// <summary>Reads the project's default scene back over the live one.</summary>
		public static void ReloadScene()
		{
			if (!LoadDefaultScene(true, out string errorText))
			{
				Debug.LogWarning("Editor: the project's default scene could not be reloaded: " + errorText);
			}
		}

		/// <summary>Makes sure the engine has an .assets codec to write a scene through.</summary>
		public static void EnsureSceneCodec() => SceneAssetCodecs.Current ??= new SceneAssetCodec();

		// -----------------------------------------------------------------
		// The scene, from the menu and the toolbar
		// -----------------------------------------------------------------

		/// <summary>Deletes the object the hierarchy has selected.</summary>
		private static void DeleteSelection()
		{
			GameObject? selectedObject = GameObject.FromHandle(selectedGameObjectHandle);
			if (selectedObject == null || !selectedObject.IsValid)
			{
				Debug.LogWarning("Editor: nothing is selected, so there is nothing to delete.");
				return;
			}

			string deletedName = selectedObject.Name;
			selectedObject.Destroy();
			selectedGameObjectHandle = 0u;
			Debug.Log("Editor: deleted '" + deletedName + "' and everything under it.");
		}

		private static void CreateEmptyObject() => CreateGameObject("GameObject");

		/// <summary>Adds a cube - the engine's own primitive with the two components that draw it.</summary>
		private static void CreateCube()
		{
			GameObject? cubeObject = CreateGameObject("Cube");
			if (cubeObject == null)
			{
				return;
			}

			MeshFilter? meshFilter = MeshFilter.Create(cubeObject);
			if (meshFilter != null)
			{
				meshFilter.Mesh = Mesh.CreateCube(1.0f);
			}

			if (MeshRenderer.Create(cubeObject) == null)
			{
				Debug.LogError("Editor: the new cube's mesh renderer could not be created, so it is not drawn.");
			}
		}

		private static void CreateCameraObject()
		{
			GameObject? cameraObject = CreateGameObject("Camera");
			if (cameraObject == null)
			{
				return;
			}

			Camera? camera = Camera.Create(cameraObject);
			if (camera == null)
			{
				Debug.LogError("Editor: the new camera object's camera could not be created.");
				return;
			}

			// THE FIRST CAMERA A SCENE GETS IS ITS MAIN ONE: a scene is rendered through
			// a camera somebody selected, and a scene with a camera and no selection would
			// render nothing at all.
			if (Camera.GetMainCamera() == null)
			{
				Camera.Main = camera;
			}
		}

		private static void CreateLightObject()
		{
			GameObject? lightObject = CreateGameObject("Directional Light");
			if (lightObject == null)
			{
				return;
			}

			if (DirectionalLight.Create(lightObject) == null)
			{
				Debug.LogError("Editor: the new directional light could not be created.");
			}
		}

		/// <summary>Creates one empty object, selects it and reports it.</summary>
		private static GameObject? CreateGameObject(string name)
		{
			GameObject? gameObject = GameObject.Create(name);
			if (gameObject == null)
			{
				Debug.LogError("Editor: the engine could not create '" + name + "'.");
				return null;
			}

			selectedGameObjectHandle = gameObject.NativeHandle;
			Debug.Log("Editor: created '" + name + "' (the hierarchy's selection followed it).");
			return gameObject;
		}

		private static void ToggleHierarchyWindow()
		{
			if (hierarchyWindow != null)
			{
				hierarchyWindow.IsVisible = !hierarchyWindow.IsVisible;
			}
		}

		private static void ToggleInspectorWindow()
		{
			if (inspectorWindow != null)
			{
				inspectorWindow.IsVisible = !inspectorWindow.IsVisible;
			}
		}

		private static void ToggleProjectWindow()
		{
			if (projectWindow != null)
			{
				projectWindow.IsVisible = !projectWindow.IsVisible;
			}
		}

		private static void RequestExit()
		{
			VspEngine.Application.RequestExit();
			Debug.Log("Editor: the run was asked to exit from the editor's menu.");
		}

		// -----------------------------------------------------------------
		// Self-tests
		// -----------------------------------------------------------------

		/// <summary>
		/// Runs every editor self-test and logs each report in the engine's own PASS/FAIL
		/// style. A self-test that fails is reported as an error; none of them stops the
		/// others, and none of them throws.
		/// </summary>
		public static void RunSelfTests()
		{
			// EVERY SUITE THAT REGISTERED ITSELF, and none named here: the suites live in
			// their own assembly (VspTests.dll, see Engine/Source/Runtime/Tests), which
			// references the editor rather than the other way round. The editor therefore
			// cannot name a suite - it asks the registry to load the test assembly, and
			// runs whatever registered. A run that staged none reports nothing and is not
			// an error.
			VspEngine.SelfTestRegistry.LoadSuitesFromTestAssembly();
			IReadOnlyList<VspEngine.SelfTestSuite> suites = VspEngine.SelfTestRegistry.GetSuites();

			for (int suiteIndex = 0; suiteIndex < suites.Count; ++suiteIndex)
			{
				VspEngine.SelfTestSuite suite = suites[suiteIndex];

				// The suite's report arrives through a callback, which is what lets a
				// caller run MORE than one suite and still see every report: an
				// out-parameter could only carry the last one.
				System.Text.StringBuilder reportBuilder = new System.Text.StringBuilder();
				int failedCheckCount = suite.Run(reportText => reportBuilder.Append(reportText));
				LogSelfTest(suite.Name, failedCheckCount, reportBuilder.ToString());
			}
		}

		private static void LogSelfTest(string name, int failedCheckCount, string reportText)
		{
			if (failedCheckCount == 0 && reportText.Length > 0)
			{
				Debug.Log(reportText);
				return;
			}

			Debug.LogError("Editor: " + name + " self-test reported " + failedCheckCount
				+ " failed check(s). " + reportText);
		}

		// -----------------------------------------------------------------
		// The shader build, through VspBuildTool
		// -----------------------------------------------------------------

		/// <summary>The signature of the scene the shaders were last compiled for, or null.</summary>
		public static string? LastCompiledSceneSignature { get; private set; }

		/// <summary>
		/// THE SCENE-CHANGE TRIGGER: whenever the scene the editor shows is not the one
		/// the shaders were last built for, the shaders are built again. The signature is
		/// what "the same scene" means - the objects, their parents, their names and their
		/// components - so a frame that changed nothing does not build anything.
		/// </summary>
		private static void UpdateShaderBuildForScene()
		{
			string signature = ShaderBuild.ComputeSceneSignature(currentScene);
			if (!ShaderBuild.ShouldRecompileScene(signature, LastCompiledSceneSignature))
			{
				return;
			}

			// The signature is remembered BEFORE the build, whether or not it succeeds: an
			// editor that retried a broken build every frame would spend the whole session
			// in the compiler.
			LastCompiledSceneSignature = signature;
			ShaderBuild.Recompile("the scene changed");
		}

		/// <summary>
		/// THE EDITOR'S HALF OF "VspEditor works in coordination with VspBuildTool": the
		/// shaders of the project are compiled by running the build tool, because the
		/// compiler itself is a build-time program and the runtime only loads what it
		/// wrote.
		///
		/// Nothing throws: a tool that is not there, a compiler that is not there, a
		/// timeout or a non-zero exit is LOGGED inside the call that detected it and
		/// reported as false - the editor keeps running, with the shaders it already has.
		/// </summary>
		public static class ShaderBuild
		{
			/// <summary>The build tool's file name; it sits next to the run's executable (editor.yaml).</summary>
			public static readonly string ToolFileName =
				EngineConfiguration.GetString(EngineConfiguration.EditorFileName, "tools.buildToolFileName");

			/// <summary>The cross compiler's file name; it sits next to the executable too (editor.yaml).</summary>
			public static readonly string CompilerFileName =
				EngineConfiguration.GetString(EngineConfiguration.EditorFileName, "tools.compilerFileName");

			/// <summary>How long a shader build may take before it is given up on (editor.yaml).</summary>
			public static readonly int TimeoutMilliseconds =
				EngineConfiguration.GetInt(EngineConfiguration.EditorFileName, "tools.timeoutMilliseconds");

			/// <summary>True when the project asked for its shaders to be compiled as part of a build.</summary>
			public static bool IsEnabled => Project.Current.Build.CompileShadersAtBuild;

			/// <summary>
			/// COMPILES THE PROJECT'S SHADERS through VspBuildTool and reports what
			/// happened. <paramref name="reason"/> is what the caller was doing - "the scene
			/// changed", "a play session started" - and it is part of the line the editor
			/// logs, because the reason a build happened is the interesting half.
			/// </summary>
			public static bool Recompile(string reason)
			{
				if (!IsEnabled)
				{
					Debug.Log("Editor: the project disabled shader compilation (compileShadersAtBuild is false), "
						+ "so the shaders were left as they are for " + reason + ".");
					return false;
				}

				string executableDirectory = VspEngine.Application.ExecutableDirectory;
				if (string.IsNullOrEmpty(executableDirectory))
				{
					Debug.LogError("Editor: the run does not know its own executable directory, so the shaders "
						+ "could not be recompiled for " + reason + ".");
					return false;
				}

				string toolPath = Path.Combine(executableDirectory, ToolFileName);
				if (!File.Exists(toolPath))
				{
					Debug.LogError("Editor: '" + toolPath + "' does not exist, so the shaders could not be "
						+ "recompiled for " + reason + ".");
					return false;
				}

				string compilerPath = Path.Combine(executableDirectory, CompilerFileName);
				if (!File.Exists(compilerPath))
				{
					Debug.LogError("Editor: '" + compilerPath + "' does not exist, so the shaders could not be "
						+ "recompiled for " + reason + ".");
					return false;
				}

				string shaderSourceDirectory = ResolveShaderSourceDirectory(executableDirectory);
				if (string.IsNullOrEmpty(shaderSourceDirectory))
				{
					Debug.LogError("Editor: no shader source directory could be found, so the shaders could not be "
						+ "recompiled for " + reason + ".");
					return false;
				}

				string shaderOutputDirectory = Path.Combine(executableDirectory, "Shaders");
				int shaderFileCount = CountShaderFiles(shaderSourceDirectory);

				try
				{
					System.Diagnostics.ProcessStartInfo startInfo = new System.Diagnostics.ProcessStartInfo(toolPath)
					{
						UseShellExecute = false,
						CreateNoWindow = true,
						WorkingDirectory = executableDirectory,
					};
					startInfo.ArgumentList.Add("--shaders");
					startInfo.ArgumentList.Add("--config");
					startInfo.ArgumentList.Add(Project.Current.Build.TargetConfiguration);
					startInfo.ArgumentList.Add("--platform");
					startInfo.ArgumentList.Add(Project.Current.Build.TargetPlatform);
					startInfo.ArgumentList.Add("--output");
					startInfo.ArgumentList.Add(executableDirectory);
					startInfo.ArgumentList.Add("--shader-source");
					startInfo.ArgumentList.Add(shaderSourceDirectory);
					startInfo.ArgumentList.Add("--hlslcc");
					startInfo.ArgumentList.Add(compilerPath);

					using System.Diagnostics.Process? process = System.Diagnostics.Process.Start(startInfo);
					if (process == null)
					{
						Debug.LogError("Editor: VspBuildTool could not be started, so the shaders could not be "
							+ "recompiled for " + reason + ".");
						return false;
					}

					if (!process.WaitForExit(TimeoutMilliseconds))
					{
						process.Kill(true);
						Debug.LogError("Editor: VspBuildTool did not finish within " + TimeoutMilliseconds
							+ " ms, so the shader build for " + reason + " was given up on.");
						return false;
					}

					if (process.ExitCode != 0)
					{
						Debug.LogError("Editor: VspBuildTool reported exit code " + process.ExitCode
							+ ", so the shaders could not be recompiled for " + reason + ".");
						return false;
					}
				}
				catch (Exception exception)
				{
					Debug.LogError("Editor: VspBuildTool could not be run (" + exception.Message
						+ "), so the shaders could not be recompiled for " + reason + ".");
					return false;
				}

				Debug.Log("Editor: " + reason + ", so the shaders were recompiled through VspBuildTool: "
					+ shaderFileCount + " shader file(s) into '" + shaderOutputDirectory + "' (exit 0).");
				return true;
			}

			/// <summary>
			/// WHERE THE SHADER SOURCES ARE: the project's own shader source directory when
			/// the project names one that exists, and the run directory's shader folder
			/// otherwise - which is where a staged run keeps the .vsf files the compiler
			/// reads. Empty when neither exists.
			/// </summary>
			public static string ResolveShaderSourceDirectory(string executableDirectory)
			{
				string projectShaderDirectory = Project.Current.GetShaderSourceDirectoryPath();
				if (!string.IsNullOrEmpty(projectShaderDirectory) && Directory.Exists(projectShaderDirectory))
				{
					return projectShaderDirectory;
				}

				string runShaderDirectory = Path.Combine(executableDirectory, "Shaders");
				return Directory.Exists(runShaderDirectory) ? runShaderDirectory : string.Empty;
			}

			/// <summary>How many .vsf files a directory holds, at any depth.</summary>
			public static int CountShaderFiles(string directory)
			{
				try
				{
					return Directory.Exists(directory)
						? Directory.GetFiles(directory, "*.vsf", SearchOption.AllDirectories).Length
						: 0;
				}
				catch (Exception exception)
				{
					Debug.LogWarning("Editor: '" + directory + "' could not be read for .vsf files: " + exception.Message);
					return 0;
				}
			}

			/// <summary>
			/// A SCENE'S SIGNATURE: one string over the objects, their parent links, their
			/// names and the components they carry. Two captures that describe the same
			/// scene produce the same string, and any structural change to the scene
			/// produces a different one - which is what makes "the scene changed" a fact
			/// rather than a guess.
			/// </summary>
			public static string ComputeSceneSignature(SceneRecord scene)
			{
				System.Text.StringBuilder builder = new System.Text.StringBuilder(scene.Objects.Count * 32);
				builder.Append(scene.Objects.Count).Append(';');
				for (int objectIndex = 0; objectIndex < scene.Objects.Count; ++objectIndex)
				{
					SceneObjectRecord objectRecord = scene.Objects[objectIndex];
					builder.Append(objectRecord.GameObjectHandle).Append(':')
						.Append(objectRecord.ParentGameObjectHandle).Append(':')
						.Append(objectRecord.Name).Append(':');
					for (int componentIndex = 0; componentIndex < objectRecord.Components.Count; ++componentIndex)
					{
						builder.Append(objectRecord.Components[componentIndex].ComponentType).Append(',');
					}
					builder.Append('|');
				}
				return builder.ToString();
			}

			/// <summary>
			/// WHETHER A SCENE IS A DIFFERENT SCENE from the one the shaders were built for:
			/// true when the signature changed, false when it did not. The FIRST capture of
			/// a session (nothing built yet) is a change by definition - the editor opened a
			/// scene, and its shaders should be the ones that scene describes.
			/// </summary>
			public static bool ShouldRecompileScene(string signature, string? lastSignature) =>
				!string.Equals(signature, lastSignature, StringComparison.Ordinal);
		}

		// -----------------------------------------------------------------
		// A scratch directory for the self-tests
		// -----------------------------------------------------------------

		/// <summary>
		/// A SCRATCH DIRECTORY for the editor's self-tests.
		///
		/// The self-tests have to write real files to prove the codecs round-trip, and
		/// they must not leave them behind or touch the project. This creates a unique
		/// directory under the platform's temporary area - falling back to the run
		/// directory when the temporary area is not writable, which is a real case in a
		/// confined process - and deletes it when the test is done.
		///
		/// Nothing throws: a directory that cannot be made comes back as null with the
		/// reason logged, and a self-test that needs one reports that as its failure.
		/// </summary>
		public static class TemporaryDirectory
		{
			/// <summary>Creates a unique scratch directory, or returns null (with the reason logged).</summary>
			public static string? Create(string purpose)
			{
				string[] roots =
				{
					Path.Combine(Path.GetTempPath(), "VspEngineEditor"),
					Path.Combine(VspEngine.Application.ExecutableDirectory, "EditorScratch"),
				};

				for (int rootIndex = 0; rootIndex < roots.Length; ++rootIndex)
				{
					try
					{
						string directory = Path.Combine(roots[rootIndex], purpose + "-" + Guid.NewGuid().ToString("N"));
						Directory.CreateDirectory(directory);
						return directory;
					}
					catch (Exception exception)
					{
						Debug.LogWarning("Editor: '" + roots[rootIndex] + "' cannot hold the scratch directory: "
							+ exception.Message);
					}
				}

				Debug.LogError("Editor: no writable scratch directory could be created for '" + purpose + "'.");
				return null;
			}

			/// <summary>Removes a scratch directory; a failure is logged, never thrown.</summary>
			public static void Delete(string? directory)
			{
				if (string.IsNullOrEmpty(directory))
				{
					return;
				}

				try
				{
					if (Directory.Exists(directory))
					{
						Directory.Delete(directory, true);
					}
				}
				catch (Exception exception)
				{
					Debug.LogWarning("Editor: '" + directory + "' could not be removed: " + exception.Message);
				}
			}
		}

		// -----------------------------------------------------------------
		// The simulation switch
		// -----------------------------------------------------------------

		/// <summary>
		/// WHAT A SIMULATION SESSION CAN BE DOING. The three states are the three things
		/// the clock can be asked for: run (Playing), hold (Paused) and be put back the
		/// way it was found (Stopped), which is why there is no fourth "stopping".
		/// </summary>
		public enum PlayModeState
		{
			/// <summary>No session: the clock is frozen and the game is not advancing.</summary>
			Stopped,

			/// <summary>A session is running and the clock advances the simulation.</summary>
			Playing,

			/// <summary>A session is open but frozen: the state is kept, time is not.</summary>
			Paused,
		}

		/// <summary>
		/// THE EDITOR'S SIMULATION SWITCH: whether the game is being PLAYED, PAUSED or
		/// left alone.
		///
		/// WHAT PLAY MODE IS, HERE. There is no second world, no copy of the scene and no
		/// snapshot of the game objects - what a person plays is the SAME scene the editor
		/// is looking at, advanced by the engine's own clock. Playing is turning the clock
		/// on, pausing is turning it off, and stopping is putting the clock back the way
		/// it was found.
		///
		/// THE CLOCK IS <see cref="Time.TimeScale"/>, so that is what the three states
		/// write: Playing sets it to 1, Paused and Stopped set it to 0. THE VALUE FOUND ON
		/// THE WAY IN IS KEPT, down to the bit, and stopping puts it back.
		///
		/// WHY DeltaTime CANNOT MEASURE A PLAY SESSION: DeltaTime is engine time, and
		/// engine time is exactly what is being switched off - it is 0 in EVERY paused
		/// frame - so the play clock here is accumulated from
		/// <see cref="Time.UnscaledDeltaTime"/> and <see cref="Time.FrameCount"/>.
		///
		/// NOTHING THROWS. An action that does not apply - Pause while stopped, Resume
		/// while stopped - LOGS the reason and changes nothing.
		/// </summary>
		public static class PlayMode
		{
			/// <summary>The time scale a running simulation runs at.</summary>
			internal const float PlayingTimeScale = 1.0f;

			/// <summary>The time scale a paused or stopped simulation runs at: frozen.</summary>
			internal const float FrozenTimeScale = 0.0f;

			private static float timeScaleBeforePlay;
			private static bool hasTimeScaleSnapshot;
			private static PlayModeState state = PlayModeState.Stopped;
			private static long playFrameStart;
			private static bool hasPlayFrameStart;
			private static double playedSeconds;
			private static bool isStepPending;
			private static long stepFrameIndex;

			/// <summary>What the simulation is doing right now.</summary>
			public static PlayModeState State => state;

			/// <summary>True while the game is being played and the clock is running.</summary>
			public static bool IsPlaying => state == PlayModeState.Playing;

			/// <summary>True while a play session is paused and the clock is frozen.</summary>
			public static bool IsPaused => state == PlayModeState.Paused;

			/// <summary>True while there is no play session and the clock is frozen.</summary>
			public static bool IsStopped => state == PlayModeState.Stopped;

			/// <summary>True while a play session is open: playing or paused, not stopped.</summary>
			public static bool IsActive => state != PlayModeState.Stopped;

			/// <summary>Frames the engine advanced since Play, counted from the frame clock.</summary>
			public static long PlayedFrameCount { get; private set; }

			/// <summary>Seconds the current play session has run, measured unscaled.</summary>
			public static float PlayedSeconds => (float)playedSeconds;

			/// <summary>The time scale that will be put back by Stop, or the engine's current value.</summary>
			public static float SavedTimeScale => hasTimeScaleSnapshot ? timeScaleBeforePlay : Time.TimeScale;

			/// <summary>Starts or restarts the simulation: the previous time scale is kept and the clock is set to run.</summary>
			public static void Play()
			{
				if (state == PlayModeState.Stopped)
				{
					// The snapshot is taken ONCE per session, on the way in: a Play that
					// restarts a session keeps the snapshot it already has, because the
					// user's setting has not changed under it.
					timeScaleBeforePlay = Time.TimeScale;
					hasTimeScaleSnapshot = true;
				}

				ResetPlayCounters();
				SetState(PlayModeState.Playing, "Play() was called");
				isStepPending = false;
				Time.TimeScale = PlayingTimeScale;
			}

			/// <summary>Freezes the simulation without losing the session.</summary>
			public static void Pause()
			{
				if (state != PlayModeState.Playing)
				{
					Debug.LogError("Editor: Pause() was called while the simulation is " + DescribeState(state)
						+ "; only a playing simulation can be paused, so the state is unchanged.");
					return;
				}

				SetState(PlayModeState.Paused, "Pause() was called");
				Time.TimeScale = FrozenTimeScale;
			}

			/// <summary>Starts a paused session running again.</summary>
			public static void Resume()
			{
				if (state != PlayModeState.Paused)
				{
					Debug.LogError("Editor: Resume() was called while the simulation is " + DescribeState(state)
						+ "; only a paused simulation can be resumed, so the state is unchanged.");
					return;
				}

				SetState(PlayModeState.Playing, "Resume() was called");
				isStepPending = false;
				Time.TimeScale = PlayingTimeScale;
			}

			/// <summary>
			/// LETS EXACTLY ONE FRAME THROUGH a paused session: the clock is turned on for
			/// the frame the request was made in, and the next frame's own play-clock update
			/// turns it off again. The session stays PAUSED.
			/// </summary>
			public static void Step()
			{
				if (state != PlayModeState.Paused)
				{
					Debug.LogError("Editor: Step() was called while the simulation is " + DescribeState(state)
						+ "; only a paused simulation can be stepped one frame, so nothing was stepped.");
					return;
				}

				isStepPending = true;
				stepFrameIndex = Time.FrameCount;
				Time.TimeScale = PlayingTimeScale;
				Debug.Log("Editor: the paused simulation was stepped one frame; the clock runs for this frame and is held again.");
			}

			/// <summary>True while a one-frame step is waiting for its frame to run.</summary>
			public static bool IsStepPending => isStepPending;

			/// <summary>Ends the play session and puts the time scale found on the way in back.</summary>
			public static void Stop()
			{
				if (state == PlayModeState.Stopped)
				{
					Debug.LogError("Editor: Stop() was called while the simulation is already stopped; "
						+ "nothing was stopped and the time scale is unchanged.");
					return;
				}

				// WHAT THE SESSION DID IS READ BEFORE THE COUNTERS GO: a stop that reported
				// zeros would be a stop that forgot the whole session.
				long sessionFrameCount = PlayedFrameCount;
				float sessionSeconds = PlayedSeconds;
				string previousDescription = DescribeState(state);
				bool wasRunning = state == PlayModeState.Playing;

				state = PlayModeState.Stopped;
				isStepPending = false;
				Time.TimeScale = hasTimeScaleSnapshot ? timeScaleBeforePlay : FrozenTimeScale;
				hasTimeScaleSnapshot = false;
				ResetPlayCounters();

				Debug.Log("Editor: stopped the simulation from " + previousDescription + "; the engine time scale is back to "
					+ FormatTimeScale(Time.TimeScale) + ". The session ran " + sessionFrameCount + " frame(s) in "
					+ FormatSeconds(sessionSeconds) + " second(s)."
					+ (wasRunning ? "" : " It was paused, so the frames it did play are the frames before the pause."));
			}

			/// <summary>The one action a Play/Pause toggle key needs.</summary>
			public static void Toggle()
			{
				switch (state)
				{
					case PlayModeState.Stopped:
						Play();
						return;
					case PlayModeState.Playing:
						Pause();
						return;
					default:
						Resume();
						return;
				}
			}

			/// <summary>Forgets the session WITHOUT touching the clock.</summary>
			public static void Reset()
			{
				state = PlayModeState.Stopped;
				isStepPending = false;
				hasTimeScaleSnapshot = false;
				timeScaleBeforePlay = FrozenTimeScale;
				ResetPlayCounters();
			}

			/// <summary>Adds one frame to the play clock; nothing is added while the session is stopped.</summary>
			public static void AccumulatePlayClock()
			{
				// THE STEP IS ENDED HERE, and by the ENGINE's frame number rather than by
				// the number of times this is called: the frame the step was asked for must
				// run, and the frame after it is the one that holds the clock again.
				if (isStepPending && Time.FrameCount > stepFrameIndex)
				{
					isStepPending = false;
					Time.TimeScale = FrozenTimeScale;
				}

				if (state == PlayModeState.Stopped)
				{
					return;
				}

				if (!hasPlayFrameStart)
				{
					hasPlayFrameStart = true;
					playFrameStart = Time.FrameCount;
				}

				PlayedFrameCount = Time.FrameCount - playFrameStart;
				if (state == PlayModeState.Playing)
				{
					playedSeconds += Time.UnscaledDeltaTime;
				}
			}

			/// <summary>One line describing the simulation, for a view's own report.</summary>
			public static string Describe() =>
				DescribeState(state) + ", " + PlayedFrameCount + " frame(s) played in "
					+ FormatSeconds(PlayedSeconds) + " second(s)";

			/// <summary>The state's name as a word a person reads, not a symbol.</summary>
			internal static string DescribeState(PlayModeState modeState)
			{
				switch (modeState)
				{
					case PlayModeState.Playing:
						return "playing";
					case PlayModeState.Paused:
						return "paused";
					default:
						return "stopped";
				}
			}

			private static void SetState(PlayModeState nextState, string reason)
			{
				if (state == nextState)
				{
					return;
				}

				PlayModeState previousState = state;
				state = nextState;
				Debug.Log("Editor: the simulation went from " + DescribeState(previousState) + " to " + DescribeState(nextState)
					+ " (" + reason + "); the engine time scale is " + FormatTimeScale(Time.TimeScale) + ".");
			}

			private static void ResetPlayCounters()
			{
				playFrameStart = 0;
				hasPlayFrameStart = false;
				PlayedFrameCount = 0;
				playedSeconds = 0.0;
			}

			/// <summary>
			/// A time scale as one line, INVARIANT: a value an automated run reads out of a
			/// log must not change with the machine's decimal separator.
			/// </summary>
			internal static string FormatTimeScale(float timeScale) =>
				timeScale.ToString("0.###", CultureInfo.InvariantCulture);

			internal static string FormatSeconds(float seconds) =>
				seconds.ToString("0.0", CultureInfo.InvariantCulture);
		}
	}
}
