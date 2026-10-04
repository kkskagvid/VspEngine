using System;
using System.Globalization;
using System.Numerics;

using VspEngine;
using VspEngine.Rendering;
using VspEngine.UI;
using VspEngine.UI.IMGUI;

namespace VspEditor.Viewports
{
	/// <summary>
	/// WHICH TOOL THE SCENE VIEW IS ARMED WITH: the design's six, each of which says
	/// what a step of the transform edits.
	///
	/// WHAT EACH ONE MEANS HERE, honestly: HAND left-drags the view instead of turning
	/// it, MOVE / ROTATE / SCALE choose the transform channel of that name, RECT edits
	/// the position - the engine's objects have one transform and no rectangle, and
	/// where an object sits is the part of a rectangle a transform carries - and
	/// TRANSFORM is the universal tool: it leaves the channel where the person last put
	/// it, which is what a tool that edits all three at once can mean in a toolbar that
	/// already shows all three.
	/// </summary>
	internal enum SceneTool
	{
		Hand,
		Move,
		Rotate,
		Scale,
		Rect,
		Transform,
	}

	/// <summary>
	/// THE SCENE VIEW: the editor's own look at the scene the game is running.
	///
	/// ITS CAMERA IS ITS OWN. A host gives the view an editor camera through
	/// <see cref="ViewportPanel.ViewCamera"/> - a camera the editor owns, moves and
	/// looks through, which is what makes this view independent of the Game view. A
	/// view with no editor camera yet reports the frame's camera and says so,
	/// rather than pretending to look through something it does not have.
	///
	/// The camera is NOT created here on purpose: a camera is a game object in the
	/// scene the game is playing, and an editor that quietly added one to the
	/// user's scene (and left it there) would be a worse neighbour than one that
	/// says what it is missing.
	///
	/// TWO THINGS THIS VIEW ADDS TO THE SHARED VIEWPORT: NAVIGATION and the
	/// TRANSFORM TOOLBAR, both of them in the picture area.
	///
	///   * NAVIGATION is <see cref="SceneNavigation"/>: a left-drag orbits, a
	///     middle- or right-drag pans, the wheel dollies, and the only object any of
	///     it changes is the view's OWN camera. It runs BEFORE the picture is drawn,
	///     so a drag and the frame it changed are the same frame.
	///   * THE TOOLBAR is <see cref="TransformToolbar"/>: the selected object's
	///     Position, Rotation and Scale, drawn as the top strip of the picture and
	///     edited through the transform the host handed the view. The toolbar is the
	///     one part of this view that WRITES to the scene, and it writes only the
	///     field a person edited.
	/// </summary>
	internal sealed class SceneViewPanel : ViewportPanel
	{
		private const int LeftMouseButton = 0;
		private const int RightMouseButton = 1;
		private const int MiddleMouseButton = 2;

		/// <summary>What a drag in the picture is doing.</summary>
		private enum NavigationMode
		{
			None,
			Orbit,
			Pan,
		}

		private readonly SceneNavigation navigation = new SceneNavigation();
		private readonly TransformToolbar toolbar = new TransformToolbar();
		private readonly TransformTarget toolbarTarget = new TransformTarget(null);

		private NavigationMode navigationMode;
		private Vector2 navigationPointer;

		// The view's own chrome: the tool row above the transform row, the 2D state, and
		// the pose the view was in before 2D replaced it.
		private const float ViewToolbarHeight = 26.0f;
		private bool isTwoDimensional;
		private float savedYawDegrees;
		private float savedPitchDegrees;

		/// <summary>Which tool a step edits with - the toolbar's own state (see <see cref="SceneTool" />).</summary>
		public SceneTool Tool { get; private set; } = SceneTool.Move;

		/// <summary>True while the view looks straight down -Z, which is what 2D means here.</summary>
		public bool IsTwoDimensional => isTwoDimensional;

		/// <summary>True while the transform is edited in the object's own local space.</summary>
		public bool IsLocalSpace { get; set; }

		public SceneViewPanel()
			: base("Scene")
		{
		}

		/// <summary>The cameras the scene held when this view last drew.</summary>
		public int CameraCount { get; private set; }

		/// <summary>True when the view is looking through a camera the editor was given.</summary>
		public bool HasEditorCamera => ViewCamera != null && ViewCamera.IsValid;

		/// <summary>
		/// The orbit the view navigates with. A host may reset it (to frame a
		/// selection, or to put the view back where it started); the view keeps it
		/// between frames, because immediate mode keeps nothing on its own.
		/// </summary>
		public SceneNavigation Navigation => navigation;

		/// <summary>The transform toolbar this view draws.</summary>
		public TransformToolbar Toolbar => toolbar;

