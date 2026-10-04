using System;

using VspEditor.Project;
using VspEditor.Viewports;

using VspEngine;
using VspEngine.Rendering;
using VspEngine.UI;
using VspEngine.UI.IMGUI;

namespace VspEditor
{
	/// <summary>
	/// THE EDITOR: the views, drawn with the engine's IMMEDIATE-MODE interface.
	///
	/// WHY IMMEDIATE MODE for the views. An editor's views are a FUNCTION of the
	/// current state - the scene right now, the selection right now - and almost
	/// nothing about them survives an event. A retained tree would have to be kept
	/// in step with a scene that is running under it; an immediate view cannot
	/// be out of step, because it is rebuilt from the scene every frame.
	///
	/// THE SHAPE IS THE DESIGN'S: a menu bar, a toolbar, three columns of panels and a
	/// status bar. The left column is the Hierarchy over the Project browser, the middle
	/// is the Scene over the Game, and the right is the Inspector - which is what makes
	/// the editor recognisable before anything is read.
	///
	/// EVERY PANEL IS STILL A WINDOW. A window remembers where it was put, drags by its
	/// tab bar, resizes by its corner grip and hides by its close box
	/// (<see cref="EditorWindowPanel"/>), and the arrangement below is the DEFAULT it
	/// starts from - not something the editor keeps undoing.
	///
	/// WHERE IT DRAWS. It is an OVERLAY of the engine's UI frame
	/// (<c>UiSystem.ImmediateOverlay</c>): its quads go into the frame's own draw
	/// list, after whatever interface the run published, so the editor is on top of
	/// it.
	///
	/// WHO TURNS IT ON. The RUN does: <c>--editor</c> makes VspEditor.dll the
	/// run's application, and <see cref="EditorGameModule"/> asks
	/// <see cref="EditorApplication"/> to start. Nothing here decides that.
	///
	/// Nothing throws and nothing is allocated per frame beyond the object list the
	/// hierarchy view reuses.
	/// </summary>
	public sealed class EditorWindow
	{
		// -------- The workspace --------
		// The three columns of the design, and the gap between everything. The gap is
		// small on purpose: the panels carry their own borders, so a wide gutter would
		// be a second, emptier border around each one.
		private const float Margin = EditorPalette.PanelGap;

		// THE DESIGN'S COLUMNS: a 288-pixel column of Hierarchy over Project, a
		// 330-pixel Inspector, and the views taking what is left. They are FIELDS rather
		// than constants because the design puts a draggable strip between them: a person
		// who wants a wider hierarchy drags the strip, and the layout follows.
		private const float DefaultColumnWidth = 288.0f;
		private const float DefaultRightColumnWidth = 330.0f;
		private const float MinimumColumnWidth = 180.0f;
		private const float MinimumRightColumnWidth = 220.0f;
		private const float MaximumColumnWidth = 560.0f;
		private const float MaximumRightColumnWidth = 640.0f;
		private const float PanelGap = EditorPalette.PanelGap;

		// Below these a column would be narrower than its own content, so the layout
		// falls back rather than drawing something unreadable.
		private const float MinimumCenterWidth = 180.0f;
		private const float MinimumRightWidth = 200.0f;

		/// <summary>The room the draggable strip between two columns takes.</summary>
		private const float ResizerStripWidth = EditorPalette.ResizerWidth;

		// The dock the retained-mode Panel draws, in the bottom-right corner. It is
		// HIDDEN until it is asked for: it is the retained-mode half of the interface
		// (see the class doc), and the design's status bar is what a person sees by
		// default.
		private const float DockWidth = 280.0f;
		private const float DockHeight = 150.0f;

		// Padding between a window and the view inside it. It is deliberately small:
		// the view inside keeps its OWN content layout.
		private const float WindowPadding = 2.0f;

		// How much of its report the Project view is given room for when the target can
		// afford it, and the smallest the Hierarchy is ever squeezed to.
		private const float ProjectReportHeight = 330.0f;
		private const float HierarchyMinimumHeight = 110.0f;

		// Where the WINDOWS start and stop: the menu bar and the toolbar are drawn across
		// the top of the frame and the status bar across the bottom, so nothing may be
		// laid out underneath either of them.
		private const float ContentTop = EditorPalette.MenuBarHeight + EditorPalette.ToolbarHeight;
		private const float ContentBottom = EditorPalette.StatusBarHeight;

		// The id the first window is submitted with. Each window uses a STRIDE of ids
		// because <see cref="EditorWindowPanel"/> needs three of its own (the close box,
		// the title bar and the grip) - two windows sharing one id would be one window
		// to the immediate layer.
		private const int WellWindowIdBase = 2100;
		private const int WellWindowIdStride = 16;

		/// <summary>Which tab of the centre window shows the scene.</summary>
		private const int SceneTabIndex = 0;

		/// <summary>Which tab of the centre window shows the game rather than the scene.</summary>
		private const int CenterTabGame = 1;

		// The id the first toolbar button is submitted with; the toolbar spaces its own
		// buttons out from here, and the range is kept clear of the windows above it.
		private const int ToolbarButtonIdBase = 2400;


		private readonly HierarchyPanel hierarchyPanel = new HierarchyPanel();
		private readonly InspectorPanel inspectorPanel = new InspectorPanel();
		private readonly ProjectPanel projectPanel = new ProjectPanel();
		private readonly SceneViewPanel sceneViewPanel = new SceneViewPanel();
		private readonly GameViewPanel gameViewPanel = new GameViewPanel();

		// The window each view is hosted in. They are created on the first frame the
		// editor draws, because their initial rectangle depends on the target size.
		private EditorWindowPanel? hierarchyWindow;
		private EditorWindowPanel? projectWindow;
		private EditorWindowPanel? centerWindow;
		private EditorWindowPanel? inspectorWindow;

		private bool hasPlacedWindows;
		private bool hasMovedAWindow;

		// The chrome across the top of the frame: the menu bar of what a person can ASK
		// FOR, and the toolbar of the controls they reach for constantly.
		private MenuBar? menuBar;
		private Toolbar? toolbar;
		private bool isGridShown = true;

		// The workspace's own widths, and the drag the strip between two columns makes.
		private float leftColumnWidth = DefaultColumnWidth;
		private float rightColumnWidth = DefaultRightColumnWidth;
		private float resizerDragStartWidth;
		private float resizerDragStartX;
		private int draggingResizerSide;

		// The transform space the transform toolbar edits in: world (the default) or the
		// object's own local space. The design's "Local / Global" control switches it.
		private bool isLocalSpace;

		/// <summary>
		/// The action of a menu ROW that is not a control: a separator or a line of
		/// explanation. It is the menu bar's own marker (<see cref="MenuBar.NoAction" />),
		/// so a row that does nothing is drawn as text rather than as a control.
		/// </summary>
		private static Action NoAction => MenuBar.NoAction;

		private Canvas? dockCanvas;
		private Panel? dockPanel;
		private Button? playToggleButton;
		private Button? stopPlayButton;
		private bool isDockShown;

		private bool hasAutoSelected;

		/// <summary>False stops it drawing; the state it holds is kept.</summary>
		public bool IsVisible { get; set; } = true;

