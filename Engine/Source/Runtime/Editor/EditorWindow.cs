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
	/// THE IN-GAME EDITOR: the views, drawn with the engine's IMMEDIATE-MODE
	/// interface, over a dock of RETAINED-MODE elements.
	///
	/// WHY IMMEDIATE MODE for the views. An editor's views are a FUNCTION of the
	/// current state - the scene right now, the selection right now - and almost
	/// nothing about them survives an event. A retained tree would have to be kept
	/// in step with a scene the game is changing under it; an immediate view cannot
	/// be out of step, because it is rebuilt from the scene every frame.
	///
	/// THE DOCK IS RETAINED MODE. The one part of the editor that does NOT change
	/// with the scene - the dock with its actions - is the panel the engine already
	/// knows how to lay out, hit-test and draw, published through
	/// <see cref="UiSystem.EditorCanvas"/>. That is deliberate: it exercises the
	/// retained-mode Panel on real editor content, and it keeps the two interface
	/// paradigms meeting in one frame exactly as the engine documents.
	///
	/// THE PANELS IT HOSTS: Hierarchy, Project (with its asset browser), Inspector,
	/// Scene view and Game view. This class owns the LAYOUT and the SELECTION; what
	/// each view shows is the view's own business.
	///
	/// WHERE IT DRAWS. It is an OVERLAY of the engine's UI frame
	/// (<c>UiSystem.ImmediateOverlay</c>): its quads go into the same draw list as
	/// the game's interface, after it, so the editor is on top of the interface the
	/// game drew in the same frame.
	///
	/// WHO TURNS IT ON. The RUN does: <c>--editor</c> (or <c>"editor": true</c> in
	/// launch.json) makes <see cref="Application.IsEditorEnabled"/> true, and a game
	/// that reads it asks <see cref="EditorApplication"/> to start. Nothing here
	/// decides that.
	///
	/// Nothing throws and nothing is allocated per frame beyond the object list the
	/// hierarchy view reuses.
	/// </summary>
	public sealed class EditorWindow
	{
		// The editor is a left column (Hierarchy over Project) and, beside it, the
		// Scene and Game views over the Inspector.
		private const float Margin = 16.0f;
		private const float ColumnWidth = 320.0f;
		private const float PanelGap = 8.0f;

		// Below this a panel would be narrower than its own field names, so the
		// right column is not drawn at all rather than drawn unreadably.
		private const float MinimumRightWidth = 220.0f;

		// The dock the retained-mode Panel draws, in the bottom-right corner.
		private const float DockWidth = 280.0f;
		private const float DockHeight = 150.0f;

		private readonly HierarchyPanel hierarchyPanel = new HierarchyPanel();
		private readonly InspectorPanel inspectorPanel = new InspectorPanel();
		private readonly ProjectPanel projectPanel = new ProjectPanel();
		private readonly SceneViewPanel sceneViewPanel = new SceneViewPanel();
		private readonly GameViewPanel gameViewPanel = new GameViewPanel();

		private Canvas? dockCanvas;
		private Panel? dockPanel;
		private Button? playToggleButton;
		private Button? stopPlayButton;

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
		/// </summary>
		public void Draw(ImmediateUi ui, Font? font, int width, int height)
		{
			if (ui == null || !ui.IsFrameOpen || !IsVisible || width <= 0 || height <= 0)
			{
				return;
			}

			// ONE capture, shared by the hierarchy and the inspector: both views then
			// describe the same scene state for the whole frame, and the scene is
			// walked once.
			SceneRecord scene = SceneSerializer.CaptureScene();

			float columnHeight = height - (Margin * 2.0f);
			float hierarchyHeight = (columnHeight - PanelGap) * 0.45f;
			float projectTop = Margin + hierarchyHeight + PanelGap;
			float projectHeight = columnHeight - hierarchyHeight - PanelGap;

			hierarchyPanel.Draw(ui, font, new UiRect(Margin, Margin, ColumnWidth, hierarchyHeight), scene);

			if (!hasAutoSelected && AutoSelectFirstObject && hierarchyPanel.ObjectCount > 0)
			{
				// The tree the hierarchy just built is where this comes from, so the
				// editor selects an object the scene really has - and the inspector
				// below draws its fields in this same frame.
				hasAutoSelected = true;
				hierarchyPanel.SelectedGameObjectHandle = hierarchyPanel.GetFirstGameObjectHandle();
			}

			projectPanel.Draw(ui, font, new UiRect(Margin, projectTop, ColumnWidth, projectHeight));

			float rightLeft = Margin + ColumnWidth + PanelGap;
			float rightWidth = width - rightLeft - Margin;
			if (rightWidth >= MinimumRightWidth)
			{
				float inspectorHeight = columnHeight * 0.4f;
				float viewsHeight = columnHeight - inspectorHeight - PanelGap;
				float halfViewsWidth = (rightWidth - PanelGap) * 0.5f;

				// EACH VIEW LOOKS THROUGH ITS OWN CAMERA, resolved before it draws
				// so the line under the picture names the camera that frame: the
				// Scene view's own when a host gave it one, the frame's otherwise.
				sceneViewPanel.ResolveViewCamera();
				gameViewPanel.ResolveViewCamera();

				// WHAT THE SELECTION IS, so the transform toolbar edits something.
				// Resolved through the engine's public handle accessor: the editor is
				// a separate assembly and never sees the engine's internals.
				GameObject? selectedObject = GameObject.FromHandle(SelectedGameObjectHandle);
				sceneViewPanel.SelectedTransform =
					(selectedObject != null && selectedObject.HasValidTransform) ? selectedObject.Transform : null;

				// NAVIGATION ONLY WRITES A CAMERA THE VIEW OWNS. Without one - an
				// in-game editor, looking through the game's camera - a drag would
				// move the game's own view, so the view stops navigating instead.
				sceneViewPanel.IsNavigationEnabled = sceneViewPanel.HasEditorCamera;

				sceneViewPanel.Draw(ui, font, new UiRect(rightLeft, Margin, halfViewsWidth, viewsHeight));
				gameViewPanel.Draw(ui, font, new UiRect(rightLeft + halfViewsWidth + PanelGap, Margin, rightWidth - halfViewsWidth - PanelGap, viewsHeight));

				// Read AFTER the hierarchy drew: the selection this frame is the one
				// the click in that call just made.
				inspectorPanel.Draw(ui, font, new UiRect(rightLeft, Margin + viewsHeight + PanelGap, rightWidth, inspectorHeight), scene, SelectedGameObjectHandle);
			}

			UpdateDock(width, height);
		}

		/// <summary>
		/// Keeps the retained-mode dock and its placement in step with the frame.
		/// The dock is drawn by the engine (it is <see cref="UiSystem.EditorCanvas"/>),
		/// not by this overlay, so all this has to do is create it once and keep it
		/// in the corner.
		/// </summary>
		private void UpdateDock(int width, int height)
		{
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
					MathF.Max(Margin, height - DockHeight - Margin),
					DockWidth,
					DockHeight);
			}
		}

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

		/// <summary>
		/// The dock's Save Scene button. It goes through the editor's ONE save, so the
		/// button and the keyboard shortcut cannot drift apart - and so a failure is
		/// reported instead of leaving a person believing their work is on disk.
		/// </summary>
		private void OnSaveSceneClicked(Button button)
		{
			EditorApplication.SaveScene();
		}

		private void OnSaveProjectClicked(Button button)
		{
			EditorProject.SaveProject(out string _);
		}

		/// <summary>
		/// The Play/Pause button: ONE action for every state, so the same control starts,
		/// holds and resumes a session and a held click cannot reach a state no other
		/// control could. The state machine is <see cref="PlayMode"/>'s, which reports an
		/// action that does not apply instead of changing anything.
		/// </summary>
		private void OnPlayToggleClicked(Button button)
		{
			PlayMode.Toggle();
		}

		/// <summary>Ends the play session and puts the engine clock back as it was found.</summary>
		private void OnStopPlayClicked(Button button)
		{
			PlayMode.Stop();
		}
	}
}