		/// <summary>
		/// The transform the toolbar edits: the selected object's, handed in by the
		/// host. Null means NOTHING IS SELECTED, which is what draws the toolbar
		/// disabled with its reason.
		///
		/// It is a Transform rather than a handle because a handle means nothing to
		/// the renderer's managed API - the engine's GameObject reaches its transform
		/// through <c>GameObject.Transform</c> and exposes no public way to wrap a
		/// handle the editor already has - so the host, which owns the selection, is
		/// the one that resolves it.
		/// </summary>
		public Transform? SelectedTransform { get; set; }

		/// <summary>
		/// WHAT THE SELECTION IS MADE OF, as the scene was captured this frame - the
		/// record the outline is drawn from. Null draws no outline, which is what "nothing
		/// is selected" looks like.
		///
		/// The record is the host's, not this view's: the editor already captured the
		/// scene to draw the hierarchy and the inspector, and a view that captured its own
		/// would be a second reading of a scene that can change under it.
		/// </summary>
		public SceneObjectRecord? SelectedRecord { get; set; }

		/// <summary>
		/// False stops this view reacting to the pointer. It is the escape hatch for
		/// a host that wants the Scene view to look through a camera it does not want
		/// moved - the frame's own, for instance.
		/// </summary>
		public bool IsNavigationEnabled { get; set; } = true;

		/// <summary>
		/// The camera to look through: the editor's when it has one, the frame's
		/// otherwise, so the view always says which camera it is using.
		/// </summary>
		public Camera? ResolveViewCamera()
		{
			if (ViewCamera == null || !ViewCamera.IsValid)
			{
				ViewCamera = Camera.GetMainCamera();
			}
			return ViewCamera;
		}

		/// <summary>
		/// Draws the view: the base's chrome and picture, the navigation the pointer
		/// performs over it, and the transform toolbar on top of it.
		///
		/// WHY THIS SHADOWS INSTEAD OF OVERRIDES. ViewportPanel.Draw is not virtual,
		/// so a view that has chrome of its own - this one's toolbar - and that has to
		/// run navigation BEFORE the picture is drawn cannot override it. This method
		/// is what a caller holding a SceneViewPanel gets (which is what the editor
		/// holds); a caller holding a ViewportPanel gets the base. Making the base's
		/// Draw virtual, and this an override of it, is the one change that would
		/// remove the shadowing.
		/// </summary>
		public new void Draw(ImmediateUi ui, Font? font, UiRect bounds)
		{
			if (ui == null || !ui.IsFrameOpen || bounds.Width <= 0.0f || bounds.Height <= 0.0f)
			{
				return;
			}

			// The picture area the base draws into: its content less the two report
			// rows ViewportPanel puts under the picture. The view's own tool row and the
			// transform row are the top strips of it, and the pointer navigates what is
			// left - so the picture is never drawn under a control.
			UiRect contentBounds = GetContentBounds(bounds);
			float pictureHeight = MathF.Max(0.0f, contentBounds.Height - (RowHeight * 2.0f));
			float viewToolbarHeight = MathF.Min(ViewToolbarHeight, pictureHeight);
			float toolbarHeight = MathF.Min(TransformToolbar.ToolbarHeight, MathF.Max(0.0f, pictureHeight - viewToolbarHeight));
			UiRect viewToolbarBounds = new UiRect(contentBounds.Left, contentBounds.Top, contentBounds.Width, viewToolbarHeight);
			UiRect toolbarBounds = new UiRect(contentBounds.Left, contentBounds.Top + viewToolbarHeight, contentBounds.Width, toolbarHeight);
			UiRect navigationBounds = ComputePictureBounds(contentBounds);

			// Navigation first: the camera moves, then the frame draws the picture
			// through it, so a drag is visible in the frame that made it.
			UpdateNavigation(navigationBounds);

			base.Draw(ui, font, bounds);

			if (viewToolbarHeight > 0.0f)
			{
				DrawViewToolbar(ui, font, viewToolbarBounds);
			}

			if (toolbarHeight > 0.0f)
			{
				// The host hands in a transform; the toolbar is drawn OVER the picture,
				// which is where an editor's transform tools belong.
				toolbarTarget.SetTransform(SelectedTransform);
				toolbarTarget.IsLocalSpace = IsLocalSpace;
				ITransformTarget? target = SelectedTransform == null ? null : toolbarTarget;
				toolbar.Draw(ui, font, toolbarBounds, target);

				// THE KEYBOARD REACHES THE SAME EDIT RULE the fields apply, so a key
				// cannot write a value a field could not.
				ApplyKeyboardStep(target);
			}

			// THE THINGS DRAWN OVER THE PICTURE, in the order the design stacks them: the
			// outline around what is selected, the gizmo that says which way the view is
			// facing, and the readout line in the corner.
			DrawSelectionOutline(ui);
			DrawAxisGizmo(ui, font);
			DrawViewHud(ui, font);
		}