		/// <summary>
		/// Whether an editor that opens with NOTHING selected selects the scene's
		/// first object, so its inspector is not empty on the first frame. It happens
		/// ONCE: after that the user's selection - including "nothing" - is what the
		/// editor keeps.
		/// </summary>
		public bool AutoSelectFirstObject { get; set; } = true;

		/// <summary>The object the hierarchy view has selected (0 = none).</summary>
		public uint SelectedGameObjectHandle => hierarchyPanel.SelectedGameObjectHandle;

		/// <summary>Objects the scene held when the hierarchy last drew (for a host that reports).</summary>
		public int HierarchyObjectCount => hierarchyPanel.ObjectCount;

		/// <summary>Rows the hierarchy tree actually drew (a collapsed parent hides its children).</summary>
		public int HierarchyRowCount => hierarchyPanel.RowCount;

		/// <summary>Rows the menu bar drew last frame (its titles, and an open drop-down).</summary>
		public int MenuRowCount => menuBar?.DrawnItemCount ?? 0;

		/// <summary>Menus the menu bar offers.</summary>
		public int MenuCount => menuBar?.Menus.Count ?? 0;

		/// <summary>Buttons the toolbar drew last frame.</summary>
		public int ToolbarButtonCount => toolbar?.DrawnButtonCount ?? 0;

		/// <summary>Windows the editor hosts (the centre column is ONE window with two tabs).</summary>
		public int WindowCount =>
			(hierarchyWindow != null ? 1 : 0) + (projectWindow != null ? 1 : 0) +
			(centerWindow != null ? 1 : 0) + (inspectorWindow != null ? 1 : 0);

		/// <summary>Fields the inspector drew last frame.</summary>
		public int InspectorFieldCount => inspectorPanel.FieldCount;

		/// <summary>Rows the project view drew last frame.</summary>
		public int ProjectItemCount => projectPanel.ItemCount;

		/// <summary>Assets the asset browser found.</summary>
		public int ProjectAssetCount => projectPanel.AssetCount;

		/// <summary>
		/// Whether the Scene view has been LAID OUT - which, with the centre column's
		/// tabs, is the honest question: a view behind the Game tab is laid out every
		/// frame (so the host keeps a picture for it) and drawn only when it is in front.
		/// </summary>
		public bool HasSceneViewLayout => sceneViewPanel.HasViewportBounds;

		/// <summary>True once the Scene view has a camera of its own to navigate.</summary>
		public bool HasSceneViewCamera => sceneViewPanel.HasEditorCamera;

		/// <summary>
		/// Gives the Scene view its own camera (null takes it away). See
		/// <see cref="EditorApplication.SetSceneViewCamera"/> for who calls this and
		/// why a view with no camera must not navigate.
		/// </summary>
		public void SetSceneViewCamera(Camera? camera)
		{
			sceneViewPanel.ViewCamera = camera;
		}

		/// <summary>Whether the Game view has been laid out (see <see cref="HasSceneViewLayout" />).</summary>
		public bool HasGameViewLayout => gameViewPanel.HasViewportBounds;

		/// <summary>How many levels deep the scene's parent chains go (0 = no parenting).</summary>
		public int HierarchyDeepestDepth => hierarchyPanel.DeepestDepth;

		/// <summary>The camera the Scene view looks through (null while it has none).</summary>
		public Camera? SceneViewCamera => sceneViewPanel.ViewCamera;

		/// <summary>The camera the Game view resolved for the frame it last drew.</summary>
		public Camera? GameViewCamera => gameViewPanel.ViewCamera;

		/// <summary>The rectangle the Scene view's picture area drew into (empty before its first draw).</summary>
		public UiRect SceneViewBounds => sceneViewPanel.LastViewportBounds;

		/// <summary>The rectangle the Game view's picture area drew into (empty before its first draw).</summary>
		public UiRect GameViewBounds => gameViewPanel.LastViewportBounds;

		/// <summary>True while the Scene view has an offscreen target to show.</summary>
		public bool HasSceneViewTarget => sceneViewPanel.HasTarget;

		/// <summary>True while the Game view has an offscreen target to show.</summary>
		public bool HasGameViewTarget => gameViewPanel.HasTarget;

		/// <summary>
		/// Gives the views the offscreen targets a host rendered for them (null takes
		/// them away). This is the hand-off the panels document: the HOST creates the
		/// target, renders the view's camera into it and releases it, and the panel
		/// only draws what is in it.
		/// </summary>
		public void SetViewTargets(RenderTarget? sceneViewTarget, RenderTarget? gameViewTarget)
		{
			sceneViewPanel.Target = sceneViewTarget;
			gameViewPanel.Target = gameViewTarget;
		}

