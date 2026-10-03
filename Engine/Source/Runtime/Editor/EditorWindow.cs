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
	/// WHO TURNS IT ON. The RUN does: <c>--editor-host</c> makes VspEditor.dll the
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
		private const float ColumnWidth = 285.0f;
		private const float RightColumnWidth = 320.0f;
		private const float PanelGap = EditorPalette.PanelGap;

		// Below these a column would be narrower than its own content, so the layout
		// falls back rather than drawing something unreadable.
		private const float MinimumCenterWidth = 180.0f;
		private const float MinimumRightWidth = 200.0f;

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
		private EditorWindowPanel? sceneViewWindow;
		private EditorWindowPanel? gameViewWindow;
		private EditorWindowPanel? inspectorWindow;

		private bool hasPlacedWindows;
		private bool hasMovedAWindow;

		// The chrome across the top of the frame: the menu bar of what a person can ASK
		// FOR, and the toolbar of the controls they reach for constantly.
		private MenuBar? menuBar;
		private Toolbar? toolbar;
		private bool isGridShown = true;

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

		/// <summary>Windows the editor hosts.</summary>
		public int WindowCount =>
			(hierarchyWindow != null ? 1 : 0) + (projectWindow != null ? 1 : 0) +
			(sceneViewWindow != null ? 1 : 0) + (gameViewWindow != null ? 1 : 0) +
			(inspectorWindow != null ? 1 : 0);

		/// <summary>Fields the inspector drew last frame.</summary>
		public int InspectorFieldCount => inspectorPanel.FieldCount;

		/// <summary>Rows the project view drew last frame.</summary>
		public int ProjectItemCount => projectPanel.ItemCount;

		/// <summary>Assets the asset browser found.</summary>
		public int ProjectAssetCount => projectPanel.AssetCount;

		/// <summary>Whether the Scene view drew a frame (for a host that reports).</summary>
		public bool HasDrawnSceneView => sceneViewPanel.DrawnFrameCount > 0;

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

		/// <summary>Whether the Game view drew a frame (for a host that reports).</summary>
		public bool HasDrawnGameView => gameViewPanel.DrawnFrameCount > 0;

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

			SceneRecord scene = SceneSerializer.CaptureScene();

			// THE BACKDROP: what is behind a gap between two panels, and what a panel that
			// does not cover its window shows through.
			ui.Rectangle(new UiRect(0.0f, 0.0f, width, height), EditorPalette.WindowBackground);

			EnsureChrome();
			menuBar!.RightText = DescribeProject();
			float chromeHeight = menuBar.Draw(ui, font, new UiRect(0.0f, 0.0f, width, EditorPalette.MenuBarHeight));
			toolbar!.Draw(ui, font, new UiRect(0.0f, chromeHeight, width, EditorPalette.ToolbarHeight), ToolbarButtonIdBase);

			EnsureWindows();
			LayoutWindows(width, height);

			EditorWindowPanel hierarchyWindow = this.hierarchyWindow!;
			EditorWindowPanel projectWindow = this.projectWindow!;
			EditorWindowPanel sceneViewWindow = this.sceneViewWindow!;
			EditorWindowPanel gameViewWindow = this.gameViewWindow!;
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

			UiRect sceneViewContent = sceneViewWindow.Draw(ui, font, WellWindowIdBase + (WellWindowIdStride * 2), WindowPadding);
			ReportWindowMove(sceneViewWindow);
			if (HasContentArea(sceneViewContent))
			{
				// THE VIEW DRAWS ITSELF, chrome and report rows included (see
				// ViewportPanel): the grid goes over the PICTURE, which is the rectangle the
				// view just laid out, so what a person sees has the design's grid over it
				// without a second toolbar above it.
				sceneViewPanel.Draw(ui, font, sceneViewContent);
				DrawGridOverlay(ui, sceneViewPanel.LastViewportBounds);
			}

			UiRect gameViewContent = gameViewWindow.Draw(ui, font, WellWindowIdBase + (WellWindowIdStride * 3), WindowPadding);
			ReportWindowMove(gameViewWindow);
			if (HasContentArea(gameViewContent))
			{
				gameViewPanel.Draw(ui, font, gameViewContent);
			}

			// Read AFTER the hierarchy drew: the selection this frame is the one the
			// click in that call just made.
			UiRect inspectorContent = inspectorWindow.Draw(ui, font, WellWindowIdBase + (WellWindowIdStride * 4), WindowPadding);
			ReportWindowMove(inspectorWindow);
			if (HasContentArea(inspectorContent))
			{
				inspectorPanel.Draw(ui, font, inspectorContent, scene, SelectedGameObjectHandle);
			}

			DrawStatusBar(ui, font, width, height);
			UpdateDock(width, height);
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
			EditorWindowPanel sceneViewWindow = this.sceneViewWindow!;
			EditorWindowPanel gameViewWindow = this.gameViewWindow!;
			EditorWindowPanel inspectorWindow = this.inspectorWindow!;

			float top = ContentTop + Margin;
			float columnHeight = height - top - ContentBottom - Margin;
			if (columnHeight < 1.0f)
			{
				columnHeight = 1.0f;
			}

			float leftLeft = Margin;
			float leftWidth = MathF.Min(ColumnWidth, width * 0.42f);
			float rightWidth = MathF.Min(RightColumnWidth, width * 0.42f);
			float rightLeft = width - Margin - rightWidth;
			float centerLeft = leftLeft + leftWidth + PanelGap;
			float centerWidth = rightLeft - PanelGap - centerLeft;

			float hierarchyHeight = columnHeight * 0.42f;
			float projectTop = top + hierarchyHeight + PanelGap;
			float projectHeight = columnHeight - hierarchyHeight - PanelGap;

			if (!hasPlacedWindows || !hasMovedAWindow)
			{
				// The Project view needs room for its whole report - the folder rows and the
				// tiles under them. The split gives it that when the target can afford it and
				// the Hierarchy the rest; the views themselves say how many rows they drew
				// (Editor: hierarchy ... project N item(s)), so a target too small to show
				// them all says so rather than hiding it.
				float availableColumnHeight = columnHeight - PanelGap;
				float reservedProjectHeight = MathF.Min(ProjectReportHeight, MathF.Max(0.0f, availableColumnHeight - HierarchyMinimumHeight));
				if (reservedProjectHeight > projectHeight)
				{
					// The room comes OFF THE HIERARCHY, which is the panel above it and
					// the only one that can give any up without leaving the column.
					hierarchyHeight -= (reservedProjectHeight - projectHeight);
					projectHeight = reservedProjectHeight;
					projectTop = top + hierarchyHeight + PanelGap;
				}

				hierarchyWindow.Bounds = new UiRect(leftLeft, top, leftWidth, hierarchyHeight);
				projectWindow.Bounds = new UiRect(leftLeft, projectTop, leftWidth, projectHeight);

				if (centerWidth >= MinimumCenterWidth && rightWidth >= MinimumRightWidth)
				{
					// THREE COLUMNS: the views in the middle, the inspector down the right. The
					// split favours neither: each view reserves a title, a toolbar and two report
					// rows of its own, so an uneven split would leave the shorter one a strip.
					float sceneHeight = columnHeight * 0.55f;
					sceneViewWindow.Bounds = new UiRect(centerLeft, top, centerWidth, sceneHeight);
					gameViewWindow.Bounds = new UiRect(centerLeft, top + sceneHeight + PanelGap, centerWidth, columnHeight - sceneHeight - PanelGap);
					inspectorWindow.Bounds = new UiRect(rightLeft, top, rightWidth, columnHeight);
				}
				else if (centerWidth >= MinimumCenterWidth)
				{
					// TWO COLUMNS: the views take the middle and the inspector goes under
					// them, which is what a target too narrow for three can still show.
					float sceneHeight = columnHeight * 0.5f;
					sceneViewWindow.Bounds = new UiRect(centerLeft, top, centerWidth, sceneHeight);
					gameViewWindow.Bounds = new UiRect(centerLeft, top + sceneHeight + PanelGap, centerWidth, columnHeight - sceneHeight - PanelGap);
					inspectorWindow.Bounds = new UiRect(leftLeft, projectTop + projectHeight + PanelGap, leftWidth, HierarchyMinimumHeight);
				}
				else
				{
					// ONE COLUMN: the views are stacked under the left column, so every view
					// keeps a usable width.
					float stackTop = projectTop + projectHeight + PanelGap;
					float stackHeight = MathF.Max(60.0f, columnHeight * 0.3f);
					sceneViewWindow.Bounds = new UiRect(leftLeft, stackTop, leftWidth, stackHeight);
					gameViewWindow.Bounds = new UiRect(leftLeft, stackTop, leftWidth, stackHeight);
					inspectorWindow.Bounds = new UiRect(leftLeft, stackTop, leftWidth, stackHeight);
				}

				hasPlacedWindows = true;
			}

			// KEEP EVERY WINDOW ON SCREEN: a window dragged past the edge of a target
			// that then shrank would be unreachable, with no way to drag it back.
			hierarchyWindow.ClampToViewport(width, height, Margin);
			projectWindow.ClampToViewport(width, height, Margin);
			sceneViewWindow.ClampToViewport(width, height, Margin);
			gameViewWindow.ClampToViewport(width, height, Margin);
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
			fileMenu.Items.Add(new MenuBar.MenuItem("Save Project", OnSaveProjectRequested));
			fileMenu.Items.Add(new MenuBar.MenuItem("", NoAction));

			// EDIT: what a person does to the SELECTION. Every row is the SAME one step the
			// transform toolbar makes, so the menu is a second way to reach it rather than a
			// second implementation of it.
			MenuBar.Menu editMenu = menuBar.AddMenu("Edit");
			editMenu.Items.Add(new MenuBar.MenuItem("Move the selection", () => TransformSelectionToolbar("position")));
			editMenu.Items.Add(new MenuBar.MenuItem("Turn the selection", () => TransformSelectionToolbar("rotation")));
			editMenu.Items.Add(new MenuBar.MenuItem("Scale the selection", () => TransformSelectionToolbar("scale")));

			// ASSETS: what a person does to the PROJECT'S CONTENT.
			MenuBar.Menu assetsMenu = menuBar.AddMenu("Assets");
			assetsMenu.Items.Add(new MenuBar.MenuItem("Create an asset", () => projectPanel.CreateSelectedType()));
			assetsMenu.Items.Add(new MenuBar.MenuItem("Delete the selected asset", () => projectPanel.DeleteSelected()));
			assetsMenu.Items.Add(new MenuBar.MenuItem("Refresh", () => projectPanel.RequestRefresh()));

			// GAMEOBJECT: the scene. The editor reaches the scene through the engine's
			// public API, so what it may do here is what that API offers.
			MenuBar.Menu gameObjectMenu = menuBar.AddMenu("GameObject");
			gameObjectMenu.Items.Add(new MenuBar.MenuItem("Select the first object", OnSelectFirstObjectClicked));
			gameObjectMenu.Items.Add(new MenuBar.MenuItem("Objects are created by the game's own code", NoAction));

			// COMPONENT: what an object is made of. Creating one belongs to the game that
			// owns the object model, so this menu reports rather than pretends.
			MenuBar.Menu componentMenu = menuBar.AddMenu("Component");
			componentMenu.Items.Add(new MenuBar.MenuItem("Components are created by the game's own code", NoAction));

			// WINDOW: the editor's own parts, which is what makes closing one safe.
			MenuBar.Menu windowMenu = menuBar.AddMenu("Window");
			windowMenu.Items.Add(new MenuBar.MenuItem("Show every window", OnShowEveryWindowClicked));
			windowMenu.Items.Add(new MenuBar.MenuItem("Reset the layout", OnResetLayoutClicked));
			windowMenu.Items.Add(new MenuBar.MenuItem("Grid", () => isGridShown = !isGridShown));
			windowMenu.Items.Add(new MenuBar.MenuItem("Editor dock", OnToggleDockClicked));

			// HELP: what the editor is and what it is doing.
			MenuBar.Menu helpMenu = menuBar.AddMenu("Help");
			helpMenu.Items.Add(new MenuBar.MenuItem("VspEditor: the engine's own editor", NoAction));
			helpMenu.Items.Add(new MenuBar.MenuItem("Save Scene (F2), Play/Pause (F5), Stop (F6)", NoAction));

			toolbar = new Toolbar();

			// THE TOOLS at the left: the transform channel, which is ONE choice out of
			// three, and the grid.
			toolbar.AddButton("Move", () => SetTransformChannel("position"), "channel", ToolbarSection.Left);
			toolbar.AddButton("Rotate", () => SetTransformChannel("rotation"), "channel", ToolbarSection.Left);
			toolbar.AddButton("Scale", () => SetTransformChannel("scale"), "channel", ToolbarSection.Left);
			toolbar.AddButton("Grid", () => isGridShown = !isGridShown, "", ToolbarSection.Left);

			// THE PLAY CONTROLS in the middle: they are buttons rather than a group, each
			// one an ACTION, and the state they change is PlayMode's own. PLAY is the one
			// control that starts something, which is why it carries its own colour.
			Toolbar.ToolbarButton playButton = toolbar.AddButton("Play", OnPlayToggleRequested, "play", ToolbarSection.Center);
			playButton.LabelColor = EditorPalette.PlayGreen;
			toolbar.AddButton("Pause", OnPlayToggleRequested, "play", ToolbarSection.Center);
			toolbar.AddButton("Stop", OnStopPlayRequested, "play", ToolbarSection.Center);

			// THE VIEW CONTROLS at the right.
			toolbar.AddButton("Windows", OnShowEveryWindowClicked, "", ToolbarSection.Right);
			toolbar.AddButton("Refresh Assets", () => projectPanel.RequestRefresh(), "", ToolbarSection.Right);
		}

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
		/// The strip along the bottom: what the run is doing, what the project holds and
		/// which object is selected. Every item is read from the thing that owns it - the
		/// play state from <see cref="PlayMode"/>, the counts from the panels that drew
		/// them - so the status bar cannot say something the editor is not doing.
		/// </summary>
		private void DrawStatusBar(ImmediateUi ui, Font? font, int width, int height)
		{
			UiRect barBounds = new UiRect(0.0f, height - EditorPalette.StatusBarHeight, width, EditorPalette.StatusBarHeight);
			ui.Rectangle(barBounds, EditorPalette.HeaderBackground);
			ui.Rectangle(new UiRect(barBounds.Left, barBounds.Top, barBounds.Width, ui.Theme.LineThickness), EditorPalette.Border);

			float itemLeft = barBounds.Left + 8.0f;

			// The PLAY STATE, with a dot whose colour says it: green while a session runs,
			// grey while none does.
			Color stateColor = PlayMode.IsActive ? EditorPalette.PlayGreen : EditorPalette.TextFaint;
			EditorDraw.Icon(ui, itemLeft, barBounds.Top + ((barBounds.Height - EditorPalette.IconSize) * 0.5f), EditorPalette.IconSize, stateColor);
			itemLeft += EditorPalette.IconSize + 6.0f;

			itemLeft = DrawStatusItem(ui, font, barBounds, itemLeft, PlayMode.State.ToString());
			itemLeft = DrawStatusItem(ui, font, barBounds, itemLeft, "Assets: " + projectPanel.AssetCount);
			itemLeft = DrawStatusItem(ui, font, barBounds, itemLeft, "Scene: " + hierarchyPanel.ObjectCount + " object(s)");

			string rightText = "VspEditor" + (VspProject.Current.IsValid ? " - " + VspProject.Current.ProjectName + " v" + VspProject.Current.ProjectVersion : string.Empty);
			float rightWidth = EditorDraw.MeasureText(font, rightText);
			if (itemLeft + 12.0f < barBounds.Right - rightWidth)
			{
				EditorDraw.Text(ui, font, new UiRect(barBounds.Right - rightWidth - 8.0f, barBounds.Top, rightWidth, barBounds.Height),
					rightText, EditorPalette.TextFaint);
			}

			// The bar is a READOUT: nothing on it is a control, because every item is a fact
			// read from the thing that owns it rather than a setting somebody could change.
		}

		/// <summary>Selects the first object the tree drew, so the inspector opens on one.</summary>
		private void OnSelectFirstObjectClicked()
		{
			hierarchyPanel.SelectedGameObjectHandle = hierarchyPanel.GetFirstGameObjectHandle();
		}

		/// <summary>One item of the status bar, and where the next one starts.</summary>
		private static float DrawStatusItem(ImmediateUi ui, Font? font, UiRect barBounds, float left, string text)
		{
			float textWidth = EditorDraw.MeasureText(font, text);
			EditorDraw.Text(ui, font, new UiRect(left, barBounds.Top, textWidth, barBounds.Height), text, EditorPalette.TextDim);
			return left + textWidth + 16.0f;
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

			hierarchyWindow = new EditorWindowPanel("Hierarchy", default) { MinimumWidth = 180.0f, MinimumHeight = 120.0f };
			projectWindow = new EditorWindowPanel("Project", default) { MinimumWidth = 180.0f, MinimumHeight = 90.0f };
			sceneViewWindow = new EditorWindowPanel("Scene", default) { MinimumWidth = 200.0f, MinimumHeight = 140.0f };
			gameViewWindow = new EditorWindowPanel("Game", default) { MinimumWidth = 200.0f, MinimumHeight = 140.0f };
			inspectorWindow = new EditorWindowPanel("Inspector", default) { MinimumWidth = 200.0f, MinimumHeight = 120.0f };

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
			if (sceneViewWindow != null) { sceneViewWindow.IsVisible = true; }
			if (gameViewWindow != null) { gameViewWindow.IsVisible = true; }
			if (inspectorWindow != null) { inspectorWindow.IsVisible = true; }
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

			dockCanvas = new Canvas(UiTheme.CreateDefault());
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

			Button saveProjectButton = new Button();
			saveProjectButton.Literal = "Save Project";
			saveProjectButton.Clicked += OnSaveProjectClicked;
			dockPanel.AddChild(saveProjectButton);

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

		/// <summary>A menu row asking for what the dock's button asks for.</summary>
		private void OnSaveProjectRequested() => OnSaveProjectClicked(null);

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

		private void OnSaveProjectClicked(Button? button = null)
		{
			EditorProject.SaveProject(out string _);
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