		/// <summary>
		/// The picture area this view draws into: the content less the two report rows,
		/// less the view's own tool row and the transform row. The BASE class asks this
		/// too - when the centre column shows the Game tab, this view is laid out but not
		/// drawn, and the rectangle published then is the one the host renders into.
		/// </summary>
		protected override UiRect ComputePictureBounds(UiRect contentBounds)
		{
			float pictureHeight = MathF.Max(0.0f, contentBounds.Height - (RowHeight * 2.0f));
			float viewToolbarHeight = MathF.Min(ViewToolbarHeight, pictureHeight);
			float toolbarHeight = MathF.Min(TransformToolbar.ToolbarHeight, MathF.Max(0.0f, pictureHeight - viewToolbarHeight));
			return new UiRect(
				contentBounds.Left,
				contentBounds.Top + viewToolbarHeight + toolbarHeight,
				contentBounds.Width,
				MathF.Max(0.0f, pictureHeight - viewToolbarHeight - toolbarHeight));
		}

		/// <summary>
		/// The strip above the picture: the design's view toolbar. It carries the tools
		/// that matter TO THIS VIEW - the transform tools, which are the toolbar's own
		/// state - the 2D switch and the size of the picture. Every one of them is a
		/// control with a real effect: a mark selects the tool, 2D puts the view straight
		/// on, and the size is what the host renders into.
		/// </summary>
		private void DrawViewToolbar(ImmediateUi ui, Font? font, UiRect bounds)
		{
			ui.Rectangle(bounds, EditorPalette.HeaderBackground);
			ui.Rectangle(new UiRect(bounds.Left, bounds.Bottom - ui.Theme.LineThickness, bounds.Width, ui.Theme.LineThickness), EditorPalette.Border);

			float markTop = bounds.Top + ((bounds.Height - 22.0f) * 0.5f);
			float markLeft = bounds.Left + 5.0f;
			SceneTool[] tools = { SceneTool.Hand, SceneTool.Move, SceneTool.Rotate, SceneTool.Scale };
			EditorIcon[] marks = { EditorIcon.Hand, EditorIcon.Move, EditorIcon.Rotate, EditorIcon.Scale };

			for (int toolIndex = 0; toolIndex < tools.Length; ++toolIndex)
			{
				UiRect markBounds = new UiRect(markLeft, markTop, 28.0f, 22.0f);
				int id = ViewToolButtonIdBase + toolIndex;
				bool wasClicked = ui.ButtonControl(id, markBounds);
				if (Tool == tools[toolIndex])
				{
					ui.Rectangle(markBounds, EditorPalette.Selection);
				}
				else if (ui.HotId == id)
				{
					ui.Rectangle(markBounds, EditorPalette.Hover);
				}

				EditorDraw.Icon(
					ui,
					marks[toolIndex],
					new UiRect(markBounds.Left + ((markBounds.Width - EditorPalette.ToolIconSize) * 0.5f), markBounds.Top + ((markBounds.Height - EditorPalette.ToolIconSize) * 0.5f), EditorPalette.ToolIconSize, EditorPalette.ToolIconSize),
					Tool == tools[toolIndex] ? EditorPalette.TextBright : EditorPalette.Text);

				if (wasClicked)
				{
					SelectTool(tools[toolIndex]);
				}
				markLeft += markBounds.Width + 1.0f;
			}

			// The rule the design draws between the tools and the view's own switches.
			markLeft += 4.0f;
			ui.Rectangle(new UiRect(markLeft, bounds.Top + 6.0f, 1.0f, MathF.Max(1.0f, bounds.Height - 12.0f)), EditorPalette.BorderSoft);
			markLeft += 5.0f;

			UiRect twoDBounds = new UiRect(markLeft, markTop, 34.0f, 22.0f);
			if (EditorDraw.TextButton(ui, font, twoDBounds, ViewToolButtonIdBase + 10, "2D", isTwoDimensional))
			{
				SetTwoDimensional(!isTwoDimensional);
			}

			// The size of the picture the host renders: a reading, not a control.
			string sizeText = SceneViewPanel.FormatExtent(LastViewportBounds);
			float sizeWidth = EditorDraw.MeasureText(font, sizeText);
			if (bounds.Right - sizeWidth - 12.0f > twoDBounds.Right + 12.0f)
			{
				EditorDraw.Text(ui, font, new UiRect(bounds.Right - sizeWidth - 10.0f, bounds.Top, sizeWidth, bounds.Height), sizeText, EditorPalette.TextFaint);
			}
		}