		/// <summary>
		/// Draws the editor into the frame the immediate-mode layer has open. The
		/// font is an argument because immediate mode resolves no fonts of its own;
		/// with none the panels still draw their frames and rows, without text.
		///
		/// THE ORDER IS THE DESIGN'S: the chrome across the top, the workspace under it,
		/// the status bar at the bottom, and the open menu over everything.
		/// </summary>
		public void Draw(ImmediateUi ui, Font? font, int width, int height)
		{
			if (ui == null || !ui.IsFrameOpen || !IsVisible || width <= 0 || height <= 0)
			{
				return;
			}

			// THE EDITOR DRAWS WITH ITS OWN THEME (see EditorTheme): the engine's widgets -
			// an input field, a toggle, a slider - read the frame's theme, and the engine's
			// default is a game's look. It is put back before this returns, so the game's
			// own interface keeps the theme it was drawn with.
			UiTheme previousTheme = ui.Theme;
			ui.Theme = EditorTheme.Current;

			SceneRecord scene = SceneSerializer.CaptureScene();

			// THE BACKDROP: what is behind a gap between two panels, and what a panel that
			// does not cover its window shows through.
			ui.Rectangle(new UiRect(0.0f, 0.0f, width, height), EditorPalette.WindowBackground);

			EnsureChrome();

			// The menu bar's right end says what the editor has open; the project itself is
			// named again in the status bar, which is the design's own place for it.
			menuBar!.RightText = DescribeProject();
			SyncToolbarSelection();

			float chromeHeight = menuBar.Draw(ui, font, new UiRect(0.0f, 0.0f, width, EditorPalette.MenuBarHeight));
			toolbar!.Draw(ui, font, new UiRect(0.0f, chromeHeight, width, EditorPalette.ToolbarHeight), ToolbarButtonIdBase);

			EnsureWindows();

			// The drag on a strip between two columns is read BEFORE the layout runs, so
			// the frame that is drawn is the frame the new width belongs to.
			UpdateColumnResizers(ui);
			LayoutWindows(width, height);

			EditorWindowPanel hierarchyWindow = this.hierarchyWindow!;
			EditorWindowPanel projectWindow = this.projectWindow!;
			EditorWindowPanel centerWindow = this.centerWindow!;
			EditorWindowPanel inspectorWindow = this.inspectorWindow!;

			// THE HIERARCHY FIRST: a click in the tree is what the inspector then shows,
			// so it is drawn - and read back - before the inspector.
			UiRect hierarchyContent = hierarchyWindow.Draw(ui, font, WellWindowIdBase, WindowPadding);
			ReportWindowMove(hierarchyWindow);
			if (HasContentArea(hierarchyContent))
			{
				hierarchyPanel.Draw(ui, font, hierarchyContent, scene);

				if (!hasAutoSelected && AutoSelectFirstObject && hierarchyPanel.ObjectCount > 0)
				{
					// The tree the hierarchy just built is where this comes from, so the
					// editor selects an object the scene really has - and the inspector
					// draws its fields in this same frame.
					hasAutoSelected = true;
					hierarchyPanel.SelectedGameObjectHandle = hierarchyPanel.GetFirstGameObjectHandle();
				}
			}

			UiRect projectContent = projectWindow.Draw(ui, font, WellWindowIdBase + WellWindowIdStride, WindowPadding);
			ReportWindowMove(projectWindow);
			if (HasContentArea(projectContent))
			{
				projectPanel.Draw(ui, font, projectContent);
			}

			// EACH VIEW LOOKS THROUGH ITS OWN CAMERA, resolved before it draws so the
			// line under the picture names the camera that frame.
			sceneViewPanel.ResolveViewCamera();
			gameViewPanel.ResolveViewCamera();

			// WHAT THE SELECTION IS, so the transform toolbar edits something. Resolved
			// through the engine public handle accessor: the editor is a separate
			// assembly and never sees the engine internals.
			GameObject? selectedObject = GameObject.FromHandle(SelectedGameObjectHandle);
			sceneViewPanel.SelectedTransform =
				(selectedObject != null && selectedObject.HasValidTransform) ? selectedObject.Transform : null;

			// NAVIGATION ONLY WRITES A CAMERA THE VIEW OWNS. Without one - a host that gave
			// the view none - a drag would move whatever camera the view fell back to, so
			// the view stops navigating instead.
			sceneViewPanel.IsNavigationEnabled = sceneViewPanel.HasEditorCamera;
			sceneViewPanel.IsLocalSpace = isLocalSpace;

			// THE CENTRE COLUMN IS ONE WINDOW WITH TWO TABS. The tab in front draws - its
			// chrome, its picture and its report rows - and the tab behind is LAID OUT, so
			// the host keeps rendering a picture for it and switching tabs shows one rather
			// than an empty rectangle (ViewportPanel.LayoutPicture).
			sceneViewPanel.SelectedRecord = FindObjectRecord(scene, SelectedGameObjectHandle);

			UiRect centerContent = centerWindow.Draw(ui, font, WellWindowIdBase + (WellWindowIdStride * 2), WindowPadding);
			ReportWindowMove(centerWindow);
			if (HasContentArea(centerContent))
			{
				if (centerWindow.ActiveTabIndex == CenterTabGame)
				{
					gameViewPanel.Draw(ui, font, centerContent);
					sceneViewPanel.LayoutPicture(centerContent);
				}
				else
				{
					// THE VIEW DRAWS ITSELF, chrome and report rows included (see
					// ViewportPanel): the grid goes over the PICTURE, which is the rectangle
					// the view just laid out, so what a person sees has the design's grid
					// over it without a second toolbar above it.
					sceneViewPanel.Draw(ui, font, centerContent);
					DrawGridOverlay(ui, sceneViewPanel.LastViewportBounds);
					gameViewPanel.LayoutPicture(centerContent);
				}
			}

			// Read AFTER the hierarchy drew: the selection this frame is the one the
			// click in that call just made.
			UiRect inspectorContent = inspectorWindow.Draw(ui, font, WellWindowIdBase + (WellWindowIdStride * 3), WindowPadding);
			ReportWindowMove(inspectorWindow);
			if (HasContentArea(inspectorContent))
			{
				// THE INSPECTOR EDITS THE LIVE OBJECT, not the captured record: what a
				// person changes here is the transform and the components the game is
				// running, seen through the same public API the game itself uses.
				inspectorPanel.Draw(ui, font, inspectorContent, selectedObject, scene);
			}

			// THE STRIPS LAST, so the hover they draw is on top of the panels either side
			// of them, exactly as the design's resizer is.
			DrawColumnResizers(ui);

			DrawStatusBar(ui, font, width, height);
			UpdateDock(width, height);

			// The frame's theme goes back exactly as it was found: everything drawn AFTER
			// the editor - and every canvas of the NEXT frame - is a game's interface, not
			// the editor's.
			ui.Theme = previousTheme;
		}

		/// <summary>
		/// True when a window handed back room to draw a view in. A CLOSED window hands
		/// back an empty rectangle, and a view drawn into one would report rows it did
		/// not draw and a picture it does not have - so a closed window is skipped
		/// instead of being asked.
		/// </summary>
		private static bool HasContentArea(UiRect contentBounds)
		{
			return contentBounds.Width > 0.0f && contentBounds.Height > 0.0f;
		}

