using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Numerics;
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
	/// WHAT STARTING DOES, in order: it runs every editor self-test, it opens the
	/// project the run staged, it reads that project's default scene through the
	/// engine's one scene document codec, and it publishes the editor's views. A step that
	/// fails is LOGGED and does not stop the others: an editor that cannot read its
	/// project still opens.
	///
	/// THE VIEWS ARE THREE WINDOWS - <see cref="HierarchyWindow"/>,
	/// <see cref="InspectorWindow"/> and <see cref="ProjectWindow"/> - laid out by
	/// this class and drawn by the windows themselves, which is what "the drawing
	/// lives in OnGUI" means. This class owns the chrome around them (the menu bar,
	/// the toolbar and the status bar), the layout, the selection and the editor's
	/// own services: the project, the scene file, the play state and the shader
	/// build the editor asks BuildTool for.
	///
	/// Nothing here decides that this run IS the editor: its configuration
	/// (--editor) is what made Editor.dll the application, and
	/// <see cref="EditorGameModule"/> is what calls in once the engine loaded it.
	///
	/// Nothing throws.
	/// </summary>
	public static partial class EditorApplication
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


		// How many frames the editor draws before it reports what its views drew: the
		// first frames lay the windows out, and a report taken then would describe an
		// editor that had not drawn a row yet.
		private const int ReportAfterFrameCount = 3;

		private static HierarchyWindow? hierarchyWindow;
		private static InspectorWindow? inspectorWindow;
		private static ProjectWindow? projectWindow;

		private static readonly List<Menu> menus = new List<Menu>();

		private static Font? editorFont;

		// THE OPTIONAL PANEL PLUGINS the run staged next to the executable (the
		// Profiler among them). Loaded once when the editor starts, drawn every
		// frame inside the editor's own frame; the editor never references a plugin
		// assembly at compile time - only the IEditorPanel contract.
		private static IEditorPanel? profilerPanel;

		private static SceneRecord? editScene;
		private static float savedEditorScale;
		private static SceneRecord currentScene = new SceneRecord();
		private static uint selectedGameObjectHandle;
		private static bool hasReportedViews;
		private static int drawnFrameCount;
		private static int lastMenuRowCount;
		private static int lastToolbarButtonCount;

		/// <summary>False stops it drawing; the state it holds is kept.</summary>
		private static bool s_bVisible = true;
		public static bool IsVisible
		{
			get => s_bVisible;
			set
			{
				s_bVisible = value;
				if (!value)
				{
					RenderPipelineManager.ConfigureSceneOutput(0, 0);
					RenderPipelineManager.SetPreviewView(null);
				}
			}
		}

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
		public static int ToolbarButtonCount => IsRunning ? 7 : 0;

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

			// THE WINDOWS AND THE CHROME COME FIRST, and the suites come second: a suite
			// that asks the editor what it hosts ("three windows", "five menus") has to
			// be able to see them, and a suite that draws a window of its own already
			// knows how.
			hierarchyWindow = new HierarchyWindow("Hierarchy", default);
			inspectorWindow = new InspectorWindow("Inspector", default);
			projectWindow = new ProjectWindow("Project", default);

			// THE OPTIONAL PANELS COME FROM PLUGINS, not from this assembly: a run
			// that staged none simply has no panel, and one that staged the Profiler
			// gets it drawn under the windows below.
			profilerPanel = LoadEditorPanelPlugin();


			bool didLoadProject = LoadDefaultProject();
			PlayMode.Reset();
			savedEditorScale = Time.TimeScale;
			Time.TimeScale = 0;
			NativeBridge.SetAttachedScriptsRunning(false);
			SceneSerializer.AssetDirectory = Project.Current.GetAssetDirectoryPath();
			inspectorWindow.RefreshResources();
			PipelineFiles.DirectoryPath = Path.Combine(Project.Current.GetAssetDirectoryPath(), "Rendering");
			BuildChrome();

			// Open the scene the project names. The live scene is only replaced when it
			// is EMPTY: an editor that opened on the game's running scene must not
			// destroy it.
			bool replaceExistingScene = VspEngine.Application.GameObjectCount == 0;
			if (DefaultSceneExists && !LoadDefaultScene(replaceExistingScene, out string sceneError))
			{
				Debug.LogWarning("Editor: the project's default scene could not be opened: " + sceneError);
			}

			float pixels = MathF.Round(EngineConfiguration.GetFloat(EngineConfiguration.EditorFileName, "text.pixelSize"));
			editorFont = Font.LoadDefault(pixels);
			s_pSceneCamera.Configure();
			Debug.Log($"Editor font rasterized at {pixels} pixels.");
			InitializeWorkspace();

			hasReportedViews = false;
			drawnFrameCount = 0;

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

			if (PlayMode.IsActive) StopPlay();
			Time.TimeScale = savedEditorScale;
			ShaderBuild.Shutdown();
			NativeBridge.SetAttachedScriptsRunning(true);
			ShutdownWorkspace();
			hierarchyWindow = null;
			inspectorWindow = null;
			projectWindow = null;
			editorFont?.Dispose();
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
			if (!IsRunning || !ui.IsFrameOpen || !IsVisible || width <= 0 || height <= 0) return;
			UiTheme pPreviousTheme = ui.Theme;
			ui.Theme = s_pEditorTheme;
			ui.DrawList?.PushClip(new UiRect(0, 0, width, height));
			try { DrawWorkspace(ui, input, width, height); }
			finally
			{
				ui.DrawList?.PopClip();
				ui.IsInputBlocked = false;
				ui.Theme = pPreviousTheme;
			}
		}

		// -----------------------------------------------------------------
		// The chrome
		// -----------------------------------------------------------------

		/// <summary>Builds the menu bar and the toolbar once, so a frame draws and runs them, never creates them.</summary>
		private static void BuildChrome()
		{
			menus.Clear();

			Menu fileMenu = new Menu("File");
			fileMenu.Items.Add(new MenuItem("Save Scene   Ctrl+S", () => SaveScene()));
			fileMenu.Items.Add(new MenuItem("Reload Scene", ReloadScene));
			fileMenu.Items.Add(new MenuItem("Exit", RequestExit));
			menus.Add(fileMenu);

			Menu viewMenu = new Menu("View");
			viewMenu.Items.Add(new MenuItem("Hierarchy", ToggleHierarchyWindow));
			viewMenu.Items.Add(new MenuItem("Inspector", ToggleInspectorWindow));
			viewMenu.Items.Add(new MenuItem("Project", ToggleProjectWindow));
			viewMenu.Items.Add(new MenuItem("Console", () => { s_pBottomDock!.IsVisible = true; s_pBottomDock.ActiveTabIndex = 1; }));
			viewMenu.Items.Add(new MenuItem("Reset Workspace", ResetWorkspace));
			menus.Add(viewMenu);

			Menu playMenu = new Menu("Play");
			playMenu.Items.Add(new MenuItem("Play / Pause (F5)", TogglePlay));
			playMenu.Items.Add(new MenuItem("Stop (F6)", StopPlay));
			playMenu.Items.Add(new MenuItem("Step", StepPlay));
			menus.Add(playMenu);

			Menu rendering = new Menu("Rendering");
			foreach (string asset in PipelineFiles.Available())
			{
				rendering.Items.Add(new MenuItem(asset, () =>
				{
					try
					{
						PipelineFiles.Select(asset);
						(RenderPipelineManager.ActivePipeline as BuiltinRenderPipeline)?.RequestReload();
					}
					catch (Exception error) { Debug.LogWarning($"Cannot select '{asset}'. {error.Message}"); }
				}));
			}
			rendering.Items.Add(new MenuItem("Reload pipeline", () =>
				(RenderPipelineManager.ActivePipeline as BuiltinRenderPipeline)?.RequestReload()));
			menus.Add(rendering);

		}

		/// <summary>Draws the menu bar and remembers how many rows it drew.</summary>
		private static void DrawMenuBar(IMGUIUtility ui, int width)
		{
			// The View menu's ticks follow the windows: a menu that said a window was
			// shown while it was closed would be lying about the editor's own state.
			menus[1].Items[0].IsChecked = hierarchyWindow?.IsVisible ?? false;
			menus[1].Items[1].IsChecked = inspectorWindow?.IsVisible ?? false;
			menus[1].Items[2].IsChecked = s_pBottomDock is { IsVisible: true, ActiveTabIndex: 0 };
			menus[1].Items[3].IsChecked = s_pBottomDock is { IsVisible: true, ActiveTabIndex: 1 };
			if (RenderPipelineManager.ActivePipeline is BuiltinRenderPipeline renderer)
				foreach (var item in menus[3].Items)
					item.IsChecked = item.Label == renderer.ActiveName;

			UiRect barBounds = new UiRect(0.0f, 0.0f, width, EditorColors.MenuBarHeight);
			ui.MenuBarControl(MenuIdBase, barBounds, menus, editorFont);
			lastMenuRowCount = ui.DrawnMenuItemCount;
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
				string executableDirectory = VspEngine.Application.ExecutableDirectory;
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
				+ WindowCount + " workspace panel(s)"
				+ ", a menu bar of " + MenuCount + " menu(s) and " + lastMenuRowCount + " row(s)"
				+ " and a toolbar of " + lastToolbarButtonCount + " button(s)"
				+ ", by the immediate-mode UI layer.");
		}

		// -----------------------------------------------------------------
		// The keys
		// -----------------------------------------------------------------

		/// <summary>Handle play controls. Save runs after the Inspector commits the focused field.</summary>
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
			if (PlayMode.IsStopped)
			{
				var playCamera = Camera.Main ?? Array.Find(Camera.All(), c => c.OwnerGameObject?.ActiveSelf == true);
				if (playCamera == null) { Notify("Add a Camera in Hierarchy before playing"); return; }
				editScene = SceneSerializer.CaptureScene();
				Camera.Main = playCamera;
				s_bSceneView = false;
				s_pSceneCamera.CancelDrag();
			}
			PlayMode.Toggle();
			RecompileShadersForPlayIfNeeded();
		}

		/// <summary>Freezes a running session; a session that is not running is reported by the play state.</summary>
		private static void PausePlay() => PlayMode.Pause();

		/// <summary>Ends the session, putting the time scale back the way it was found.</summary>
		private static void StopPlay()
		{
			if (PlayMode.IsStopped) return;
			PlayMode.Stop();
			NativeBridge.ResetScriptInstances();
			if (editScene != null)
			{
				if (!SceneSerializer.RestoreScene(editScene, true, out string error))
					Debug.LogError("Unable to restore edit scene. " + error);
				editScene = null;
				selectedGameObjectHandle = 0;
			}
			s_bSceneView = true;
		}

		/// <summary>Lets exactly one frame through a paused session.</summary>
		private static void StepPlay() => PlayMode.Step();

		/// <summary>
		/// THE ROADMAP'S SECOND TRIGGER: a GAME THAT IS BEING PLAYTESTED gets its shaders
		/// recompiled, through BuildTool, BEFORE the session it will run in. It happens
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

		internal static bool DefaultSceneExists
		{
			get
			{
				string path = Project.Current.GetDefaultScenePath();
				return File.Exists(path) || File.Exists(AssetMetaDataFile.GetSidecarPath(path));
			}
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

			if (!File.Exists(scenePath) && File.Exists(AssetMetaDataFile.GetSidecarPath(scenePath)))
				scenePath = AssetMetaDataFile.GetSidecarPath(scenePath);
			if (!SceneSerializer.TryLoadScene(scenePath, out SceneRecord record, out errorText))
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
				selectedGameObjectHandle = 0;
				hierarchyWindow?.ResetView();
				currentScene = SceneSerializer.CaptureHierarchy();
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

			if (!SceneSerializer.SaveScene(scenePath, out errorText))
			{
				return false;
			}

			Debug.Log("Editor: the live scene was written to '" + scenePath + "'.");
			return true;
		}

		/// <summary>THE SCENE IS SAVED, and the editor says what happened: a save that failed silently is a person's work lost.</summary>
		public static bool SaveScene()
		{
			if (PlayMode.IsActive) { Notify("Stop playing before saving"); return false; }
			if (!SaveSceneToDefaultScene(out string errorText))
			{
				Notify("Save failed. See Console for details");
				Debug.LogError("Editor: the scene could not be saved: " + errorText);
				return false;
			}

			projectWindow?.RequestRefresh();
			Debug.Log("Editor: saved the scene to the project's default scene.");
			Notify("Scene saved");
			return true;
		}

		/// <summary>Reads the project's default scene back over the live one.</summary>
		public static void ReloadScene()
		{
			if (PlayMode.IsActive) StopPlay();
			if (!LoadDefaultScene(true, out string errorText))
			{
				Debug.LogWarning("Editor: the project's default scene could not be reloaded: " + errorText);
				Notify("Reload failed. See Console");
				return;
			}
			Notify("Scene reloaded");
		}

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
			Debug.Log("Editor: deleted '" + deletedName + "'.");
		}

		internal static void RefreshInspectorResources() => inspectorWindow?.RefreshResources();

		private static void CreateEmptyObject() => CreateGameObject("GameObject");

		/// <summary>Adds a cube - the engine's own primitive with the two components that draw it.</summary>
		private static void CreateCube()
		{
			GameObject? cube = CreateGameObject("Cube");
			if (cube == null) return;
			var filter = MeshFilter.Create(cube);
			if (filter != null) filter.Mesh = Mesh.CreateCube(1);
			if (filter?.Mesh == null || MeshRenderer.Create(cube) == null)
			{
				cube.Destroy();
				selectedGameObjectHandle = 0;
				Debug.LogError("Editor: could not create a drawable cube.");
				return;
			}

			// Walk across the view so another cube at the focus point stays visible.
			Vector3 position = s_pSceneCamera.Target;
			Vector3 right = s_pSceneCamera.Right;
			for (int i = 0; i < currentScene.Objects.Count && currentScene.Objects.Exists(item =>
				Vector3.DistanceSquared(item.Transform.WorldPosition, position) < 1 &&
				item.Components.Exists(component => component.ComponentType == SceneComponentRecord.MeshRendererType)); ++i)
				position += right * 1.5f;
			cube.Transform.Position = position;
			if (s_bSceneView) s_pSceneCamera.Frame(cube);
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
			string uniqueName = name;
			for (int i = 2; currentScene.Objects.Exists(item => item.Name == uniqueName); ++i)
				uniqueName = $"{name} ({i})";
			GameObject? gameObject = GameObject.Create(uniqueName);
			if (gameObject == null)
			{
				Debug.LogError("Editor: the engine could not create '" + name + "'.");
				return null;
			}

			selectedGameObjectHandle = gameObject.NativeHandle;
			hierarchyWindow?.Reveal(selectedGameObjectHandle);
			Debug.Log("Editor: created '" + uniqueName + "'.");
			return gameObject;
		}

		private static void ToggleHierarchyWindow()
		{
			if (hierarchyWindow != null) hierarchyWindow.IsVisible = !hierarchyWindow.IsVisible;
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
				s_pBottomDock!.IsVisible = !s_pBottomDock.IsVisible || s_pBottomDock.ActiveTabIndex != 0;
				s_pBottomDock.ActiveTabIndex = 0;
			}
		}

		private static void RequestExit()
		{
			VspEngine.Application.RequestExit();
			Debug.Log("Editor: the run was asked to exit from the editor's menu.");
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

	}
}
