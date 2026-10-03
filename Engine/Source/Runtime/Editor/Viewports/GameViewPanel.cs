using System;
using System.Globalization;
using System.Numerics;

using VspEditor;

using VspEngine;
using VspEngine.Rendering;
using VspEngine.UI;
using VspEngine.UI.IMGUI;

namespace VspEditor.Viewports
{
	/// <summary>
	/// THE GAME VIEW: what the RUN renders, framed - and the row that starts,
	/// freezes and ends the run.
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
	/// THE PLAY CONTROLS ARE THIS VIEW'S. Play, Pause and Stop belong to the picture
	/// they act on, so they are drawn inside this view rather than in a menu
	/// somewhere else: the row sits at the top of the content area and the picture
	/// below it. The buttons are a PROPERTY of the simulation
	/// (<see cref="PlayMode"/>), not of this panel - a panel that kept the state
	/// would be a second source of truth for it, and a keyboard shortcut somewhere
	/// else could not reach it.
	///
	/// THE TOOLBAR SHIFTS THE PICTURE DOWN rather than covering it, so the picture
	/// is never drawn under a button. That is also why the size this view reports is
	/// measured from the PICTURE bounds the base class hands
	/// <see cref="DescribeContent(UiRect)"/>: the number a person reads is the size
	/// of what they can see, not the size of the panel.
	/// </summary>
	internal sealed class GameViewPanel : ViewportPanel
	{
		// The play row and its buttons. The labels are plain English words on
		// purpose: the interface font ships with the letters of a word like "Play"
		// and not with an arrow or a triangle glyph, and a control nobody can read
		// is worse than a control that is one word wider.
		private const float ToolbarHeight = 24.0f;

		// What the base class reserves UNDER the picture: two info rows of 22 px and
		// the 4 px gap above them. This view has to add the same amount back to know
		// where the content area starts, because the bounds it is handed are the
		// picture's and the row above it must sit above the content.
		private const float InfoRowHeight = 22.0f;
		private const float InfoRowGap = 4.0f;
		private const float ContentLeadingInset = 6.0f;

		private const float ToolbarGap = 4.0f;
		private const float ButtonWidth = 58.0f;
		private const float ButtonGap = 6.0f;
		private const float ButtonInsetX = 6.0f;
		private const float ToolbarInsetY = 4.0f;

		// ONE ID PER CONTROL, FIXED for the life of the run: the immediate-mode layer
		// remembers the hot and the pressed widget BY ID, so an id that moved would
		// make a press land on whatever was under it next frame.
		private const int PlayButtonId = 0x6701;
		private const int PauseButtonId = 0x6702;
		private const int StopButtonId = 0x6703;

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
		/// The picture, with the play row above it. The base class draws the chrome,
		/// the picture and the two report rows; this view only interposes its own row
		/// in the space it reserved at the top of the content area.
		/// </summary>
		public new void Draw(ImmediateUi ui, Font? font, UiRect bounds)
		{
			DrawToolbar(ui, font, bounds);

			// The picture is this view's own row shorter, so it starts one row plus a
			// gap below where the base class would have put it.
			base.Draw(ui, font, new UiRect(
				bounds.Left,
				bounds.Top + ToolbarHeight + ToolbarGap,
				bounds.Width,
				bounds.Height - ToolbarHeight - ToolbarGap));
		}

		/// <summary>
		/// Draws the three controls and what the simulation is doing. It is called
		/// BEFORE the picture and with the UNCHANGED bounds, so the row sits in the
		/// chrome's own coordinate space while the picture is pushed down under it.
		///
		/// Nothing here throws and nothing is allocated per frame: three button
		/// calls, one label and one string.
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

			// The strip the controls sit on, so the row reads as one control and not
			// as three buttons floating over the picture.
			ui.Rectangle(toolbarBounds, ui.Theme.SurfaceColor);
			ui.Border(toolbarBounds, ui.Theme.BorderColor, ui.Theme.LineThickness);

			float buttonTop = toolbarBounds.Top + ToolbarInsetY;
			float buttonHeight = MathF.Max(0.0f, toolbarBounds.Height - (ToolbarInsetY * 2.0f));

			PlayState = PlayMode.State;
			bool isPlaying = PlayState == PlayModeState.Playing;
			bool isPaused = PlayState == PlayModeState.Paused;

			// Play starts a session, and RESTARTS one: it is enabled whenever there
			// is nothing to lose, i.e. when the simulation is not already running.
			float playLeft = toolbarBounds.Left + ButtonInsetX;
			if (DrawToolbarButton(ui, font, PlayButtonId, new UiRect(playLeft, buttonTop, ButtonWidth, buttonHeight), "Play", !isPlaying))
			{
				PlayMode.Play();
			}

			float pauseLeft = playLeft + ButtonWidth + ButtonGap;
			if (DrawToolbarButton(ui, font, PauseButtonId, new UiRect(pauseLeft, buttonTop, ButtonWidth, buttonHeight), "Pause", !PlayMode.IsStopped))
			{
				if (isPlaying)
				{
					PlayMode.Pause();
				}
				else
				{
					PlayMode.Resume();
				}
			}

			float stopLeft = pauseLeft + ButtonWidth + ButtonGap;
			if (DrawToolbarButton(ui, font, StopButtonId, new UiRect(stopLeft, buttonTop, ButtonWidth, buttonHeight), "Stop", !PlayMode.IsStopped))
			{
				PlayMode.Stop();
			}

			// Every draw of the view is one more frame the simulation was advanced by
			// the engine before this call, so the play clock is fed here - once, in
			// the one place that already knows the simulation state.
			PlayMode.AccumulatePlayClock();
			PlayState = PlayMode.State;

			string statusText = "Mode: " + StateLabel(PlayState) + "  Time: "
				+ PlayMode.FormatSeconds(PlayMode.PlayedSeconds) + " s  Frames: "
				+ PlayMode.PlayedFrameCount.ToString(CultureInfo.InvariantCulture);
			ui.Label(
				font,
				statusText,
				new Vector2(stopLeft + ButtonWidth + (ButtonGap * 2.0f), toolbarBounds.Top + 5.0f),
				ColorForState(ui, PlayState));
		}

		/// <summary>
		/// One control of the play row: the button, drawn by the immediate-mode layer
		/// with its own hover and press look, plus the word that names it. A disabled
		/// control is still drawn - a button that vanished would say nothing about
		/// why the action is not available.
		/// </summary>
		private static bool DrawToolbarButton(ImmediateUi ui, Font? font, int id, UiRect buttonBounds, string literal, bool isEnabled)
		{
			if (buttonBounds.Width <= 0.0f || buttonBounds.Height <= 0.0f)
			{
				return false;
			}

			bool wasClicked = ui.ButtonControl(id, buttonBounds, isEnabled: isEnabled);
			ui.Label(
				font,
				literal,
				new Vector2(buttonBounds.Left + 8.0f, buttonBounds.Top + 4.0f),
				isEnabled ? ui.Theme.TextColor : ui.Theme.TextDisabledColor);
			return wasClicked;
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
		/// accent while it runs, the muted text colour while it is held, and the
		/// ordinary text colour while there is no session.
		/// </summary>
		private static Color ColorForState(ImmediateUi ui, PlayModeState playState)
		{
			switch (playState)
			{
				case PlayModeState.Playing:
					return ui.Theme.AccentColor;
				case PlayModeState.Paused:
					return ui.Theme.TextMutedColor;
				default:
					return ui.Theme.TextColor;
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