		/// <summary>
		/// The arrangement is the design's - Hierarchy over Project on the left, Scene
		/// over Game in the middle, Inspector down the right - expressed as window
		/// rectangles. A target too narrow for three columns falls back to TWO, and one
		/// too narrow for those to ONE, because a column narrower than its own content is
		/// worse than a taller stack.
		///
		/// A window a person has MOVED keeps the position it was moved to: the layout
		/// only runs while a window has not been dragged, which is what makes an
		/// arrangement a DEFAULT rather than something the editor keeps undoing.
		/// </summary>
		private void LayoutWindows(int width, int height)
		{
			EnsureWindows();

			EditorWindowPanel hierarchyWindow = this.hierarchyWindow!;
			EditorWindowPanel projectWindow = this.projectWindow!;
			EditorWindowPanel centerWindow = this.centerWindow!;
			EditorWindowPanel inspectorWindow = this.inspectorWindow!;

			float top = ContentTop + Margin;
			float columnHeight = height - top - ContentBottom - Margin;
			if (columnHeight < 1.0f)
			{
				columnHeight = 1.0f;
			}

			// The strips a person drags sit BETWEEN the columns, so the room a column
			// takes is its width plus the strip beside it.
			float leftLeft = Margin;
			float maximumLeftWidth = MathF.Max(MinimumColumnWidth, (width - (Margin * 2.0f) - MinimumCenterWidth - ResizerStripWidth - (PanelGap * 4.0f)) * 0.5f);
			float leftWidth = Math.Clamp(leftColumnWidth, MinimumColumnWidth, MathF.Min(MaximumColumnWidth, maximumLeftWidth));
			float rightWidth = Math.Clamp(rightColumnWidth, MinimumRightColumnWidth, MathF.Min(MaximumRightColumnWidth, width * 0.45f));
			float rightLeft = width - Margin - rightWidth;
			float centerLeft = leftLeft + leftWidth + PanelGap + ResizerStripWidth;
			float centerWidth = rightLeft - PanelGap - ResizerStripWidth - centerLeft;

			float hierarchyHeight = columnHeight * 0.42f;
			float projectTop = top + hierarchyHeight + PanelGap;
			float projectHeight = columnHeight - hierarchyHeight - PanelGap;

			if (!hasPlacedWindows || !hasMovedAWindow)
			{
				// THE DESIGN'S SPLIT: the Hierarchy takes 43 per cent of the column and
				// the Project the rest. The Project view keeps a floor of its own so the
				// folder rows and the tiles under them are never squeezed to nothing; a
				// target too small for that says so through the row counts it reports
				// (Editor: hierarchy ... project N item(s)) rather than by hiding it.
				float designHierarchyHeight = columnHeight * 0.43f;
				float reservedProjectHeight = MathF.Min(ProjectReportHeight, MathF.Max(0.0f, columnHeight - PanelGap - HierarchyMinimumHeight));
				hierarchyHeight = MathF.Max(HierarchyMinimumHeight, MathF.Min(designHierarchyHeight, columnHeight - PanelGap - reservedProjectHeight));
				projectHeight = MathF.Max(0.0f, columnHeight - hierarchyHeight - PanelGap);
				projectTop = top + hierarchyHeight + PanelGap;

				hierarchyWindow.Bounds = new UiRect(leftLeft, top, leftWidth, hierarchyHeight);
				projectWindow.Bounds = new UiRect(leftLeft, projectTop, leftWidth, projectHeight);

				if (centerWidth >= MinimumCenterWidth && rightWidth >= MinimumRightWidth)
				{
					// THREE COLUMNS: the views in the middle, the inspector down the right.
					// THE VIEWS ARE ONE WINDOW WITH TWO TABS, which is the design's centre
					// column and what the reference implementation does: Scene and Game are
					// two ways of looking at one thing, so they share the rectangle and the
					// tab bar is what switches between them.
					centerWindow.Bounds = new UiRect(centerLeft, top, centerWidth, columnHeight);
					inspectorWindow.Bounds = new UiRect(rightLeft, top, rightWidth, columnHeight);
				}
				else if (centerWidth >= MinimumCenterWidth)
				{
					// TWO COLUMNS: the views take the middle and the inspector goes under
					// them, which is what a target too narrow for three can still show.
					centerWindow.Bounds = new UiRect(centerLeft, top, centerWidth, columnHeight * 0.55f);
					inspectorWindow.Bounds = new UiRect(leftLeft, projectTop + projectHeight + PanelGap, leftWidth, HierarchyMinimumHeight);
				}
				else
				{
					// ONE COLUMN: the views are stacked under the left column, so every view
					// keeps a usable width.
					float stackTop = projectTop + projectHeight + PanelGap;
					float stackHeight = MathF.Max(60.0f, columnHeight * 0.3f);
					centerWindow.Bounds = new UiRect(leftLeft, stackTop, leftWidth, stackHeight);
					inspectorWindow.Bounds = new UiRect(leftLeft, stackTop, leftWidth, stackHeight);
				}

				hasPlacedWindows = true;
			}

			// KEEP EVERY WINDOW ON SCREEN: a window dragged past the edge of a target
			// that then shrank would be unreachable, with no way to drag it back.
			// THE STRIPS BETWEEN THE COLUMNS: the design's draggable gaps. Their
			// rectangles are remembered here because the drag that changes a column's
			// width is read before the next layout runs.
			leftResizerBounds = new UiRect(
				leftLeft + leftWidth + (PanelGap * 0.5f),
				top,
				ResizerStripWidth,
				columnHeight);
			rightResizerBounds = new UiRect(
				rightLeft - PanelGap - ResizerStripWidth + (PanelGap * 0.5f),
				top,
				ResizerStripWidth,
				columnHeight);

			hierarchyWindow.ClampToViewport(width, height, Margin);
			projectWindow.ClampToViewport(width, height, Margin);
			centerWindow.ClampToViewport(width, height, Margin);
			inspectorWindow.ClampToViewport(width, height, Margin);
		}

		// -----------------------------------------------------------------
		// Chrome
		// -----------------------------------------------------------------

