using System;
using System.Globalization;

using VspEditor;

using VspEngine;
using VspEngine.Rendering;
using VspEngine.UI;
using VspEngine.UI.IMGUI;

namespace VspEditor.Viewports
{
	/// <summary>
	/// THE GAME VIEW: what the RUN renders, framed - the picture a person judges the
	/// game by, with the run's own readout beside it.
	///
	/// ITS CAMERA IS THE FRAME'S. The scene view can be given an editor camera;
	/// this view is defined by NOT having one - it shows the picture the game's own
	/// camera produced, which is the whole point of a Game view. What it shows is
	/// therefore the game's FINAL result: the same camera, the same render graph and
	/// the same interface the run draws into the window, seen in the editor instead
	/// of in a window of its own. That is what its own report line says, because a
	/// person looking at two very similar pictures needs to be told which one is the
	/// game's own.
	///
	/// THE PLAY CONTROLS LIVE IN THE TOOLBAR, where the design puts them: Play, Pause,
	/// Step and Stop are the editor's own simulation switches and they act on THIS
	/// picture, so this view reports what they did - the mode, the play clock and the
	/// frame count - and owns the clock accumulation that makes those numbers true.
	/// The state itself belongs to <see cref="PlayMode" />; a panel that kept its own
	/// copy would be a second source of truth for it.
	///
	/// THE STRIP SHIFTS THE PICTURE DOWN rather than covering it, so the picture is
	/// never drawn under a control. That is also why the size this view reports is
	/// measured from the PICTURE bounds the base class hands
	/// <see cref="DescribeContent(UiRect)"/>: the number a person reads is the size
	/// of what they can see, not the size of the panel.
	/// </summary>
	internal sealed class GameViewPanel : ViewportPanel
	{
		/// <summary>The strip above the picture: the design's view toolbar.</summary>
		private const float ToolbarHeight = 26.0f;

		// What the base class reserves UNDER the picture: two info rows and the gap
		// above them. This view has to know it to place its own strip.
		private const float InfoRowHeight = 22.0f;
		private const float InfoRowGap = 4.0f;
		private const float ContentLeadingInset = 6.0f;

		private const float ToolbarGap = 4.0f;

		// The state names as the row writes them, indexed BY THE ENUM, so the label
		// is a lookup rather than a string built every frame.
		private static readonly string[] StateLabels = { "STOPPED", "PLAYING", "PAUSED" };

		public GameViewPanel()
			: base("Game")
		{
		}

		/// <summary>The cameras the scene held when this view last drew.</summary>
		public int CameraCount { get; private set; }

		/// <summary>The simulation state the controls last reflected (for a host that reports).</summary>
		public PlayModeState PlayState { get; private set; } = PlayModeState.Stopped;

		/// <summary>The frame's camera: the one the run draws the window with.</summary>
		public Camera? ResolveViewCamera()
		{
			ViewCamera = Camera.GetMainCamera();
			return ViewCamera;
		}

		/// <summary>
		/// The picture, with the run's readout above it. The base class draws the chrome,
		/// the picture and the two report rows; this view only interposes its own strip
		/// in the space it reserved at the top of the content area.
		/// </summary>
		public new void Draw(ImmediateUi ui, Font? font, UiRect bounds)
		{
			DrawToolbar(ui, font, bounds);

			// The base draws the chrome, the picture and the report rows; WHERE the
			// picture is, this view says itself (<see cref="ComputePictureBounds" />),
			// because the run's readout takes a row off the top of it.
			base.Draw(ui, font, bounds);
		}

		/// <summary>
		/// The picture area: the content less the run's readout above it and the two
		/// report rows below it. The BASE class asks this too, so a Game tab that is not
		/// the one in front is still laid out with the right rectangle.
		/// </summary>
		protected override UiRect ComputePictureBounds(UiRect contentBounds) =>
			new UiRect(
				contentBounds.Left,
				contentBounds.Top + ToolbarHeight + ToolbarGap,
				contentBounds.Width,
				MathF.Max(0.0f, contentBounds.Height - ToolbarHeight - ToolbarGap - ((InfoRowHeight + InfoRowGap) * 2.0f)));

		/// <summary>
		/// THE GAME'S SCREEN, FRAMED: the picture is drawn as a 16:9 screen at the
		/// centre of the view, with the frame around it in the window's own colour. It is
		/// what the design's Game view is - a screen with a stated aspect - and it is
		/// honest about the difference: the HOST renders into the whole picture rectangle,
		/// and this shows that picture the shape a game is normally played at.
		/// </summary>
		protected override void DrawViewportArea(ImmediateUi ui, Font? font, UiRect viewportBounds)
		{
			if (viewportBounds.Width <= 0.0f || viewportBounds.Height <= 0.0f)
			{
				return;
			}

			ui.Rectangle(viewportBounds, EditorPalette.WindowBackground);
			UiRect screen = FitAspect(viewportBounds, GameAspect);
			base.DrawViewportArea(ui, font, screen);

			if (screen.Width < 80.0f || screen.Height < 60.0f)
			{
				return;
			}

			// What the screen IS, in the design's own corner: the aspect it was fitted
			// to and the size the host really rendered. The line sits on a plate of the
			// editor's own colour, because what is behind it is a GAME's picture and an
			// overlay that happened to be the same colour as the game would be invisible.
			string caption = "Game (16:9)  ·  " + SceneViewPanel.FormatExtent(LastViewportBounds);
			UiRect captionBounds = new UiRect(
				screen.Left + 6.0f,
				screen.Top + 5.0f,
				MathF.Min(MathF.Max(0.0f, screen.Width - 12.0f), 300.0f),
				17.0f);
			ui.Rectangle(captionBounds, OverlayPlate);
			EditorDraw.Text(
				ui,
				font,
				new UiRect(captionBounds.Left + 5.0f, captionBounds.Top, MathF.Max(0.0f, captionBounds.Width - 10.0f), captionBounds.Height),
				caption,
				EditorPalette.TextBright);
		}