		/// <summary>
		/// THE OUTLINE AROUND WHAT IS SELECTED, drawn where the object really is.
		///
		/// HOW IT KNOWS WHERE THAT IS: the object's own box - its geometry's bounds when
		/// the record carries geometry, a unit box otherwise - is transformed into the
		/// scene by the object's own matrix, and its eight corners go through the CAMERA's
		/// view-projection matrix into the picture rectangle (see
		/// <see cref="ViewportProjection" />). The outline is therefore the same picture
		/// the camera rendered, drawn from the same matrices, rather than a rectangle in
		/// the middle of the view that happens to look like a selection.
		///
		/// A box entirely behind the camera draws nothing, and so does a view with no
		/// camera or no selection: an outline around a point the camera cannot see would
		/// be an outline around nothing.
		/// </summary>
		private void DrawSelectionOutline(ImmediateUi ui)
		{
			SceneObjectRecord? record = SelectedRecord;
			Camera? camera = ViewCamera;
			UiRect picture = LastViewportBounds;
			if (record == null || camera == null || !camera.IsValid || picture.Width < 16.0f || picture.Height < 16.0f)
			{
				return;
			}

			Vector3 localMinimum = new Vector3(-0.5f, -0.5f, -0.5f);
			Vector3 localMaximum = new Vector3(0.5f, 0.5f, 0.5f);
			if (TryGetMeshBounds(record, out Vector3 meshMinimum, out Vector3 meshMaximum))
			{
				localMinimum = meshMinimum;
				localMaximum = meshMaximum;
			}

			if (!ViewportProjection.TryGetWorldBounds(localMinimum, localMaximum, record.Transform.LocalToWorld, out Vector3 worldMinimum, out Vector3 worldMaximum))
			{
				return;
			}

			Matrix4x4 viewProjection = camera.ViewProjectionMatrix;
			float left = float.MaxValue;
			float top = float.MaxValue;
			float right = float.MinValue;
			float bottom = float.MinValue;
			int projectedCornerCount = 0;

			for (int cornerIndex = 0; cornerIndex < 8; ++cornerIndex)
			{
				Vector3 corner = new Vector3(
					(cornerIndex & 1) == 0 ? worldMinimum.X : worldMaximum.X,
					(cornerIndex & 2) == 0 ? worldMinimum.Y : worldMaximum.Y,
					(cornerIndex & 4) == 0 ? worldMinimum.Z : worldMaximum.Z);
				if (!ViewportProjection.TryProject(viewProjection, picture, corner, out Vector2 screen))
				{
					continue;
				}

				left = MathF.Min(left, screen.X);
				top = MathF.Min(top, screen.Y);
				right = MathF.Max(right, screen.X);
				bottom = MathF.Max(bottom, screen.Y);
				++projectedCornerCount;
			}

			if (projectedCornerCount == 0)
			{
				return;
			}

			UiRect outline = new UiRect(left, top, MathF.Max(1.0f, right - left), MathF.Max(1.0f, bottom - top));
			ui.Border(outline, EditorPalette.SelectionOutline, 1.0f);

			// The design's two corner handles, so the outline reads as a selection
			// rather than as a stray rectangle.
			ui.Rectangle(new UiRect(outline.Left - 2.0f, outline.Top - 2.0f, 5.0f, 5.0f), EditorPalette.SelectionOutline);
			ui.Rectangle(new UiRect(outline.Right - 3.0f, outline.Bottom - 3.0f, 5.0f, 5.0f), EditorPalette.SelectionOutline);
		}

		/// <summary>The bounds of the geometry an object's record carries, in its own space.</summary>
		private static bool TryGetMeshBounds(SceneObjectRecord record, out Vector3 minimum, out Vector3 maximum)
		{
			minimum = Vector3.Zero;
			maximum = Vector3.Zero;

			foreach (SceneComponentRecord component in record.Components)
			{
				if (!string.Equals(component.ComponentType, SceneComponentRecord.MeshFilterType, StringComparison.Ordinal) ||
					component.MeshVertices.Length == 0)
				{
					continue;
				}

				minimum = component.MeshVertices[0];
				maximum = component.MeshVertices[0];
				for (int vertexIndex = 1; vertexIndex < component.MeshVertices.Length; ++vertexIndex)
				{
					minimum = Vector3.Min(minimum, component.MeshVertices[vertexIndex]);
					maximum = Vector3.Max(maximum, component.MeshVertices[vertexIndex]);
				}
				return true;
			}

			return false;
		}

