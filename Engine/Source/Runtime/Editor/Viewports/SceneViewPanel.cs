using System;
using System.Globalization;
using System.Numerics;

using VspEngine;
using VspEngine.UI;
using VspEngine.UI.IMGUI;

namespace VspEditor.Viewports
{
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
			// rows ViewportPanel puts under the picture. The toolbar is the top strip
			// of it and the pointer navigates what is left.
			UiRect contentBounds = GetContentBounds(bounds);
			float pictureHeight = MathF.Max(0.0f, contentBounds.Height - (RowHeight * 2.0f));
			float toolbarHeight = MathF.Min(TransformToolbar.ToolbarHeight, pictureHeight);
			UiRect toolbarBounds = new UiRect(contentBounds.Left, contentBounds.Top, contentBounds.Width, toolbarHeight);
			UiRect navigationBounds = new UiRect(
				contentBounds.Left,
				contentBounds.Top + toolbarHeight,
				contentBounds.Width,
				MathF.Max(0.0f, pictureHeight - toolbarHeight));

			// Navigation first: the camera moves, then the frame draws the picture
			// through it, so a drag is visible in the frame that made it.
			UpdateNavigation(navigationBounds);

			base.Draw(ui, font, bounds);

			if (toolbarHeight > 0.0f)
			{
				// The host hands in a transform; the toolbar is drawn OVER the picture,
				// which is where an editor's transform tools belong.
				toolbarTarget.SetTransform(SelectedTransform);
				ITransformTarget? target = SelectedTransform == null ? null : toolbarTarget;
				toolbar.Draw(ui, font, toolbarBounds, target);

				// THE KEYBOARD REACHES THE SAME EDIT RULE the fields apply, so a key
				// cannot write a value a field could not.
				ApplyKeyboardStep(target);
			}
		}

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
		public void SelectTransformChannel(TransformChannel channel) => KeyboardChannel = channel;
		
		/// <summary>
		/// MAKES ONE STEP of the selected channel on the current transform - the same edit
		/// the arrow keys make, reachable from the Edit menu and from the toolbar. The
		/// direction is the only thing the caller chooses: the SIZE of a step is the
		/// channel's own (<see cref="StepOf"/>), so a menu item cannot move an object
		/// further than a field could.
		/// </summary>
		public void StepSelectedTransform(int axis = 0, float direction = 1.0f)
		{
			TransformTarget stepTarget = new TransformTarget(SelectedTransform);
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

			bool isPanButtonHeld = Input.GetMouseButton(MiddleMouseButton) || Input.GetMouseButton(RightMouseButton);
			bool isOrbitButtonHeld = Input.GetMouseButton(LeftMouseButton);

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