		/// <summary>
		/// Creates the menu bar and the toolbar once, with what they offer.
		///
		/// WHAT EACH OFFERS is an ACTION, and every action goes through a call the
		/// editor already has - the same one a keyboard shortcut makes - so a menu item,
		/// a toolbar button and a key cannot drift apart. Nothing is offered that does
		/// nothing: a row that acted on nothing would be a lie about the editor.
		/// </summary>
		private void EnsureChrome()
		{
			if (menuBar != null)
			{
				return;
			}

			menuBar = new MenuBar();

			// FILE: what a person does TO the project.
			MenuBar.Menu fileMenu = menuBar.AddMenu("File");
			fileMenu.Items.Add(new MenuBar.MenuItem("Save Scene", OnSaveSceneRequested));
			fileMenu.Items.Add(new MenuBar.MenuItem("Save Scene (F2)", NoAction));
			// There is no "Save Project" row: the project file belongs to the project
			// (Project/Config.json, staged by its build and edited like any other
			// source file), so the editor has nothing to write back.
			fileMenu.Items.Add(new MenuBar.MenuItem("", NoAction));

			// EDIT: what a person does to the SELECTION and to the RUN. Every transform row
			// is the SAME one step the transform toolbar makes, so the menu is a second way
			// to reach it rather than a second implementation of it; the play rows go
			// through PlayMode, which is the one place that owns the simulation's state.
			MenuBar.Menu editMenu = menuBar.AddMenu("Edit");
			editMenu.Items.Add(new MenuBar.MenuItem("Move the selection", () => TransformSelectionToolbar("position")));
			editMenu.Items.Add(new MenuBar.MenuItem("Turn the selection", () => TransformSelectionToolbar("rotation")));
			editMenu.Items.Add(new MenuBar.MenuItem("Scale the selection", () => TransformSelectionToolbar("scale")));
			editMenu.Items.Add(new MenuBar.MenuItem("", NoAction));
			editMenu.Items.Add(new MenuBar.MenuItem("Play", OnPlayToggleRequested));
			editMenu.Items.Add(new MenuBar.MenuItem("Pause", OnPauseRequested));
			editMenu.Items.Add(new MenuBar.MenuItem("Step one frame", OnStepRequested));
			editMenu.Items.Add(new MenuBar.MenuItem("Stop", OnStopPlayRequested));

			// ASSETS: what a person does to the PROJECT'S CONTENT.
			MenuBar.Menu assetsMenu = menuBar.AddMenu("Assets");
			assetsMenu.Items.Add(new MenuBar.MenuItem("Create an asset", () => projectPanel.CreateSelectedType()));
			assetsMenu.Items.Add(new MenuBar.MenuItem("Delete the selected asset", () => projectPanel.DeleteSelected()));
			assetsMenu.Items.Add(new MenuBar.MenuItem("Save the scene", OnSaveSceneRequested));
			assetsMenu.Items.Add(new MenuBar.MenuItem("Refresh", () => projectPanel.RequestRefresh()));

			// GAMEOBJECT: the scene. The editor reaches the scene through the engine's
			// public API, so what it may do here is what that API offers.
			MenuBar.Menu gameObjectMenu = menuBar.AddMenu("GameObject");
			gameObjectMenu.Items.Add(new MenuBar.MenuItem("Select the first object", OnSelectFirstObjectClicked));
			gameObjectMenu.Items.Add(new MenuBar.MenuItem("Frame the selection in the scene view", OnFrameSelectionClicked));
			gameObjectMenu.Items.Add(new MenuBar.MenuItem("Objects are created by the game's own code", NoAction));

			// COMPONENT: what an object is made of. Creating one belongs to the game that
			// owns the object model, so this menu reports rather than pretends.
			MenuBar.Menu componentMenu = menuBar.AddMenu("Component");
			componentMenu.Items.Add(new MenuBar.MenuItem("Components are created by the game's own code", NoAction));
			componentMenu.Items.Add(new MenuBar.MenuItem("The inspector shows what an object already carries", NoAction));

			// WINDOW: the editor's own parts, which is what makes closing one safe.
			MenuBar.Menu windowMenu = menuBar.AddMenu("Window");
			windowMenu.Items.Add(new MenuBar.MenuItem("Show every window", OnShowEveryWindowClicked));
			windowMenu.Items.Add(new MenuBar.MenuItem("Reset the layout", OnResetLayoutClicked));
			windowMenu.Items.Add(new MenuBar.MenuItem("Show the Scene view (Ctrl+1)", OnShowSceneTabClicked));
			windowMenu.Items.Add(new MenuBar.MenuItem("Show the Game view (Ctrl+2)", OnShowGameTabClicked));
			windowMenu.Items.Add(new MenuBar.MenuItem("Grid", OnToggleGridClicked));
			windowMenu.Items.Add(new MenuBar.MenuItem("Local / Global space", OnToggleSpaceClicked));
			windowMenu.Items.Add(new MenuBar.MenuItem("Editor dock", OnToggleDockClicked));

			// HELP: what the editor is and what it is doing.
			MenuBar.Menu helpMenu = menuBar.AddMenu("Help");
			helpMenu.Items.Add(new MenuBar.MenuItem("VspEditor: the engine's own editor", NoAction));
			helpMenu.Items.Add(new MenuBar.MenuItem("Save Scene (F2), Play/Pause (F5), Stop (F6)", NoAction));

			toolbar = new Toolbar();

			// THE TOOLS at the left, as the design draws them: a MARK per tool, one of
			// them the current one. Hand pans the view, and the other five choose which
			// part of the transform a step edits - which is what the transform strip and
			// the arrow keys then act on (see SceneViewPanel.SelectTool).
			toolbar.AddButton("", () => OnToolSelected("hand"), ToolGroupName, ToolbarSection.Left, EditorIcon.Hand);
			toolbar.AddButton("", () => OnToolSelected("move"), ToolGroupName, ToolbarSection.Left, EditorIcon.Move);
			toolbar.AddButton("", () => OnToolSelected("rotate"), ToolGroupName, ToolbarSection.Left, EditorIcon.Rotate);
			toolbar.AddButton("", () => OnToolSelected("scale"), ToolGroupName, ToolbarSection.Left, EditorIcon.Scale);
			toolbar.AddButton("", () => OnToolSelected("rect"), ToolGroupName, ToolbarSection.Left, EditorIcon.Rect);
			toolbar.AddButton("", () => OnToolSelected("transform"), ToolGroupName, ToolbarSection.Left, EditorIcon.Transform);
			toolbar.AddSeparator();

			// The three view controls beside them: where the scene view looks, which space
			// a transform is edited in, and whether the grid is drawn. Each one is a MARK
			// whose pressed state IS the state it names.
			toolbar.AddButton("", OnFrameSelectionClicked, "", ToolbarSection.Left, EditorIcon.Pivot);
			toolbar.AddButton("", OnToggleSpaceClicked, SpaceGroupName, ToolbarSection.Left, EditorIcon.Space);
			toolbar.AddButton("", OnToggleGridClicked, GridGroupName, ToolbarSection.Left, EditorIcon.Grid);

			// THE PLAY CONTROLS in the middle: they are buttons rather than a group, each
			// one an ACTION, and the state they change is PlayMode's own. PLAY is the one
			// control that starts something, which is why it carries its own colour.
			Toolbar.ToolbarButton playButton = toolbar.AddButton("", OnPlayToggleRequested, "", ToolbarSection.Center, EditorIcon.Play);
			playButton.LabelColor = EditorPalette.PlayGreen;
			toolbar.AddButton("", OnPauseRequested, "", ToolbarSection.Center, EditorIcon.Pause);
			toolbar.AddButton("", OnStepRequested, "", ToolbarSection.Center, EditorIcon.Step);
			toolbar.AddButton("", OnStopPlayRequested, "", ToolbarSection.Center, EditorIcon.Stop);

			// THE VIEW CONTROLS at the right: which layers the hierarchy shows, and where
			// the windows are put.
			toolbar.AddTextButton("Layers", OnCycleLayerFilterClicked, ToolbarSection.Right);
			toolbar.AddTextButton("Layout", OnResetLayoutClicked, ToolbarSection.Right);
		}

		// The names of the toolbar's toggle groups: the tools are one choice, and the
		// space and the grid are each a mark whose pressed state is its own state.
		private const string ToolGroupName = "tool";
		private const string SpaceGroupName = "space";
		private const string GridGroupName = "grid";

		/// <summary>
		/// The grid the design draws over the scene view. It is drawn OVER the picture
		/// because that is where the design puts it, and it is what the Window menu's Grid
		/// row and the view toolbar's switch turn off.
		/// </summary>
		private void DrawGridOverlay(ImmediateUi ui, UiRect pictureBounds)
		{
			if (!isGridShown)
			{
				return;
			}

			EditorDraw.Grid(ui, pictureBounds, 32.0f, new Color(1.0f, 1.0f, 1.0f, 0.05f));
		}

		/// <summary>
		/// The strip along the bottom, which is the design's: a lamp and what the run is
		/// doing at the left, the project's own counts beside it, and the frame rate and
		/// the project's identity at the right.
		///
		/// Every item is read from the thing that owns it - the play state from
		/// <see cref="PlayMode"/>, the counts from the panels that drew them, the frame
		/// rate from the engine's own clock - so the status bar cannot say something the
		/// editor is not doing. Nothing on it is a control, for the same reason: an item
		/// that looked pressable and was only a fact would be a lie about the editor.
		/// </summary>
		private void DrawStatusBar(ImmediateUi ui, Font? font, int width, int height)
		{
			UiRect barBounds = new UiRect(0.0f, height - EditorPalette.StatusBarHeight, width, EditorPalette.StatusBarHeight);
			ui.Rectangle(barBounds, EditorPalette.HeaderBackground);
			ui.Rectangle(new UiRect(barBounds.Left, barBounds.Top, barBounds.Width, ui.Theme.LineThickness), EditorPalette.Border);

			float itemLeft = barBounds.Left + 12.0f;

			// THE LAMP: green while the editor is ready, amber while a session is running
			// or held - the one colour that says "this is not the resting state" without
			// being read.
			float dotTop = barBounds.Top + ((barBounds.Height - 7.0f) * 0.5f);
			EditorDraw.StatusDot(ui, itemLeft, dotTop, 7.0f, PlayMode.IsActive ? EditorPalette.StatusWarn : EditorPalette.StatusOk);
			itemLeft += 7.0f + 7.0f;

			itemLeft = DrawStatusItem(ui, font, barBounds, itemLeft, DescribeRunState());
			itemLeft = DrawStatusItem(ui, font, barBounds, itemLeft, "Assets: " + projectPanel.AssetCount);
			itemLeft = DrawStatusItem(ui, font, barBounds, itemLeft, "Scene: " + hierarchyPanel.ObjectCount + " object(s)");
			itemLeft = DrawStatusItem(ui, font, barBounds, itemLeft, hierarchyPanel.DescribeLayerFilter());

			// THE RIGHT END, from the outside in: the project first, then the frame rate,
			// so a narrow target loses the frame rate before it loses what is open.
			string projectText = "VspEditor" + (VspProject.Current.IsValid
				? " - " + VspProject.Current.ProjectName + " v" + VspProject.Current.ProjectVersion
				: string.Empty);
			float projectWidth = EditorDraw.MeasureText(font, projectText);
			EditorDraw.Text(ui, font, new UiRect(barBounds.Right - projectWidth - 12.0f, barBounds.Top, projectWidth, barBounds.Height),
				projectText, EditorPalette.TextFaint);

			string fpsText = "FPS: " + FormatFrameRate(Time.FramesPerSecond);
			float fpsWidth = EditorDraw.MeasureText(font, fpsText);
			float fpsLeft = barBounds.Right - projectWidth - 28.0f - fpsWidth;
			if (fpsLeft > itemLeft + 12.0f)
			{
				EditorDraw.Text(ui, font, new UiRect(fpsLeft, barBounds.Top, fpsWidth, barBounds.Height), fpsText, EditorPalette.TextDim);
			}
		}