		/// <summary>
		/// THE AXIS GIZMO: which way X, Y and Z point from where the view is standing.
		///
		/// It is drawn from the VIEW's own basis (<see cref="SceneNavigation.Right" /> and
		/// <see cref="SceneNavigation.Up" />), so turning the view turns the gizmo with it
		/// - which is the whole of what a gizmo is for. Each axis is a short stepped line
		/// in its own colour with its letter at the tip, because the immediate layer draws
		/// rectangles and text and a diagonal line is a staircase of them.
		/// </summary>
		private void DrawAxisGizmo(ImmediateUi ui, Font? font)
		{
			UiRect picture = LastViewportBounds;
			if (picture.Width < 120.0f || picture.Height < 90.0f)
			{
				return;
			}

			Vector2 origin = new Vector2(picture.Right - 42.0f, picture.Top + 40.0f);
			const float radius = 26.0f;
			Vector3 right = navigation.Right;
			Vector3 up = navigation.Up;

			DrawAxis(ui, font, origin, ViewportProjection.AxisScreenDirection(Vector3.UnitX, right, up), EditorPalette.AxisX, "X", radius);
			DrawAxis(ui, font, origin, ViewportProjection.AxisScreenDirection(Vector3.UnitY, right, up), EditorPalette.AxisY, "Y", radius);
			DrawAxis(ui, font, origin, ViewportProjection.AxisScreenDirection(Vector3.UnitZ, right, up), EditorPalette.AxisZ, "Z", radius);
			ui.Rectangle(new UiRect(origin.X - 2.0f, origin.Y - 2.0f, 4.0f, 4.0f), EditorPalette.TextDim);
		}

		/// <summary>One axis of the gizmo: a staircase of pixels outwards, and its letter.</summary>
		private static void DrawAxis(ImmediateUi ui, Font? font, Vector2 origin, Vector2 direction, Color color, string label, float radius)
		{
			if (direction == Vector2.Zero)
			{
				return;
			}

			const int stepCount = 13;
			for (int step = 1; step <= stepCount; ++step)
			{
				float distance = radius * step / stepCount;
				ui.Rectangle(
					new UiRect(origin.X + (direction.X * distance) - 1.0f, origin.Y + (direction.Y * distance) - 1.0f, 2.0f, 2.0f),
					color);
			}

			Vector2 tip = origin + (direction * radius);
			EditorDraw.Text(
				ui,
				font,
				new UiRect(tip.X + (direction.X * 3.0f) - 4.0f, tip.Y + (direction.Y * 3.0f) - 6.0f, 12.0f, 12.0f),
				label,
				color);
		}

		/// <summary>
		/// The one line the design draws in the corner of the picture: how the view is
		/// looking at the scene. It is a READOUT of the view's real state - the projection
		/// the engine draws with, the shading the scene is drawn in, and whether the 2D
		/// switch is on.
		/// </summary>
		private void DrawViewHud(ImmediateUi ui, Font? font)
		{
			UiRect pictureBounds = LastViewportBounds;
			if (pictureBounds.Width < 120.0f || pictureBounds.Height < 90.0f)
			{
				return;
			}

			string howLine = "Perspective  ·  Shaded  ·  " + (isTwoDimensional ? "2D" : "3D") + "  ·  " + DescribeTool();
			string whatLine = Application.GameObjectCount + " object(s)  ·  " + Application.CameraCount + " camera(s)";

			// The readout sits on a plate of its own: what is behind it is whatever the
			// camera rendered, and text that happened to match it would be invisible.
			UiRect hudBounds = new UiRect(pictureBounds.Left + 6.0f, pictureBounds.Bottom - 40.0f, MathF.Min(340.0f, pictureBounds.Width - 12.0f), 34.0f);
			ui.Rectangle(hudBounds, HudPlate);
			EditorDraw.Text(ui, font, new UiRect(hudBounds.Left + 5.0f, hudBounds.Top + 1.0f, MathF.Max(0.0f, hudBounds.Width - 10.0f), 16.0f), howLine, EditorPalette.Text);
			EditorDraw.Text(ui, font, new UiRect(hudBounds.Left + 5.0f, hudBounds.Top + 17.0f, MathF.Max(0.0f, hudBounds.Width - 10.0f), 16.0f), whatLine, EditorPalette.TextDim);
		}

		/// <summary>The tool's name, as the view's own readout writes it.</summary>
		private string DescribeTool() => Tool switch
		{
			SceneTool.Hand => "Hand",
			SceneTool.Rotate => "Rotate",
			SceneTool.Scale => "Scale",
			SceneTool.Rect => "Rect",
			SceneTool.Transform => "Transform",
			_ => "Move",
		};

		// The ids of the view toolbar's own controls, kept clear of every other control
		// the editor submits in a frame.
		private const int ViewToolButtonIdBase = 22000;

		/// <summary>The plate the view's readout sits on, over whatever the camera rendered.</summary>
		private static readonly Color HudPlate = new Color(0.10f, 0.10f, 0.10f, 0.62f);