		/// <summary>The aspect a game's screen is framed at when the design does not say otherwise.</summary>
		private const float GameAspect = 16.0f / 9.0f;

		/// <summary>
		/// The plate a readout drawn OVER a game's picture sits on: the picture is the
		/// game's, so a line the editor draws on it needs a background of the editor's
		/// own - white text over a white game would be invisible.
		/// </summary>
		private static readonly Color OverlayPlate = new Color(0.10f, 0.10f, 0.10f, 0.62f);

		/// <summary>The largest rectangle of the given aspect that fits inside one.</summary>
		private static UiRect FitAspect(UiRect bounds, float aspect)
		{
			float width = bounds.Width;
			float height = width / aspect;
			if (height > bounds.Height)
			{
				height = bounds.Height;
				width = height * aspect;
			}

			return new UiRect(
				bounds.Left + ((bounds.Width - width) * 0.5f),
				bounds.Top + ((bounds.Height - height) * 0.5f),
				width,
				height);
		}

		/// <summary>
		/// Draws the run's readout: what the simulation is doing, how long it has been
		/// doing it and how many frames it has taken, plus the size of the picture the
		/// host rendered. It is called BEFORE the picture and with the UNCHANGED bounds,
		/// so the strip sits in the chrome's own coordinate space while the picture is
		/// pushed down under it.
		///
		/// Nothing here throws and nothing is allocated per frame beyond the two strings.
		/// </summary>
		private void DrawToolbar(ImmediateUi ui, Font? font, UiRect bounds)
		{
			if (bounds.Width <= 0.0f || bounds.Height <= 0.0f)
			{
				return;
			}

			UiRect toolbarBounds = new UiRect(
				bounds.Left + ContentLeadingInset,
				bounds.Top + TitleHeight + 6.0f,
				bounds.Width - (ContentLeadingInset * 2.0f),
				ToolbarHeight);
			if (toolbarBounds.Width <= 0.0f || toolbarBounds.Height <= 0.0f)
			{
				return;
			}

			// The view's own strip, drawn the way every other strip of the editor is -
			// NOT with the engine's theme, which is what a game's interface uses.
			ui.Rectangle(toolbarBounds, EditorPalette.HeaderBackground);
			ui.Rectangle(new UiRect(toolbarBounds.Left, toolbarBounds.Bottom - ui.Theme.LineThickness, toolbarBounds.Width, ui.Theme.LineThickness), EditorPalette.Border);

			// Every draw of the view is one more frame the simulation was advanced by
			// the engine before this call, so the play clock is fed here - once, in the
			// one place that already knows the simulation state. It is ALSO what ends a
			// one-frame step, because a view is the thing that knows a frame was drawn.
			PlayMode.AccumulatePlayClock();
			PlayState = PlayMode.State;

			// WHAT THE RUN IS DOING, in one line: the mode, the play clock and the frame
			// count the session has reached. It is the readout the play controls of the
			// toolbar act on, so it is drawn here - beside the picture they produce.
			string statusText = "Mode: " + StateLabel(PlayState) + "   Time: "
				+ PlayMode.FormatSeconds(PlayMode.PlayedSeconds) + " s   Frames: "
				+ PlayMode.PlayedFrameCount.ToString(CultureInfo.InvariantCulture);
			EditorDraw.Text(
				ui,
				font,
				new UiRect(toolbarBounds.Left + 8.0f, toolbarBounds.Top, MathF.Max(0.0f, toolbarBounds.Width - 140.0f), toolbarBounds.Height),
				statusText,
				ColorForState(PlayState));

			// THE PICTURE'S SIZE, at the right end: a reading of what the host rendered
			// into, which is the one number a person working on a HUD needs.
			string sizeText = SceneViewPanel.FormatExtent(LastViewportBounds);
			float sizeWidth = EditorDraw.MeasureText(font, sizeText);
			if (sizeWidth + 24.0f < toolbarBounds.Width)
			{
				EditorDraw.Text(
					ui,
					font,
					new UiRect(toolbarBounds.Right - sizeWidth - 10.0f, toolbarBounds.Top, sizeWidth, toolbarBounds.Height),
					sizeText,
					EditorPalette.TextFaint);
			}
		}

		/// <summary>
		/// The state's name for the row, from the table. A state that has no name in
		/// the table is stopped: the table and the enum are written next to each other
		/// for exactly that reason.
		/// </summary>
		private static string StateLabel(PlayModeState playState)
		{
			int index = (int)playState;
			return (index >= 0 && index < StateLabels.Length) ? StateLabels[index] : StateLabels[0];
		}

		/// <summary>
		/// The colour that says what the simulation is doing without being read: the
		/// amber while it runs, the muted text colour while it is held, and the
		/// ordinary text colour while there is no session.
		/// </summary>
		private static Color ColorForState(PlayModeState playState)
		{
			switch (playState)
			{
				case PlayModeState.Playing:
					return EditorPalette.PlayActive;
				case PlayModeState.Paused:
					return EditorPalette.TextDim;
				default:
					return EditorPalette.Text;
			}
		}

		protected override string DescribeContent(UiRect viewportBounds)
		{
			CameraCount = Application.CameraCount;
			return SceneViewPanel.FormatExtent(viewportBounds) + " from the frame's "
				+ DescribeCamera() + " (" + CameraCount + " in the scene), " + Application.GameObjectCount
				+ " object(s); the frame camera's final result is what the game's own rendering produces."
				+ " Simulation: " + PlayMode.Describe() + ".";
		}
	}
}