		/// <summary>What the lamp is beside: the run's own state, in a word a person reads.</summary>
		private static string DescribeRunState()
		{
			if (PlayMode.IsPlaying)
			{
				return "Playing";
			}
			if (PlayMode.IsPaused)
			{
				return "Paused - step one frame or resume";
			}
			return "Ready";
		}

		/// <summary>The frame rate as a whole number: a status bar is read, not measured.</summary>
		private static string FormatFrameRate(float framesPerSecond)
		{
			if (framesPerSecond <= 0.0f || float.IsNaN(framesPerSecond) || float.IsInfinity(framesPerSecond))
			{
				return "-";
			}
			return ((int)MathF.Round(framesPerSecond)).ToString(System.Globalization.CultureInfo.InvariantCulture);
		}

		/// <summary>Selects the first object the tree drew, so the inspector opens on one.</summary>
		private void OnSelectFirstObjectClicked()
		{
			hierarchyPanel.SelectedGameObjectHandle = hierarchyPanel.GetFirstGameObjectHandle();
		}

		/// <summary>One item of the status bar, and where the next one starts.</summary>
		private static float DrawStatusItem(ImmediateUi ui, Font? font, UiRect barBounds, float left, string text)
		{
			if (string.IsNullOrEmpty(text))
			{
				return left;
			}

			float textWidth = EditorDraw.MeasureText(font, text);
			if (left + textWidth > barBounds.Right - 12.0f)
			{
				return left;
			}

			EditorDraw.Text(ui, font, new UiRect(left, barBounds.Top, textWidth, barBounds.Height), text, EditorPalette.TextDim);
			return left + textWidth + 18.0f;
		}

		/// <summary>What the menu bar's right end says: the project the editor has open.</summary>
		private static string DescribeProject()
		{
			if (!VspProject.Current.IsValid)
			{
				return string.Empty;
			}
			return VspProject.Current.ProjectName + " v" + VspProject.Current.ProjectVersion;
		}

		/// <summary>
		/// Creates the five window rectangles once, with their titles, and switches the
		/// frame of every hosted view OFF: the WINDOW draws the tab bar a person drags,
		/// and a frame drawn inside it as well would be a second title bar.
		/// </summary>
		private void EnsureWindows()
		{
			if (hierarchyWindow != null)
			{
				return;
			}

			hierarchyWindow = new EditorWindowPanel("Hierarchy", default) { MinimumWidth = 180.0f, MinimumHeight = 120.0f, Icon = EditorIcon.List };
			projectWindow = new EditorWindowPanel("Project", default) { MinimumWidth = 180.0f, MinimumHeight = 90.0f, Icon = EditorIcon.Folder };
			inspectorWindow = new EditorWindowPanel("Inspector", default) { MinimumWidth = 200.0f, MinimumHeight = 120.0f, Icon = EditorIcon.Properties };

			// THE CENTRE COLUMN: one window, two tabs, exactly as the design and the
			// reference implementation have it. Scene and Game are two views of one thing,
			// so they share the rectangle and the tab bar is what switches between them.
			centerWindow = new EditorWindowPanel("Scene", default) { MinimumWidth = 220.0f, MinimumHeight = 180.0f, Icon = EditorIcon.Mesh };
			centerWindow.AddTab("Scene", EditorIcon.Mesh);
			centerWindow.AddTab("Game", EditorIcon.Canvas);

			// The view inside a window keeps its own title in the TEXT it draws, so the
			// panel classes are told not to draw a frame of their own.
			hierarchyPanel.ShowFrame = false;
			projectPanel.ShowFrame = false;
			sceneViewPanel.ShowFrame = false;
			gameViewPanel.ShowFrame = false;
			inspectorPanel.ShowFrame = false;
		}

		/// <summary>
		/// Remembers that a person moved a window, which is what stops the default layout
		/// from putting it back where it was on the next frame.
		/// </summary>
		private void ReportWindowMove(EditorWindowPanel window)
		{
			if (window.IsMoving || window.IsResizing)
			{
				hasMovedAWindow = true;
			}
		}

		/// <summary>
		/// Puts every window back where the DEFAULT layout puts it. It is what a person
		/// reaches for after dragging something somewhere unhelpful, and what makes
		/// moving a window safe.
		/// </summary>
		private void OnResetLayoutClicked()
		{
			hasPlacedWindows = false;
			hasMovedAWindow = false;
		}

		/// <summary>Shows every window again, including the ones a close box hid.</summary>
		private void OnShowEveryWindowClicked()
		{
			if (hierarchyWindow != null) { hierarchyWindow.IsVisible = true; }
			if (projectWindow != null) { projectWindow.IsVisible = true; }
			if (centerWindow != null) { centerWindow.IsVisible = true; }
			if (inspectorWindow != null) { inspectorWindow.IsVisible = true; }
		}

		/// <summary>
		/// The record of one object of the captured scene, or null while the scene does
		/// not hold it. The scene view draws its selection outline from this, so the
		/// outline and the hierarchy's rows come from ONE reading of the scene.
		/// </summary>
		private static SceneObjectRecord? FindObjectRecord(SceneRecord scene, uint gameObjectHandle)
		{
			if (scene == null || gameObjectHandle == 0u)
			{
				return null;
			}

			foreach (SceneObjectRecord record in scene.Objects)
			{
				if (record.GameObjectHandle == gameObjectHandle)
				{
					return record;
				}
			}

			return null;
		}

		/// <summary>
		/// Selects a transform channel in the TOOLBAR and moves the transform toolbar to
		/// the same one, so a menu item, a toolbar button and a keyboard key reach one
		/// state instead of three.
		/// </summary>
		private void SetTransformChannel(string channelName)
		{
			sceneViewPanel.SelectTransformChannel(channelName);
		}