		protected override string DescribeContent(UiRect viewportBounds)
		{
			CameraCount = Application.CameraCount;
			return FormatExtent(viewportBounds) + " from the " + DescribeCamera()
				+ (HasEditorCamera ? " (the editor's)" : " (no editor camera yet)")
				+ ", " + Application.GameObjectCount + " object(s)";
		}

		/// <summary>How far one keyboard step moves the selection, in world units.</summary>
		public const float KeyboardPositionStep = 0.25f;

		/// <summary>How far one keyboard step turns the selection, in Euler degrees.</summary>
		public const float KeyboardRotationStep = 5.0f;

		/// <summary>How much one keyboard step scales the selection, per component.</summary>
		public const float KeyboardScaleStep = 0.1f;

		/// <summary>
		/// WHICH OF THE THREE CHANNELS the keyboard edits. The digit keys choose it - 1
		/// moves, 2 turns, 3 scales - which is how an editor's keyboard tools are laid
		/// out, and the arrows and Page Up/Down then step the chosen channel. It is read
		/// by a caller that reports the editor's state, and by nothing else.
		/// </summary>
		internal TransformChannel KeyboardChannel { get; private set; } = TransformChannel.Position;

		/// <summary>
		/// FINE ADJUSTMENT FROM THE KEYBOARD: 1/2/3 choose position, rotation or scale, and
		/// the arrows then step the chosen channel along X and Z and Page Up/Down along Y -
		/// the precision the toolbar's fields give, without a pointer. It applies the
		/// toolbar's OWN edit rule (<see cref="TransformToolbar.TryApplyComponent"/>), so a
		/// key cannot write a value a field could not, and it logs the triple the step
		/// produced: an edit that changed something has to be readable in a run's log.
		/// </summary>
		private void ApplyKeyboardStep(ITransformTarget? target)
		{
			if (Input.GetKeyDown(KeyCode.Key1))
			{
				SelectTransformChannel(TransformChannel.Position);
			}
			else if (Input.GetKeyDown(KeyCode.Key2))
			{
				SelectTransformChannel(TransformChannel.Rotation);
			}
			else if (Input.GetKeyDown(KeyCode.Key3))
			{
				SelectTransformChannel(TransformChannel.Scale);
			}

			if (target == null || !target.IsValid)
			{
				return;
			}

			int axis;
			float direction;
			if (Input.GetKeyDown(KeyCode.LeftArrow))
			{
				axis = 0;
				direction = -1.0f;
			}
			else if (Input.GetKeyDown(KeyCode.RightArrow))
			{
				axis = 0;
				direction = 1.0f;
			}
			else if (Input.GetKeyDown(KeyCode.DownArrow))
			{
				axis = 2;
				direction = -1.0f;
			}
			else if (Input.GetKeyDown(KeyCode.UpArrow))
			{
				axis = 2;
				direction = 1.0f;
			}
			else if (Input.GetKeyDown(KeyCode.PageDown))
			{
				axis = 1;
				direction = -1.0f;
			}
			else if (Input.GetKeyDown(KeyCode.PageUp))
			{
				axis = 1;
				direction = 1.0f;
			}
			else
			{
				return;
			}

			// WHICH WAY the step goes is the keyboard part; the STEP itself is
			// StepSelectedTransform below, which the Edit menu and the toolbar also call.
			StepSelectedTransform(target, axis, direction);
		}

		/// <summary>
		/// Selects the channel an edit applies to. The toolbar, the Edit menu and the
		/// digit keys all come through here, so "which channel" is one piece of state and
		/// not three that can disagree.
		/// </summary>
		public void SelectTransformChannel(string channelName)
		{
			switch (channelName)
			{
				case "position": SelectTransformChannel(TransformChannel.Position); break;
				case "rotation": SelectTransformChannel(TransformChannel.Rotation); break;
				case "scale": SelectTransformChannel(TransformChannel.Scale); break;
				default:
					Debug.LogError("SceneViewPanel: '" + channelName + "' is not a transform channel; the edit is ignored.");
					break;
			}
		}
		
		/// <summary>Selects the channel an edit applies to.</summary>
		public void SelectTransformChannel(TransformChannel channel)
		{
			KeyboardChannel = channel;

			// THE TOOL FOLLOWS THE CHANNEL, so the strip a person sees and the edit a step
			// makes cannot disagree: a digit key that chooses rotation selects the rotate
			// tool as well, and the toolbar draws it as the current one.
			Tool = channel switch
			{
				TransformChannel.Rotation => SceneTool.Rotate,
				TransformChannel.Scale => SceneTool.Scale,
				_ => SceneTool.Move,
			};
		}

