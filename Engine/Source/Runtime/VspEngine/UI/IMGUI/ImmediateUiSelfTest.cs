using System.Numerics;
using System.Text;

using VspEngine.Rendering;

namespace VspEngine.UI.IMGUI
{
	/// <summary>
	/// THE SELF-TEST of the immediate-mode layer.
	///
	/// Immediate mode has no tree to inspect, so the DRAW LIST is the evidence:
	/// how many quads a rectangle, a button, a toggle and a slider are made of, and
	/// that the hover/press state machine reports exactly the clicks it should -
	/// including the ones it should NOT (a release outside, a disabled widget).
	/// The EVENT half is proved the same way: a subscription counts what fired, so
	/// a synthetic click has to produce exactly one Click, a toggle exactly one
	/// ValueChanged, and a press that releases outside none at all.
	///
	/// Nothing here touches the screen or the GPU: the projection is the identity
	/// and the solid-colour slot is 0, which is all the draw list needs to build
	/// vertices. Returns the number of checks that FAILED.
	/// </summary>
	public sealed partial class ImmediateUi
	{
		public static int RunSelfTest(out string reportText)
		{
			UiDrawList drawList = new UiDrawList();
			ImmediateUi ui = new ImmediateUi();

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

			UiRect rect = new UiRect(10.0f, 10.0f, 120.0f, 30.0f);
			Color white = new Color(1.0f, 1.0f, 1.0f, 1.0f);

			UiInputState idle = new UiInputState(new Vector2(5.0f, 5.0f), false, false, false, string.Empty, false, false);
			UiInputState pressInside = new UiInputState(new Vector2(20.0f, 20.0f), true, true, false, string.Empty, false, false);
			UiInputState holdInside = new UiInputState(new Vector2(20.0f, 20.0f), true, false, false, string.Empty, false, false);
			UiInputState releaseInside = new UiInputState(new Vector2(20.0f, 20.0f), false, false, true, string.Empty, false, false);
			UiInputState releaseOutside = new UiInputState(new Vector2(500.0f, 500.0f), false, false, true, string.Empty, false, false);

			// 1 - one rectangle is one quad.
			drawList.Clear();
			ui.BeginFrame(idle, drawList, Matrix4x4.Identity, 0);
			ui.Rectangle(rect, white);
			ui.EndFrame();
			Check(drawList.QuadCount == 1, "a rectangle is one quad");

			// 2 - an idle button is a surface and four border lines.
			drawList.Clear();
			ui.BeginFrame(idle, drawList, Matrix4x4.Identity, 0);
			bool idleClicked = ui.Button(101, rect);
			ui.EndFrame();
			Check(!idleClicked && drawList.QuadCount == 5,
				"a button draws its surface and its four border lines, and is not clicked without a press");

			// 3 - a press and a release INSIDE is exactly one click, on the release.
			drawList.Clear();
			ui.BeginFrame(pressInside, drawList, Matrix4x4.Identity, 0);
			bool pressClicked = ui.Button(102, rect);
			ui.EndFrame();

			drawList.Clear();
			ui.BeginFrame(releaseInside, drawList, Matrix4x4.Identity, 0);
			bool releaseClicked = ui.Button(102, rect);
			ui.EndFrame();
			Check(!pressClicked && releaseClicked, "a click is reported on the release, once");

			// 4 - a release OUTSIDE the button is not a click (the press wandered off).
			drawList.Clear();
			ui.BeginFrame(pressInside, drawList, Matrix4x4.Identity, 0);
			ui.Button(103, rect);
			ui.EndFrame();

			drawList.Clear();
			ui.BeginFrame(releaseOutside, drawList, Matrix4x4.Identity, 0);
			bool dragOffClicked = ui.Button(103, rect);
			ui.EndFrame();
			Check(!dragOffClicked, "a release outside the button is not a click");

			// 5 - a disabled button is never clicked.
			drawList.Clear();
			ui.BeginFrame(releaseInside, drawList, Matrix4x4.Identity, 0);
			bool disabledClicked = ui.Button(104, rect, false);
			ui.EndFrame();
			Check(!disabledClicked, "a disabled button is not clicked");

			// 6 - a toggle writes through the caller's variable, once.
			bool toggleValue = false;
			drawList.Clear();
			ui.BeginFrame(pressInside, drawList, Matrix4x4.Identity, 0);
			bool togglePressedChanged = ui.Toggle(105, rect, ref toggleValue);
			ui.EndFrame();

			drawList.Clear();
			ui.BeginFrame(releaseInside, drawList, Matrix4x4.Identity, 0);
			bool toggleChanged = ui.Toggle(105, rect, ref toggleValue);
			ui.EndFrame();
			Check(!togglePressedChanged && toggleChanged && toggleValue,
				"a toggle flips the caller's value on the release");

			// 7 - a slider follows the pointer while the button is held, and its thumb
			//     is what moved (one more quad than the plain track).
			float sliderValue = 0.5f;
			UiRect sliderRect = new UiRect(0.0f, 0.0f, 100.0f, 20.0f);

			// INSIDE the rectangle on purpose: containment is [left, right) - the right
			// edge is the first pixel that is NOT in it - and a slider only takes a drag
			// that begins inside. 95 of 100 is past the middle and short of the edge.
			UiInputState holdInsideNearTheEnd = new UiInputState(new Vector2(95.0f, 10.0f), true, true, false, string.Empty, false, false);

			drawList.Clear();
			ui.BeginFrame(holdInsideNearTheEnd, drawList, Matrix4x4.Identity, 0);
			bool sliderChanged = ui.Slider(106, sliderRect, ref sliderValue, 0.0f, 1.0f);
			ui.EndFrame();
			Check(sliderChanged && sliderValue > 0.5f && drawList.QuadCount == 2,
				"a slider follows the held pointer and draws a track and a thumb");

			// 8 - the frame itself: open while it is open, closed after EndFrame, and
			//     EndFrame twice is harmless.
			drawList.Clear();
			ui.BeginFrame(idle, drawList, Matrix4x4.Identity, 0);
			bool openDuringFrame = ui.IsFrameOpen;
			ui.EndFrame();
			ui.EndFrame();
			Check(openDuringFrame && !ui.IsFrameOpen, "a frame is open only between BeginFrame and EndFrame");

			// 9 - a call outside a frame draws nothing (and is not an exception).
			drawList.Clear();
			ui.Rectangle(rect, white);
			Check(drawList.QuadCount == 0, "a draw outside a frame emits nothing");

			// -------- The events --------
			// Counted by subscription, so a check is "what fired", not "what the
			// widget returned".
			int downCount = 0;
			int upCount = 0;
			int clickCount = 0;
			int enterCount = 0;
			int exitCount = 0;
			int toggleValueEventCount = 0;
			int sliderValueEventCount = 0;

			ui.PointerEvent += pointerEvent =>
			{
				switch (pointerEvent.Kind)
				{
					case UiPointerEventKind.Enter: ++enterCount; break;
					case UiPointerEventKind.Exit: ++exitCount; break;
					case UiPointerEventKind.Down: ++downCount; break;
					case UiPointerEventKind.Up: ++upCount; break;
					case UiPointerEventKind.Click: ++clickCount; break;
				}
			};
			ui.ValueChanged += valueEvent =>
			{
				if (valueEvent.Kind == UiValueEventKind.Toggle)
				{
					++toggleValueEventCount;
				}
				else if (valueEvent.Kind == UiValueEventKind.Slider)
				{
					++sliderValueEventCount;
				}
			};

			// 10 - a press and a release inside raise exactly one Click.
			drawList.Clear();
			ui.BeginFrame(pressInside, drawList, Matrix4x4.Identity, 0);
			ui.Button(201, rect);
			ui.EndFrame();

			drawList.Clear();
			ui.BeginFrame(releaseInside, drawList, Matrix4x4.Identity, 0);
			bool eventClickReported = ui.Button(201, rect);
			ui.EndFrame();
			Check(eventClickReported && clickCount == 1, "a click raises exactly one Click event");

			// 11 - the same click raised one Down and one Up.
			Check(downCount == 1 && upCount == 1, "a click raises exactly one Down and one Up event");

			// 12 - a press that releases OUTSIDE raises no Click event (though the
			//      press still ends with an Up).
			int clicksBeforeDragOff = clickCount;
			drawList.Clear();
			ui.BeginFrame(pressInside, drawList, Matrix4x4.Identity, 0);
			ui.Button(202, rect);
			ui.EndFrame();

			drawList.Clear();
			ui.BeginFrame(releaseOutside, drawList, Matrix4x4.Identity, 0);
			bool dragOffEventClick = ui.Button(202, rect);
			ui.EndFrame();
			Check(!dragOffEventClick && clickCount == clicksBeforeDragOff,
				"a press that releases outside raises no Click event");

			// 13 - entering a widget raises Enter once, and leaving it raises Exit once.
			enterCount = 0;
			exitCount = 0;
			drawList.Clear();
			ui.BeginFrame(idle, drawList, Matrix4x4.Identity, 0);
			ui.Button(203, rect);
			ui.EndFrame();

			drawList.Clear();
			ui.BeginFrame(pressInside, drawList, Matrix4x4.Identity, 0);
			ui.Button(203, rect);
			ui.EndFrame();

			drawList.Clear();
			ui.BeginFrame(idle, drawList, Matrix4x4.Identity, 0);
			ui.Button(203, rect);
			ui.EndFrame();
			Check(enterCount == 1 && exitCount == 1,
				"entering a widget raises Enter once and leaving it raises Exit once");

			// 14 - a toggle raises exactly one ValueChanged.
			bool eventToggleValue = false;
			drawList.Clear();
			ui.BeginFrame(pressInside, drawList, Matrix4x4.Identity, 0);
			ui.Toggle(204, rect, ref eventToggleValue);
			ui.EndFrame();

			drawList.Clear();
			ui.BeginFrame(releaseInside, drawList, Matrix4x4.Identity, 0);
			bool eventToggleChanged = ui.Toggle(204, rect, ref eventToggleValue);
			ui.EndFrame();
			Check(eventToggleChanged && toggleValueEventCount == 1,
				"a toggle raises exactly one ValueChanged event");

			// 15 - a slider raises exactly one ValueChanged when it moves.
			float eventSliderValue = 0.5f;
			int sliderEventsBefore = sliderValueEventCount;
			drawList.Clear();
			ui.BeginFrame(holdInsideNearTheEnd, drawList, Matrix4x4.Identity, 0);
			bool eventSliderChanged = ui.Slider(205, sliderRect, ref eventSliderValue, 0.0f, 1.0f);
			ui.EndFrame();
			Check(eventSliderChanged && sliderValueEventCount == sliderEventsBefore + 1,
				"a slider raises exactly one ValueChanged event when it moves");

			report.Append("SUMMARY: ").Append(checkCount - failedCheckCount).Append(" of ").Append(checkCount).Append(" check(s) passed\n");
			reportText = report.ToString();
			return failedCheckCount;
		}
	}
}