		/// <summary>
		/// What the Edit menu items do to the selection: the SAME edit the transform
		/// toolbar makes for one step, so the menu is a second way to reach it rather
		/// than a second implementation of it.
		/// </summary>
		private void TransformSelectionToolbar(string channelName)
		{
			sceneViewPanel.SelectTransformChannel(channelName);
			sceneViewPanel.StepSelectedTransform();
		}

		// -----------------------------------------------------------------
		// The toolbar's controls
		// -----------------------------------------------------------------

		/// <summary>
		/// Makes the toolbar SHOW the state the editor is in: which tool is current,
		/// whether the transform is edited in local space and whether the grid is drawn.
		/// A toolbar that kept its own copy of those would be a second source of truth,
		/// and a key that changed one of them would leave the strip lying about it.
		/// </summary>
		private void SyncToolbarSelection()
		{
			if (toolbar == null)
			{
				return;
			}

			toolbar.SetSelectedIndex(ToolGroupName, ToolbarIndexOfTool(sceneViewPanel.Tool));
			toolbar.SetSelectedIndex(SpaceGroupName, isLocalSpace ? ToolbarIndexOfIcon(EditorIcon.Space) : -1);
			toolbar.SetSelectedIndex(GridGroupName, isGridShown ? ToolbarIndexOfIcon(EditorIcon.Grid) : -1);
		}

		/// <summary>The index of the button that carries a mark, or -1 while none does.</summary>
		private int ToolbarIndexOfIcon(EditorIcon icon)
		{
			for (int buttonIndex = 0; buttonIndex < toolbar!.Buttons.Count; ++buttonIndex)
			{
				if (toolbar.Buttons[buttonIndex].Icon == icon)
				{
					return buttonIndex;
				}
			}
			return -1;
		}

		/// <summary>The toolbar position that draws a tool as the current one.</summary>
		private int ToolbarIndexOfTool(SceneTool tool) => ToolbarIndexOfIcon(ToolIconOf(tool));

		/// <summary>Which mark a tool draws with - the same one the button carries.</summary>
		private static EditorIcon ToolIconOf(SceneTool tool) => tool switch
		{
			SceneTool.Hand => EditorIcon.Hand,
			SceneTool.Rotate => EditorIcon.Rotate,
			SceneTool.Scale => EditorIcon.Scale,
			SceneTool.Rect => EditorIcon.Rect,
			SceneTool.Transform => EditorIcon.Transform,
			_ => EditorIcon.Move,
		};

		/// <summary>Selects the tool the toolbar's mark stands for.</summary>
		private void OnToolSelected(string toolName) => sceneViewPanel.SelectTool(toolName);

		/// <summary>Puts the scene view's own pivot on the selection, so it is what the view turns around.</summary>
		private void OnFrameSelectionClicked() => sceneViewPanel.FrameSelection();

		/// <summary>Switches the transform the toolbar edits between world and local space.</summary>
		private void OnToggleSpaceClicked()
		{
			isLocalSpace = !isLocalSpace;
			sceneViewPanel.IsLocalSpace = isLocalSpace;
			Debug.Log("Editor: the transform is now edited in " + (isLocalSpace ? "the object's own local space." : "world space."));
		}

		/// <summary>Turns the scene view's grid on or off.</summary>
		private void OnToggleGridClicked() => isGridShown = !isGridShown;

		/// <summary>
		/// Steps the hierarchy's layer filter on to the next layer the scene holds: All,
		/// then each layer in turn. It is what the design's "Layers" control does in an
		/// editor whose scene has layers but no layer settings window.
		/// </summary>
		private void OnCycleLayerFilterClicked()
		{
			hierarchyPanel.CycleLayerFilter();
			Debug.Log("Editor: the hierarchy now shows " + hierarchyPanel.DescribeLayerFilter() + ".");
		}

		/// <summary>
		/// The Pause control: it holds a running session and lets a held one run again -
		/// the same two transitions the play button reaches, on the control a person
		/// reaches for when they are already playing.
		/// </summary>
		private void OnPauseRequested()
		{
			if (PlayMode.IsPlaying)
			{
				PlayMode.Pause();
			}
			else if (PlayMode.IsPaused)
			{
				PlayMode.Resume();
			}
			else
			{
				Debug.LogError("PlayMode: Pause() was called while the simulation is stopped; there is nothing to hold.");
			}
		}

		/// <summary>Lets exactly one frame of a paused session through (<see cref="PlayMode.Step" />).</summary>
		private void OnStepRequested() => PlayMode.Step();

		/// <summary>Shows the Scene view in the centre column (the Window menu's row and Ctrl+1).</summary>
		public void ShowSceneView() => SetCenterTab(SceneTabIndex);

		/// <summary>Shows the Game view in the centre column (the Window menu's row and Ctrl+2).</summary>
		public void ShowGameView() => SetCenterTab(CenterTabGame);

		/// <summary>Shows the Scene view in the centre column (the Window menu's own row).</summary>
		private void OnShowSceneTabClicked() => SetCenterTab(SceneTabIndex);

		/// <summary>Shows the Game view in the centre column.</summary>
		private void OnShowGameTabClicked() => SetCenterTab(CenterTabGame);

		/// <summary>
		/// Puts one of the centre column's two views in front. It is the one place the
		/// tab is changed from code, so the Window menu's rows and the keyboard reach the
		/// same state - and it reports which view is shown, because a keyboard shortcut
		/// that switched a view silently would be a view that moved for no visible reason.
		/// </summary>
		private void SetCenterTab(int tabIndex)
		{
			EnsureWindows();
			if (centerWindow == null)
			{
				return;
			}

			centerWindow.ActiveTabIndex = tabIndex;
			Debug.Log("Editor: the centre column now shows the "
				+ (tabIndex == CenterTabGame ? "Game" : "Scene") + " view.");
		}

		// -----------------------------------------------------------------
		// The strips between the columns
		// -----------------------------------------------------------------

		// Where the two draggable strips between the columns were laid out, and how tall
		// the workspace's columns are. They are remembered because the drag is read
		// BEFORE the next layout runs - a strip that moved with the pointer it is being
		// dragged by one frame late is a strip that lags the hand.
		private UiRect leftResizerBounds;
		private UiRect rightResizerBounds;