		/// <summary>
		/// Selects one of the design's tools by the name the toolbar uses. A channel tool
		/// takes the channel of that name, so "which tool" and "which channel" are one
		/// state rather than two that can drift apart.
		/// </summary>
		public void SelectTool(string toolName)
		{
			switch (toolName)
			{
				case "hand": SelectTool(SceneTool.Hand); break;
				case "move": SelectTool(SceneTool.Move); break;
				case "rotate": SelectTool(SceneTool.Rotate); break;
				case "scale": SelectTool(SceneTool.Scale); break;
				case "rect": SelectTool(SceneTool.Rect); break;
				case "transform": SelectTool(SceneTool.Transform); break;
				default:
					Debug.LogError("SceneViewPanel: '" + toolName + "' is not a tool; the tool is unchanged.");
					break;
			}
		}

		/// <summary>Selects one of the design's tools (see <see cref="SceneTool" /> for what each means).</summary>
		public void SelectTool(SceneTool tool)
		{
			Tool = tool;
			switch (tool)
			{
				case SceneTool.Move:
				case SceneTool.Rect:
					SelectTransformChannel(TransformChannel.Position);
					break;
				case SceneTool.Rotate:
					SelectTransformChannel(TransformChannel.Rotation);
					break;
				case SceneTool.Scale:
					SelectTransformChannel(TransformChannel.Scale);
					break;
				default:
					// The hand has no channel and the universal tool keeps the one the
					// person last chose, so neither changes what a step would edit.
					break;
			}
		}

		/// <summary>
		/// Puts the view's own pivot ON THE SELECTION, so the object a person is working
		/// on is what the view turns and dollies around. It is the toolbar's Pivot control
		/// - the one thing a pivot button can do in a view that owns its orbit.
		/// </summary>
		public void FrameSelection()
		{
			Transform? selected = SelectedTransform;
			if (selected == null || !selected.IsValid)
			{
				Debug.LogError("SceneViewPanel: nothing is selected, so there is nothing to frame in the scene view.");
				return;
			}

			Vector3 pivot = selected.Position;
			navigation.Reset(pivot, navigation.YawDegrees, navigation.PitchDegrees, navigation.Distance);
			navigation.ApplyTo(ViewCamera);
			Debug.Log("Editor: the scene view was framed on the selection at ("
				+ FormatComponent(pivot.X) + ", " + FormatComponent(pivot.Y) + ", " + FormatComponent(pivot.Z) + ").");
		}

		/// <summary>
		/// The 2D switch: the view looks straight down -Z, which is what a 2D view is, and
		/// remembers the pose it came from. Nothing about the scene changes - a 2D view is
		/// a way of looking, not a mode of the run - so switching back restores the exact
		/// pose that was left.
		/// </summary>
		public void SetTwoDimensional(bool value)
		{
			if (value == isTwoDimensional)
			{
				return;
			}

			isTwoDimensional = value;
			if (value)
			{
				savedYawDegrees = navigation.YawDegrees;
				savedPitchDegrees = navigation.PitchDegrees;
				navigation.Reset(navigation.Pivot, 0.0f, 0.0f, navigation.Distance);
			}
			else
			{
				navigation.Reset(navigation.Pivot, savedYawDegrees, savedPitchDegrees, navigation.Distance);
			}

			navigation.ApplyTo(ViewCamera);
			Debug.Log("Editor: the scene view is now looking " + (value ? "straight down -Z (2D)." : "through its orbit again (3D)."));
		}
		
		/// <summary>
		/// MAKES ONE STEP of the selected channel on the current transform - the same edit
		/// the arrow keys make, reachable from the Edit menu and from the toolbar. The
		/// direction is the only thing the caller chooses: the SIZE of a step is the
		/// channel's own (<see cref="StepOf"/>), so a menu item cannot move an object
		/// further than a field could.
		/// </summary>
		public void StepSelectedTransform(int axis = 0, float direction = 1.0f)
		{
			TransformTarget stepTarget = new TransformTarget(SelectedTransform) { IsLocalSpace = IsLocalSpace };
			if (!stepTarget.IsValid)
			{
				Debug.LogError("SceneViewPanel: nothing is selected, so there is nothing to edit.");
				return;
			}
			StepSelectedTransform(stepTarget, axis, direction);
		}
		
		/// <summary>
		/// The one place a step is applied. It reads the channel, replaces ONE component
		/// through the toolbar's own edit rule and logs the triple the step produced - so
		/// an edit that changed something is readable in a run's log however it was made.
		/// </summary>
		private void StepSelectedTransform(ITransformTarget target, int axis, float direction)
		{
			if (target == null || !target.IsValid)
			{
				return;
			}
		
			float step = StepOf(KeyboardChannel) * direction;
			Vector3 current = target.Read(KeyboardChannel);
			float steppedComponent = (axis == 0 ? current.X : (axis == 1 ? current.Y : current.Z)) + step;
			if (!TransformToolbar.TryApplyComponent(target, KeyboardChannel, axis, steppedComponent, out string errorText))
			{
				Debug.LogError("SceneViewPanel: the transform step could not be applied: " + errorText);
				return;
			}
		
			Vector3 changed = target.Read(KeyboardChannel);
			Debug.Log("Editor: the transform toolbar changed the selection's " + DescribeChannel(KeyboardChannel)
				+ " to (" + FormatComponent(changed.X) + ", " + FormatComponent(changed.Y) + ", "
				+ FormatComponent(changed.Z) + ").");
		}

