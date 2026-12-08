using System;
using System.Numerics;
using System.Text;

using VspEditor;

using VspEngine.UI;
using VspEngine.UI.IMGUI;

namespace VspTests
{
	/// <summary>
	/// ASKS THE EDITOR WINDOW TO ANSWER FOR ITSELF, headlessly.
	///
	/// A window is the one piece of an immediate-mode interface that has to REMEMBER
	/// something - where it was put - so what is checked here is exactly that: the
	/// rectangle survives a frame, a press on the title bar MOVES it, a press on the
	/// corner grip RESIZES it, the close box HIDES it, and a window dragged off the
	/// edge is brought back on screen.
	///
	/// Nothing here touches a screen or a device: the projection is the identity and
	/// the solid-colour slot is 0, which is all the window chrome needs to build
	/// vertices. The frame input is CONSTRUCTED, because that is the one thing the
	/// layer takes from outside and a test has to be able to drive it.
	///
	/// Returns the number of checks that FAILED and fills <paramref name="reportText"/>
	/// with one line per check plus the summary.
	/// </summary>
	public static class EditorWindowSelfTest
	{
		private static readonly float TitleBarHeight = EditorDockWindow.TitleBarHeight;

		public static int Run(out string reportText)
		{
			StringBuilder report = new StringBuilder();
			int checkCount = 0;
			int failedCheckCount = 0;

			void Check(bool hasPassed, string description)
			{
				++checkCount;
				if (!hasPassed)
				{
					++failedCheckCount;
				}
				report.Append(hasPassed ? "  [PASS] " : "  [FAIL] ").Append(description).Append('\n');
			}

			UiDrawList drawList = new UiDrawList();
			IMGUIUtility ui = new IMGUIUtility();

			// THE FRAME INPUT IS THE TEST'S: a pointer that is down at a position, having
			// just gone down or just come up. Every gesture below is expressed with these
			// three shapes, so a check reads as the gesture it is.
			UiInputState IdleAt(Vector2 position) =>
				new UiInputState(position, false, false, false, string.Empty, false, false);
			UiInputState PressAt(Vector2 position) =>
				new UiInputState(position, true, true, false, string.Empty, false, false);
			UiInputState HoldAt(Vector2 position) =>
				new UiInputState(position, true, false, false, string.Empty, false, false);
			// A RELEASE is its own edge: a button that fires on the release only sees it if
			// the frame it happens in says so, and "the button is up" is not the same fact.
			UiInputState ReleaseAt(Vector2 position) =>
				new UiInputState(position, false, false, true, string.Empty, false, false);

			UiRect startBounds = new UiRect(40.0f, 30.0f, 300.0f, 200.0f);
			Vector2 grabPoint = new Vector2(60.0f, 40.0f);

			// 1 - the CONTENT rectangle is inside the border and below the title bar, and
			//     it is derived from the rectangle rather than stored.
			EditorDockWindow window = new EditorDockWindow("Test", startBounds);
			UiRect contentBounds = window.GetContentBounds(2.0f);
			Check(contentBounds.Left == startBounds.Left + 2.0f &&
				contentBounds.Top == startBounds.Top + TitleBarHeight + 2.0f &&
				contentBounds.Width == startBounds.Width - 4.0f &&
				contentBounds.Right == startBounds.Right - 2.0f &&
				contentBounds.Bottom == startBounds.Bottom - 2.0f,
				"the content rectangle is inset by the padding and starts below the title bar");

			// 3 - a press on the TITLE BAR and a hold that MOVED is a drag: the rectangle
			//     follows the pointer by the distance it travelled. It runs BEFORE the chrome
			//     check so the window used from here on is the one that was dragged.
			window = new EditorDockWindow("Test", startBounds);
			drawList.Clear();
			ui.BeginFrame(PressAt(grabPoint), drawList, Matrix4x4.Identity, 0);
			window.Draw(ui, null, 200, 2.0f);
			ui.EndFrame();

			drawList.Clear();
			ui.BeginFrame(HoldAt(grabPoint + new Vector2(25.0f, 15.0f)), drawList, Matrix4x4.Identity, 0);
			window.Draw(ui, null, 200, 2.0f);
			ui.EndFrame();
			Check(window.IsMoving &&
				window.Bounds.Left == startBounds.Left + 25.0f &&
				window.Bounds.Top == startBounds.Top + 15.0f &&
				window.Bounds.Width == startBounds.Width &&
				window.Bounds.Height == startBounds.Height,
				"a drag on the title bar moves the window by the distance the pointer travelled");

			// 2 - the chrome is drawn: the panel (its background, its title bar, the
			//     hairline under the title and its four border rules) and the close box,
			//     which is a BUTTON and therefore draws a surface and four rules of its
			//     own. WHAT MATTERS HERE is not the number - it is that SOMETHING is drawn
			//     while the window is visible and NOTHING is drawn once it is hidden, which
			//     is what a caller draws its own content on top of.
			drawList.Clear();
			ui.BeginFrame(IdleAt(new Vector2(5.0f, 5.0f)), drawList, Matrix4x4.Identity, 0);
			window.Draw(ui, null, 100, 2.0f);
			ui.EndFrame();
			int chromeQuadCount = drawList.QuadCount;

			drawList.Clear();
			window.IsVisible = false;
			ui.BeginFrame(IdleAt(new Vector2(5.0f, 5.0f)), drawList, Matrix4x4.Identity, 0);
			UiRect hiddenContent = window.Draw(ui, null, 100, 2.0f);
			ui.EndFrame();
			window.IsVisible = true;
			Check(chromeQuadCount > 0 && drawList.QuadCount == 0 && hiddenContent.Width == 0.0f,
				"a visible window draws its chrome and a hidden one draws nothing at all");
			drawList.Clear();
			ui.BeginFrame(ReleaseAt(grabPoint + new Vector2(90.0f, 90.0f)), drawList, Matrix4x4.Identity, 0);
			window.Draw(ui, null, 200, 2.0f);
			ui.EndFrame();
			UiRect afterDragRelease = window.Bounds;
			Check(!window.IsMoving && afterDragRelease.Left == startBounds.Left + 25.0f,
				"the release ends the drag and the window stays where it was put");

			// 5 - a press on the CORNER GRIP and a hold that moved RESIZES it, and the
			//     minimum size wins when the pointer is dragged inwards past it.
			window = new EditorDockWindow("Test", startBounds);
			Vector2 gripPoint = new Vector2(startBounds.Right - 4.0f, startBounds.Bottom - 4.0f);
			drawList.Clear();
			ui.BeginFrame(PressAt(gripPoint), drawList, Matrix4x4.Identity, 0);
			window.Draw(ui, null, 300, 2.0f);
			ui.EndFrame();

			drawList.Clear();
			ui.BeginFrame(HoldAt(gripPoint + new Vector2(40.0f, 30.0f)), drawList, Matrix4x4.Identity, 0);
			window.Draw(ui, null, 300, 2.0f);
			ui.EndFrame();
			Check(window.IsResizing &&
				window.Bounds.Width == startBounds.Width + 40.0f &&
				window.Bounds.Height == startBounds.Height + 30.0f &&
				window.Bounds.Left == startBounds.Left && window.Bounds.Top == startBounds.Top,
				"a drag on the corner grip resizes the window and leaves its top-left corner alone");

			// 6 - the minimum size stops a resize that was dragged inwards past it.
			EditorDockWindow tiny = new EditorDockWindow("Tiny", startBounds) { MinimumWidth = 120.0f, MinimumHeight = 90.0f };
			Vector2 tinyGrip = new Vector2(startBounds.Right - 4.0f, startBounds.Bottom - 4.0f);
			drawList.Clear();
			ui.BeginFrame(PressAt(tinyGrip), drawList, Matrix4x4.Identity, 0);
			tiny.Draw(ui, null, 400, 2.0f);
			ui.EndFrame();

			drawList.Clear();
			ui.BeginFrame(HoldAt(tinyGrip - new Vector2(500.0f, 500.0f)), drawList, Matrix4x4.Identity, 0);
			tiny.Draw(ui, null, 400, 2.0f);
			ui.EndFrame();
			Check(tiny.Bounds.Width == 120.0f && tiny.Bounds.Height == 90.0f,
				"a resize cannot drag the window smaller than its minimum");

			// 7 - the CLOSE BOX hides the window, and a hidden window hands back nothing.
			window = new EditorDockWindow("Test", startBounds);
			UiRect closeBox = new UiRect(startBounds.Right - TitleBarHeight, startBounds.Top, TitleBarHeight, TitleBarHeight);
			Vector2 closePoint = closeBox.Center;
			drawList.Clear();
			ui.BeginFrame(PressAt(closePoint), drawList, Matrix4x4.Identity, 0);
			window.Draw(ui, null, 500, 2.0f);
			ui.EndFrame();

			drawList.Clear();
			ui.BeginFrame(ReleaseAt(closePoint), drawList, Matrix4x4.Identity, 0);
			UiRect afterClose = window.Draw(ui, null, 500, 2.0f);
			ui.EndFrame();
			Check(!window.IsVisible && afterClose.Width == 0.0f,
				"the close box hides the window and a hidden window hands back no content [visible="
					+ window.IsVisible + " width=" + afterClose.Width + " clicked=" + window.WasCloseClicked + "]");

			// 8 - a window that would sit outside the target is brought back inside it,
			//     which is what keeps it reachable after the target shrank.
			window = new EditorDockWindow("Test", new UiRect(5000.0f, 5000.0f, 200.0f, 100.0f));
			window.ClampToViewport(800, 600, 10.0f);
			Check(window.Bounds.Left == 800.0f - 200.0f - 10.0f &&
				window.Bounds.Top == 600.0f - TitleBarHeight - 10.0f,
				"a window dragged past the edge is brought back on screen");

			// 9 - a window with no room is skipped rather than drawn degenerately.
			window = new EditorDockWindow("Test", new UiRect(0.0f, 0.0f, 0.0f, 0.0f));
			drawList.Clear();
			ui.BeginFrame(IdleAt(new Vector2(5.0f, 5.0f)), drawList, Matrix4x4.Identity, 0);
			UiRect emptyContent = window.Draw(ui, null, 600, 2.0f);
			ui.EndFrame();
			Check(emptyContent.Width == 0.0f && drawList.QuadCount == 0,
				"a window with no room draws nothing and hands back no content");

			// 10 - THE WINDOW AND WHAT IS INSIDE IT ARE ONE RECTANGLE IN ONE FRAME. The
			//      drag is applied BEFORE anything is drawn, so the frame that is drawn and
			//      the content rectangle the caller lays its own content out in are the same
			//      rectangle - which is what keeps a window's contents inside it while it
			//      moves. The frame is the one quad the size of the whole window, found here
			//      by its SIZE rather than by its place in the list.
			window = new EditorDockWindow("Test", startBounds);
			drawList.Clear();
			ui.BeginFrame(PressAt(grabPoint), drawList, Matrix4x4.Identity, 0);
			window.Draw(ui, null, 700, 2.0f);
			ui.EndFrame();

			drawList.Clear();
			ui.BeginFrame(HoldAt(grabPoint + new Vector2(30.0f, 20.0f)), drawList, Matrix4x4.Identity, 0);
			UiRect movedContent = window.Draw(ui, null, 700, 2.0f);
			ui.EndFrame();

			UiRect movedBounds = window.Bounds;
			bool wasFrameDrawn = false;
			for (int quadIndex = 0; quadIndex < drawList.QuadCount; ++quadIndex)
			{
				Vector2 topLeft = drawList.Vertices[quadIndex * 4].Position;
				Vector2 bottomRight = drawList.Vertices[(quadIndex * 4) + 2].Position;
				if (topLeft.X == movedBounds.Left && topLeft.Y == movedBounds.Top &&
					bottomRight.X == movedBounds.Right && bottomRight.Y == movedBounds.Bottom)
				{
					wasFrameDrawn = true;
					break;
				}
			}

			Check(window.IsMoving && wasFrameDrawn &&
				movedContent.Left == movedBounds.Left + 2.0f &&
				movedContent.Top == movedBounds.Top + TitleBarHeight + 2.0f &&
				movedContent.Right == movedBounds.Right - 2.0f &&
				movedContent.Bottom == movedBounds.Bottom - 2.0f,
				"the frame and the content it hands back come from ONE rectangle in the frame a drag moves it [bounds="
					+ movedBounds + " frameDrawnAtMovedBounds=" + wasFrameDrawn + " content=" + movedContent + "]");

			// 10 - OnGUI IS THE WINDOW'S BODY: the base calls it once per Draw, AFTER the
			//      chrome, with the frame's resources and the content rectangle in hand - so
			//      code written in OnGUI runs automatically and draws where the window is.
			int onGuiCount = 0;
			UiRect onGuiBounds = default;
			IMGUIUtility? onGuiLayer = null;
			EditorDockWindow contentWindow = new EditorDockWindow("Content", startBounds)
			{
				ContentDraw = (windowUi, windowFont, contentBounds) =>
				{
					++onGuiCount;
					onGuiBounds = contentBounds;
					onGuiLayer = windowUi;
				}
			};

			drawList.Clear();
			ui.BeginFrame(IdleAt(new Vector2(500.0f, 500.0f)), drawList, Matrix4x4.Identity, 0);
			contentWindow.Draw(ui, null, 710, 2.0f);
			ui.EndFrame();
			Check(onGuiCount == 1 && ReferenceEquals(onGuiLayer, ui) &&
				onGuiBounds.Left == startBounds.Left + 2.0f &&
				onGuiBounds.Top == startBounds.Top + TitleBarHeight + 2.0f,
				"a window's OnGUI runs once per Draw, with the frame's layer and its content rectangle");

			// 11 - THE PRESS THAT RAISES A WINDOW: the frame's press inside it is reported, so
			//      the workspace can put the window a person clicked in front of the others.
			drawList.Clear();
			ui.BeginFrame(PressAt(grabPoint), drawList, Matrix4x4.Identity, 0);
			contentWindow.Draw(ui, null, 711, 2.0f);
			ui.EndFrame();
			bool wasPressedInside = contentWindow.WasPressedThisFrame;

			// THE RELEASE BETWEEN THE TWO PRESSES is what a real pointer sends: two
			// presses with the button still held is not a gesture, and leaving it out
			// would test the drag the first press started rather than the second press.
			drawList.Clear();
			ui.BeginFrame(ReleaseAt(grabPoint), drawList, Matrix4x4.Identity, 0);
			contentWindow.Draw(ui, null, 711, 2.0f);
			ui.EndFrame();

			drawList.Clear();
			ui.BeginFrame(PressAt(new Vector2(900.0f, 900.0f)), drawList, Matrix4x4.Identity, 0);
			contentWindow.Draw(ui, null, 711, 2.0f);
			ui.EndFrame();
			Check(wasPressedInside && !contentWindow.WasPressedThisFrame,
				"a window reports the frame's press that landed inside it, and only that one [inside="
					+ wasPressedInside + " outside=" + contentWindow.WasPressedThisFrame + "]");

			// 12 - DOCKING: a docked window that is pulled away from where its dock put it
			//      becomes a FLOATING one, which is the gesture every editor has.
			EditorDockWindow dockedWindow = new EditorDockWindow("Docked", startBounds);
			dockedWindow.DockTo(EditorDockSide.Left);
			dockedWindow.DockedBounds = startBounds;

			drawList.Clear();
			ui.BeginFrame(PressAt(grabPoint), drawList, Matrix4x4.Identity, 0);
			dockedWindow.Draw(ui, null, 720, 2.0f);
			ui.EndFrame();

			drawList.Clear();
			ui.BeginFrame(HoldAt(grabPoint + new Vector2(120.0f, 60.0f)), drawList, Matrix4x4.Identity, 0);
			dockedWindow.Draw(ui, null, 720, 2.0f);
			ui.EndFrame();

			drawList.Clear();
			ui.BeginFrame(ReleaseAt(grabPoint + new Vector2(120.0f, 60.0f)), drawList, Matrix4x4.Identity, 0);
			dockedWindow.Draw(ui, null, 720, 2.0f);
			ui.EndFrame();
			Check(!dockedWindow.IsDocked && dockedWindow.DockSide == EditorDockSide.Floating,
				"a docked window pulled away from its dock becomes a floating window");

			// 13 - and a window that is docked back says so again, which is what makes the
			//      two states a real pair rather than a one-way trip.
			dockedWindow.DockTo(EditorDockSide.Right);
			Check(dockedWindow.IsDocked && dockedWindow.DockSide == EditorDockSide.Right,
				"a floating window can be docked to an edge again");

			report.Append("SUMMARY: ").Append(checkCount - failedCheckCount).Append(" of ").Append(checkCount).Append(" check(s) passed\n");
			reportText = report.ToString();
			return failedCheckCount;
		}
	}
}