		/// <summary>
		/// Reads the drag on the strip between two columns. A press that lands on one
		/// starts a drag, and the column keeps the width the strip was at plus however far
		/// the pointer has moved - so the strip stays under the hand rather than jumping.
		///
		/// The drag is the ONE thing in the workspace that changes the layout's own
		/// measurements, so it also puts the DEFAULT arrangement back in charge: a person
		/// who drags a strip is asking for a shape, and a window they dragged earlier
		/// would otherwise keep the old one.
		/// </summary>
		private void UpdateColumnResizers(ImmediateUi ui)
		{
			UiInputState input = ui.FrameInput;

			if (input.WasMouseButtonPressed)
			{
				if (leftResizerBounds.Contains(input.MousePosition))
				{
					draggingResizerSide = -1;
					resizerDragStartX = input.MousePosition.X;
					resizerDragStartWidth = leftColumnWidth;
					hasMovedAWindow = false;
				}
				else if (rightResizerBounds.Contains(input.MousePosition))
				{
					draggingResizerSide = 1;
					resizerDragStartX = input.MousePosition.X;
					resizerDragStartWidth = rightColumnWidth;
					hasMovedAWindow = false;
				}
			}

			if (!input.IsMouseButtonDown)
			{
				draggingResizerSide = 0;
				return;
			}

			if (draggingResizerSide == 0)
			{
				return;
			}

			float delta = input.MousePosition.X - resizerDragStartX;
			if (draggingResizerSide < 0)
			{
				leftColumnWidth = Math.Clamp(resizerDragStartWidth + delta, MinimumColumnWidth, MaximumColumnWidth);
			}
			else
			{
				// The right strip is dragged the OTHER way: pulling it right makes the
				// Inspector narrower, which is what the pointer is doing to the column.
				rightColumnWidth = Math.Clamp(resizerDragStartWidth - delta, MinimumRightColumnWidth, MaximumRightColumnWidth);
			}
		}

		/// <summary>
		/// Draws the two strips: a hairline that lights up under the pointer and while it
		/// is being dragged, which is the whole of what the design draws there.
		/// </summary>
		private void DrawColumnResizers(ImmediateUi ui)
		{
			DrawOneResizer(ui, leftResizerBounds, 21000);
			DrawOneResizer(ui, rightResizerBounds, 21001);
		}

		private void DrawOneResizer(ImmediateUi ui, UiRect bounds, int id)
		{
			if (bounds.Width <= 0.0f || bounds.Height <= 0.0f)
			{
				return;
			}

			// The strip is an ordinary control, so the pointer's hover is the layer's
			// answer rather than a second hit test here; the click itself is ignored
			// because a strip is dragged, not pressed.
			ui.ButtonControl(id, bounds);

			bool isHot = ui.HotId == id || (draggingResizerSide != 0 &&
				((id == 21000 && draggingResizerSide < 0) || (id == 21001 && draggingResizerSide > 0)));
			if (isHot)
			{
				ui.Rectangle(new UiRect(bounds.Left + ((bounds.Width - 2.0f) * 0.5f), bounds.Top, 2.0f, bounds.Height), EditorPalette.SelectionHighlight);
			}
		}

		// -----------------------------------------------------------------
		// The retained-mode dock
		// -----------------------------------------------------------------

		/// <summary>
		/// Keeps the retained-mode dock and its placement in step with the frame. The dock
		/// is drawn by the engine (it is <see cref="UiSystem.EditorCanvas"/>), not by this
		/// overlay, so all this has to do is publish it while it is asked for and keep it
		/// in the corner.
		/// </summary>
		private void UpdateDock(int width, int height)
		{
			if (!isDockShown)
			{
				// A HIDDEN dock is not offered to the engine at all, so the engine is not
				// asked to lay out and draw a canvas nothing is in.
				if (UiSystem.EditorCanvas != null)
				{
					UiSystem.EditorCanvas = null;
				}
				return;
			}

			EnsureDock();

			// The labels say what the next click DOES: a button labelled with the current
			// state would read "playing" beside a click that pauses.
			if (playToggleButton != null)
			{
				playToggleButton.Literal = PlayMode.IsStopped
					? "Play"
					: (PlayMode.IsPaused ? "Resume" : "Pause");
			}

			if (stopPlayButton != null)
			{
				stopPlayButton.Literal = PlayMode.IsActive ? "Stop" : "Stop (nothing playing)";
			}

			if (dockPanel != null)
			{
				dockPanel.Bounds = new UiRect(
					MathF.Max(Margin, width - DockWidth - Margin),
					MathF.Max(Margin, height - ContentBottom - DockHeight - Margin),
					DockWidth,
					DockHeight);
			}
		}

		/// <summary>Turns the retained-mode dock on or off, from the Window menu.</summary>
		private void OnToggleDockClicked() => isDockShown = !isDockShown;

		private void EnsureDock()
		{
			if (dockCanvas != null)
			{
				return;
			}

			dockCanvas = new Canvas(EditorTheme.Current);
			dockPanel = new Panel("Editor Dock")
			{
				// The dock is a fixture of the editor: it may be moved, but hiding it
				// here would leave no way back.
				ShowCloseButton = false,
				CanResize = false,
			};
			dockCanvas.AddChild(dockPanel);

			Toggle dockToggle = new Toggle();
			dockToggle.Literal = "Editor dock";
			dockToggle.IsOn = true;
			dockPanel.AddChild(dockToggle);

			Button saveSceneButton = new Button();
			saveSceneButton.Literal = "Save Scene";
			saveSceneButton.Clicked += OnSaveSceneClicked;
			dockPanel.AddChild(saveSceneButton);

			// THE PLAY CONTROLS: the editor's simulation switch. Play starts a session
			// against the scene being edited, the SAME button pauses it and resumes it,
			// and Stop ends the session and puts the engine clock back the way it was
			// found. The labels follow the state (see UpdateDock), so a person reads what
			// the button will DO next rather than what the session is doing now.
			playToggleButton = new Button();
			playToggleButton.Literal = "Play";
			playToggleButton.Clicked += OnPlayToggleClicked;
			dockPanel.AddChild(playToggleButton);

			stopPlayButton = new Button();
			stopPlayButton.Literal = "Stop";
			stopPlayButton.Clicked += OnStopPlayClicked;
			dockPanel.AddChild(stopPlayButton);

			// Publish it: the engine's UI frame draws it, syncs its fonts and gives
			// it the same input the immediate panels get.
			UiSystem.EditorCanvas = dockCanvas;
		}

		/// <summary>A menu row or a toolbar button asking for what the dock's button asks for.</summary>
		private void OnSaveSceneRequested() => OnSaveSceneClicked(null);

		/// <summary>A toolbar button asking for what the dock's button asks for.</summary>
		private void OnPlayToggleRequested() => OnPlayToggleClicked(null);

		/// <summary>A toolbar button asking for what the dock's button asks for.</summary>
		private void OnStopPlayRequested() => OnStopPlayClicked(null);

		/// <summary>
		/// The dock's Save Scene button and the File menu's row. It goes through the
		/// editor's ONE save, so the button and the keyboard shortcut cannot drift apart -
		/// and so a failure is reported instead of leaving a person believing their work
		/// is on disk.
		/// </summary>
		private void OnSaveSceneClicked(Button? button = null)
		{
			EditorApplication.SaveScene();
		}

		/// <summary>
		/// The Play/Pause button: ONE action for every state, so the same control starts,
		/// holds and resumes a session and a held click cannot reach a state no other
		/// control could. The state machine is <see cref="PlayMode"/>'s, which reports an
		/// action that does not apply instead of changing anything.
		/// </summary>
		private void OnPlayToggleClicked(Button? button = null)
		{
			PlayMode.Toggle();
		}

		/// <summary>Ends the play session and puts the engine clock back as it was found.</summary>
		private void OnStopPlayClicked(Button? button = null)
		{
			PlayMode.Stop();
		}
	}
}