		/// <summary>How far one step of a channel goes.</summary>
		private static float StepOf(TransformChannel channel)
		{
			switch (channel)
			{
				case TransformChannel.Rotation:
					return KeyboardRotationStep;
				case TransformChannel.Scale:
					return KeyboardScaleStep;
				default:
					return KeyboardPositionStep;
			}
		}

		/// <summary>The channel's name, as a person reads it in a log.</summary>
		private static string DescribeChannel(TransformChannel channel)
		{
			switch (channel)
			{
				case TransformChannel.Rotation:
					return "rotation";
				case TransformChannel.Scale:
					return "scale";
				default:
					return "position";
			}
		}

		/// <summary>One number of a position, at the precision a step is worth reading at.</summary>
		private static string FormatComponent(float value) =>
			value.ToString("0.###", CultureInfo.InvariantCulture);

		internal static string FormatExtent(UiRect viewportBounds) =>
			viewportBounds.Width.ToString("0", CultureInfo.InvariantCulture) + "x"
			+ viewportBounds.Height.ToString("0", CultureInfo.InvariantCulture) + " px";

		/// <summary>
		/// The navigation of one frame: the wheel dollies while the pointer is over
		/// the picture, and a drag that BEGAN in the picture orbits or pans until the
		/// button is let go - even after the pointer leaves it, which is what makes a
		/// drag usable at the edge of a panel.
		///
		/// The button a drag uses is remembered when it starts, so a drag cannot turn
		/// from an orbit into a pan halfway through, and a press on the toolbar is
		/// never a navigation (the toolbar is not inside the navigation rectangle).
		/// </summary>
		private void UpdateNavigation(UiRect navigationBounds)
		{
			if (!IsNavigationEnabled || ViewCamera == null || !ViewCamera.IsValid)
			{
				navigationMode = NavigationMode.None;
				return;
			}

			if (navigationBounds.Width <= 0.0f || navigationBounds.Height <= 0.0f)
			{
				navigationMode = NavigationMode.None;
				return;
			}

			Vector2 pointer = Input.MousePosition;
			float scroll = Input.MouseScroll.Y;
			if (scroll != 0.0f && navigationBounds.Contains(pointer))
			{
				navigation.Dolly(scroll);
				navigation.ApplyTo(ViewCamera);
			}

			// THE HAND TOOL IS WHAT THE LEFT BUTTON DOES. With it the left drag pans,
			// which is the whole of what a hand tool is; with any other tool the left
			// drag turns the view, which is what an orbit is.
			bool isPanButtonHeld = Input.GetMouseButton(MiddleMouseButton) || Input.GetMouseButton(RightMouseButton) ||
				(Input.GetMouseButton(LeftMouseButton) && Tool == SceneTool.Hand);
			bool isOrbitButtonHeld = Input.GetMouseButton(LeftMouseButton) && Tool != SceneTool.Hand;

			if (navigationMode == NavigationMode.None)
			{
				if (!navigationBounds.Contains(pointer))
				{
					return;
				}

				if (isPanButtonHeld)
				{
					navigationMode = NavigationMode.Pan;
				}
				else if (isOrbitButtonHeld)
				{
					navigationMode = NavigationMode.Orbit;
				}
				else
				{
					return;
				}

				navigationPointer = pointer;
				return;
			}

			bool isStillHeld = navigationMode == NavigationMode.Pan ? isPanButtonHeld : isOrbitButtonHeld;
			if (!isStillHeld)
			{
				navigationMode = NavigationMode.None;
				return;
			}

			Vector2 movement = pointer - navigationPointer;
			navigationPointer = pointer;
			if (movement == Vector2.Zero)
			{
				return;
			}

			if (navigationMode == NavigationMode.Orbit)
			{
				// Dragging right turns the view one way and dragging down turns it the
				// other, which is the direction a person expects the SCENE to move -
				// the camera goes the other way.
				navigation.Orbit(
					movement.X * SceneNavigation.OrbitDegreesPerPixel,
					-movement.Y * SceneNavigation.OrbitDegreesPerPixel);
			}
			else
			{
				navigation.Pan(movement.X, movement.Y);
			}

			navigation.ApplyTo(ViewCamera);
		}
	}
}
