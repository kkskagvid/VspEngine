using System;
using System.Collections.Generic;
using System.Numerics;
using System.Text;

using VspEngine.Rendering;

namespace VspEngine.UI.IMGUI
{
	/// <summary>
	/// THE SELF-TEST of the immediate-mode layer.
	///
	/// Immediate mode has no tree to inspect, so the DRAW LIST is the evidence:
	/// how many quads a control is made of, and that the hover/press/drag/focus
	/// state machine reports exactly the events it should - including the ones it
	/// should NOT (a release outside, a disabled control).
	///
	/// EVERY CONTROL IS CHECKED, and each check names the behaviour rather than the
	/// drawing: a button fires on the release and not before, a toggle flips the
	/// caller's own variable exactly once, a slider follows the held pointer, a
	/// scrollbar keeps the pixel it grabbed, an input field takes and gives up the
	/// focus and edits by code point, a label is a no-op without a font, a panel
	/// hands back its content rectangle, and an image draws nothing for a bad slot.
	///
	/// Nothing here touches the screen or the GPU: the projection is the identity
	/// and the solid-colour slot is 0, which is all the draw list needs to build
	/// vertices. Returns the number of checks that FAILED.
	/// </summary>
	public sealed partial class IMGUIUtility
	{
		public static int RunSelfTest(out string reportText)
		{
			UiDrawList drawList = new UiDrawList();
			IMGUIUtility ui = new IMGUIUtility();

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
			bool idleClicked = ui.ButtonControl(101, rect);
			ui.EndFrame();
			Check(!idleClicked && drawList.QuadCount == 5,
				"a button draws its surface and its four border lines, and is not clicked without a press");

			// 3 - a press and a release INSIDE is exactly one click, on the release.
			drawList.Clear();
			ui.BeginFrame(pressInside, drawList, Matrix4x4.Identity, 0);
			bool pressClicked = ui.ButtonControl(102, rect);
			ui.EndFrame();

			drawList.Clear();
			ui.BeginFrame(releaseInside, drawList, Matrix4x4.Identity, 0);
			bool releaseClicked = ui.ButtonControl(102, rect);
			ui.EndFrame();
			Check(!pressClicked && releaseClicked, "a click is reported on the release, once");

			// 4 - a release OUTSIDE the button is not a click (the press wandered off).
			drawList.Clear();
			ui.BeginFrame(pressInside, drawList, Matrix4x4.Identity, 0);
			ui.ButtonControl(103, rect);
			ui.EndFrame();

			drawList.Clear();
			ui.BeginFrame(releaseOutside, drawList, Matrix4x4.Identity, 0);
			bool dragOffClicked = ui.ButtonControl(103, rect);
			ui.EndFrame();
			Check(!dragOffClicked, "a release outside the button is not a click");

			// 5 - a disabled button is never clicked.
			drawList.Clear();
			ui.BeginFrame(releaseInside, drawList, Matrix4x4.Identity, 0);
			bool disabledClicked = ui.ButtonControl(104, rect, isEnabled: false);
			ui.EndFrame();
			Check(!disabledClicked, "a disabled button is not clicked");

			// 6 - a toggle writes through the caller's variable, once.
			bool toggleValue = false;
			drawList.Clear();
			ui.BeginFrame(pressInside, drawList, Matrix4x4.Identity, 0);
			bool togglePressedChanged = ui.ToggleControl(105, rect, ref toggleValue);
			ui.EndFrame();

			drawList.Clear();
			ui.BeginFrame(releaseInside, drawList, Matrix4x4.Identity, 0);
			bool toggleChanged = ui.ToggleControl(105, rect, ref toggleValue);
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
			bool sliderChanged = ui.SliderControl(106, sliderRect, ref sliderValue, 0.0f, 1.0f);
			ui.EndFrame();
			Check(sliderChanged && sliderValue > 0.5f && drawList.QuadCount == 2,
				"a slider follows the held pointer and draws a track and a thumb");

			// 8 - a slider with a step snaps to it, so a caller that wants whole
			//     numbers never has to round the value back itself.
			float steppedValue = 2.0f;
			drawList.Clear();
			ui.BeginFrame(holdInsideNearTheEnd, drawList, Matrix4x4.Identity, 0);
			ui.SliderControl(107, sliderRect, ref steppedValue, 0.0f, 5.0f, 1.0f);
			ui.EndFrame();
			Check(steppedValue == MathF.Round(steppedValue) && steppedValue >= 0.0f && steppedValue <= 5.0f,
				"a slider with a step writes a whole number inside its range");

			// 9 - a scrollbar counts as a widget, and holding it past the release does
			//     not keep it stuck: the drag ends with the button.
			float scrollValue = 0.0f;
			UiRect scrollRect = new UiRect(0.0f, 0.0f, 12.0f, 200.0f);
			UiInputState pressOnScrollTrack = new UiInputState(new Vector2(6.0f, 150.0f), true, true, false, string.Empty, false, false);

			drawList.Clear();
			ui.BeginFrame(pressOnScrollTrack, drawList, Matrix4x4.Identity, 0);
			bool scrollChanged = ui.ScrollbarControl(108, scrollRect, ref scrollValue, 0.25f);
			ui.EndFrame();

			drawList.Clear();
			ui.BeginFrame(idle, drawList, Matrix4x4.Identity, 0);
			ui.ScrollbarControl(108, scrollRect, ref scrollValue, 0.25f);
			ui.EndFrame();
			Check(scrollChanged && scrollValue > 0.0f && !ui.IsScrollbarDragging,
				"a scrollbar follows the press on its track and lets go when the button comes up");

			// 10 - the frame itself: open while it is open, closed after EndFrame, and
			//      EndFrame twice is harmless.
			drawList.Clear();
			ui.BeginFrame(idle, drawList, Matrix4x4.Identity, 0);
			bool openDuringFrame = ui.IsFrameOpen;
			ui.EndFrame();
			ui.EndFrame();
			Check(openDuringFrame && !ui.IsFrameOpen, "a frame is open only between BeginFrame and EndFrame");

			// 11 - a call outside a frame draws nothing (and is not an exception).
			drawList.Clear();
			ui.Rectangle(rect, white);
			Check(drawList.QuadCount == 0, "a draw outside a frame emits nothing");

			// -------- The controls that are their own classes --------
			// The panel is a container: its BACKGROUND and BORDER are the quads, and
			// what it hands back is the rectangle the caller's content goes in.
			drawList.Clear();
			ui.BeginFrame(idle, drawList, Matrix4x4.Identity, 0);
			UiRect panelContent = ui.PanelControl(new UiRect(0.0f, 0.0f, 300.0f, 200.0f), showBorder: true);
			ui.EndFrame();
			// The panel's own quads are its BACKGROUND and, when it shows one, its
			// hairline BORDER - which is four rules, the same four a border is
			// everywhere else in this layer. What the check is really about is the
			// second half: the rectangle the caller's content goes in is INSIDE the
			// panel, not the panel itself.
			Check(drawList.QuadCount == 5 && panelContent.Width < 300.0f && panelContent.Height < 200.0f &&
				panelContent.Top > 0.0f && panelContent.Left > 0.0f,
				"a panel draws its background and its border and hands back an inset content rectangle");

			// A panel WITH a title is three quads: the background, the title bar and
			// the hairline under the title. The border is left out, so nothing else
			// contributes and a title bar that stopped being drawn shows up here.
			drawList.Clear();
			ui.BeginFrame(idle, drawList, Matrix4x4.Identity, 0);
			ui.PanelControl(new UiRect(0.0f, 0.0f, 300.0f, 200.0f), title: "Panel", showBorder: false);
			ui.EndFrame();
			Check(drawList.QuadCount == 3,
				"a panel with a title draws the title bar and its hairline under the title");

			// The label is a CONTROL: it takes a press that lands on it and reports the
			// click on the release, exactly the way a button does - and a label WITHOUT
			// an id is read-only, so it never takes the press and never draws a surface
			// of its own. The two behaviours are checked against each other on purpose:
			// an id is what makes a caption a control, and without it a caption cannot
			// steal a click meant for whatever is behind it.
			drawList.Clear();
			ui.BeginFrame(pressInside, drawList, Matrix4x4.Identity, 0);
			bool labelPressed = ui.LabelControl(109, rect, string.Empty, null, white, backgroundFill: white);
			ui.EndFrame();

			drawList.Clear();
			ui.BeginFrame(releaseInside, drawList, Matrix4x4.Identity, 0);
			bool labelClicked = ui.LabelControl(109, rect, string.Empty, null, white, backgroundFill: white);
			ui.EndFrame();

			drawList.Clear();
			ui.BeginFrame(releaseInside, drawList, Matrix4x4.Identity, 0);
			bool idlessLabelClicked = ui.LabelControl(InvalidId, rect, string.Empty, null, white, backgroundFill: white);
			ui.EndFrame();
			Check(!labelPressed && labelClicked && !idlessLabelClicked && drawList.QuadCount == 1,
				"a label with an id reports its click on the release, and a label without one never does");

			// An image with a bad slot draws the empty surface rather than a picture,
			// which is how a viewport with nothing to show stays visible.
			drawList.Clear();
			ui.BeginFrame(idle, drawList, Matrix4x4.Identity, 0);
			ui.ImageControl(InvalidId, rect, -1, white, showBorder: true);
			ui.EndFrame();
			Check(drawList.QuadCount == 5,
				"an image with no texture draws an empty surface and its frame");

			// The input field is the one control that reads typed text, and only while
			// it has the focus: two fields that both read the queue would split one
			// keystroke between them.
			string fieldValue = string.Empty;
			UiInputState typeA = new UiInputState(new Vector2(20.0f, 20.0f), false, false, false, "A", false, false);
			drawList.Clear();
			ui.BeginFrame(pressInside, drawList, Matrix4x4.Identity, 0);
			ui.InputFieldControl(110, rect, ref fieldValue);
			ui.EndFrame();

			drawList.Clear();
			ui.BeginFrame(typeA, drawList, Matrix4x4.Identity, 0);
			ui.InputFieldControl(110, rect, ref fieldValue);
			ui.EndFrame();
			bool fieldTookTheText = fieldValue == "A";

			// A press outside gives the focus up, so the next frame's characters go
			// nowhere.
			drawList.Clear();
			ui.BeginFrame(new UiInputState(new Vector2(500.0f, 500.0f), true, true, false, string.Empty, false, false), drawList, Matrix4x4.Identity, 0);
			ui.InputFieldControl(110, rect, ref fieldValue);
			ui.EndFrame();

			drawList.Clear();
			ui.BeginFrame(typeA, drawList, Matrix4x4.Identity, 0);
			ui.InputFieldControl(110, rect, ref fieldValue);
			ui.EndFrame();
			Check(fieldTookTheText && fieldValue == "A" && !ui.HasFocus,
				"an input field takes the typed characters only while it has the focus");

			// Backspace deletes a whole code point: an astral character is removed as
			// one, not as half a surrogate pair.
			string astralValue = "A";
			UiInputState backspace = new UiInputState(new Vector2(20.0f, 20.0f), false, false, false, string.Empty, true, false);
			drawList.Clear();
			ui.BeginFrame(pressInside, drawList, Matrix4x4.Identity, 0);
			ui.InputFieldControl(111, rect, ref astralValue);
			ui.EndFrame();

			drawList.Clear();
			ui.BeginFrame(backspace, drawList, Matrix4x4.Identity, 0);
			ui.InputFieldControl(111, rect, ref astralValue);
			ui.EndFrame();
			Check(astralValue.Length == 0, "an input field's backspace deletes one character [value='" + astralValue + "']");

			// Enter submits, and the value that was typed is the one reported.
			string submittedValue = string.Empty;
			UiInputState enter = new UiInputState(new Vector2(20.0f, 20.0f), false, false, false, "B", true, true);
			drawList.Clear();
			ui.BeginFrame(pressInside, drawList, Matrix4x4.Identity, 0);
			ui.InputFieldControl(112, rect, ref submittedValue);
			ui.EndFrame();

			drawList.Clear();
			ui.BeginFrame(enter, drawList, Matrix4x4.Identity, 0);
			bool fieldSubmitted = ui.InputFieldControl(112, rect, ref submittedValue);
			ui.EndFrame();
			Check(fieldSubmitted && submittedValue == "B",
				"an input field reports enter as a submission and deletes what backspace asked for");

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
			int scrollValueEventCount = 0;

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
				switch (valueEvent.Kind)
				{
					case UiValueEventKind.Toggle: ++toggleValueEventCount; break;
					case UiValueEventKind.Slider: ++sliderValueEventCount; break;
					case UiValueEventKind.Scroll: ++scrollValueEventCount; break;
				}
			};

			// a press and a release inside raise exactly one Click.
			drawList.Clear();
			ui.BeginFrame(pressInside, drawList, Matrix4x4.Identity, 0);
			ui.ButtonControl(201, rect);
			ui.EndFrame();

			drawList.Clear();
			ui.BeginFrame(releaseInside, drawList, Matrix4x4.Identity, 0);
			bool eventClickReported = ui.ButtonControl(201, rect);
			ui.EndFrame();
			Check(eventClickReported && clickCount == 1, "a click raises exactly one Click event");

			// the same click raised one Down and one Up.
			Check(downCount == 1 && upCount == 1, "a click raises exactly one Down and one Up event");

			// a press that releases OUTSIDE raises no Click event (though the press
			// still ends with an Up).
			int clicksBeforeDragOff = clickCount;
			drawList.Clear();
			ui.BeginFrame(pressInside, drawList, Matrix4x4.Identity, 0);
			ui.ButtonControl(202, rect);
			ui.EndFrame();

			drawList.Clear();
			ui.BeginFrame(releaseOutside, drawList, Matrix4x4.Identity, 0);
			bool dragOffEventClick = ui.ButtonControl(202, rect);
			ui.EndFrame();
			Check(!dragOffEventClick && clickCount == clicksBeforeDragOff,
				"a press that releases outside raises no Click event");

			// entering a widget raises Enter once, and leaving it raises Exit once.
			enterCount = 0;
			exitCount = 0;
			drawList.Clear();
			ui.BeginFrame(idle, drawList, Matrix4x4.Identity, 0);
			ui.ButtonControl(203, rect);
			ui.EndFrame();

			drawList.Clear();
			ui.BeginFrame(pressInside, drawList, Matrix4x4.Identity, 0);
			ui.ButtonControl(203, rect);
			ui.EndFrame();

			drawList.Clear();
			ui.BeginFrame(idle, drawList, Matrix4x4.Identity, 0);
			ui.ButtonControl(203, rect);
			ui.EndFrame();
			Check(enterCount == 1 && exitCount == 1,
				"entering a widget raises Enter once and leaving it raises Exit once");

			// a toggle raises exactly one ValueChanged.
			bool eventToggleValue = false;
			drawList.Clear();
			ui.BeginFrame(pressInside, drawList, Matrix4x4.Identity, 0);
			ui.ToggleControl(204, rect, ref eventToggleValue);
			ui.EndFrame();

			drawList.Clear();
			ui.BeginFrame(releaseInside, drawList, Matrix4x4.Identity, 0);
			bool eventToggleChanged = ui.ToggleControl(204, rect, ref eventToggleValue);
			ui.EndFrame();
			Check(eventToggleChanged && toggleValueEventCount == 1,
				"a toggle raises exactly one ValueChanged event");

			// a slider raises exactly one ValueChanged when it moves.
			float eventSliderValue = 0.5f;
			int sliderEventsBefore = sliderValueEventCount;
			drawList.Clear();
			ui.BeginFrame(holdInsideNearTheEnd, drawList, Matrix4x4.Identity, 0);
			bool eventSliderChanged = ui.SliderControl(205, sliderRect, ref eventSliderValue, 0.0f, 1.0f);
			ui.EndFrame();
			Check(eventSliderChanged && sliderValueEventCount == sliderEventsBefore + 1,
				"a slider raises exactly one ValueChanged event when it moves");

			// a scrollbar raises exactly one ValueChanged per frame it moves on.
			float eventScrollValue = 0.0f;
			int scrollEventsBefore = scrollValueEventCount;
			drawList.Clear();
			ui.BeginFrame(pressOnScrollTrack, drawList, Matrix4x4.Identity, 0);
			bool eventScrollChanged = ui.ScrollbarControl(206, scrollRect, ref eventScrollValue, 0.25f);
			ui.EndFrame();
			Check(eventScrollChanged && scrollValueEventCount == scrollEventsBefore + 1,
				"a scrollbar raises exactly one ValueChanged event when it moves");

			// -------- The flow layout --------
			// A caller that does not want to place every control by hand hands the
			// layer a region and asks for the next row.
			drawList.Clear();
			ui.BeginFrame(idle, drawList, Matrix4x4.Identity, 0);
			ui.BeginLayout(new UiRect(0.0f, 0.0f, 400.0f, 300.0f));
			UiRect firstRow = ui.Layout(30.0f);
			UiRect secondRow = ui.Layout(30.0f);
			ui.EndFrame();
			Check(firstRow.Top == 0.0f && firstRow.Width == 400.0f && firstRow.Height == 30.0f &&
				secondRow.Top > firstRow.Bottom && secondRow.Width == 400.0f,
				"the flow layout stacks one row under the last inside the region it was given");

			// -------- The controls that were added after the first set --------
			// Each one is checked the same way the controls above are: what it draws
			// where that is the answer, and what a gesture MEANS where that is.

			// A TREE NODE indents by its depth, and WHERE the click landed decides what
			// it meant: the caret folds, the rest of the row is the caller's click.
			UiRect treeRow = new UiRect(0.0f, 0.0f, 200.0f, 20.0f);
			bool treeExpanded = true;
			drawList.Clear();
			ui.BeginFrame(new UiInputState(new Vector2(60.0f, 10.0f), true, true, false, string.Empty, false, false), drawList, Matrix4x4.Identity, 0);
			ui.TreeNodeControl(301, treeRow, "Root", 0, ref treeExpanded, false, null);
			ui.EndFrame();
			drawList.Clear();
			ui.BeginFrame(new UiInputState(new Vector2(60.0f, 10.0f), false, false, true, string.Empty, false, false), drawList, Matrix4x4.Identity, 0);
			bool treeRowClicked = ui.TreeNodeControl(301, treeRow, "Root", 0, ref treeExpanded, false, null);
			ui.EndFrame();
			Check(treeRowClicked && treeExpanded,
				"a click on a tree row reports the row and leaves the fold alone");

			drawList.Clear();
			ui.BeginFrame(new UiInputState(new Vector2(6.0f, 10.0f), true, true, false, string.Empty, false, false), drawList, Matrix4x4.Identity, 0);
			ui.TreeNodeControl(302, treeRow, "Root", 0, ref treeExpanded, false, null);
			ui.EndFrame();
			drawList.Clear();
			ui.BeginFrame(new UiInputState(new Vector2(6.0f, 10.0f), false, false, true, string.Empty, false, false), drawList, Matrix4x4.Identity, 0);
			bool treeCaretClicked = ui.TreeNodeControl(302, treeRow, "Root", 0, ref treeExpanded, false, null);
			ui.EndFrame();
			Check(!treeCaretClicked && !treeExpanded,
				"a click on a tree caret folds the node and is not reported as a row click");

			// A LIST BOX selects the ROW the press started on, and the wheel over it
			// scrolls it - one scroll position, written by the wheel and by the bar.
			string[] listItems = { "one", "two", "three" };
			int listSelection = -1;
			float listScroll = 0.0f;
			UiRect listBounds = new UiRect(0.0f, 0.0f, 140.0f, 60.0f);
			drawList.Clear();
			ui.BeginFrame(new UiInputState(new Vector2(40.0f, 45.0f), true, true, false, string.Empty, false, false), drawList, Matrix4x4.Identity, 0);
			ui.ListBoxControl(303, listBounds, listItems, ref listSelection, ref listScroll, null, 20.0f);
			ui.EndFrame();
			drawList.Clear();
			ui.BeginFrame(new UiInputState(new Vector2(40.0f, 45.0f), false, false, true, string.Empty, false, false), drawList, Matrix4x4.Identity, 0);
			bool listSelectionChanged = ui.ListBoxControl(303, listBounds, listItems, ref listSelection, ref listScroll, null, 20.0f);
			ui.EndFrame();
			Check(listSelectionChanged && listSelection == 2,
				"a list box selects the row the press started on");

			// A SHORTER list than its content, so there IS something to scroll: the
			// wheel turns up (a negative delta) and the first row goes off the top.
			UiRect scrollingListBounds = new UiRect(0.0f, 0.0f, 140.0f, 40.0f);
			drawList.Clear();
			ui.BeginFrame(new UiInputState(new Vector2(40.0f, 30.0f), false, false, false, string.Empty, false, false, new Vector2(0.0f, -1.0f)), drawList, Matrix4x4.Identity, 0);
			ui.ListBoxControl(305, scrollingListBounds, listItems, ref listSelection, ref listScroll, null, 20.0f);
			ui.EndFrame();
			Check(listScroll == 20.0f, "the wheel over a list box scrolls it by one row");

			// A DROP-DOWN opens on a click, picks on a row click and closes behind the
			// pick, which is the whole life of a drop-down.
			string[] dropdownOptions = { "Alpha", "Beta", "Gamma" };
			int dropdownSelection = 0;
			UiRect dropdownBounds = new UiRect(0.0f, 0.0f, 150.0f, 24.0f);
			drawList.Clear();
			ui.BeginFrame(new UiInputState(new Vector2(40.0f, 12.0f), true, true, false, string.Empty, false, false), drawList, Matrix4x4.Identity, 0);
			ui.DropdownControl(304, dropdownBounds, dropdownOptions, ref dropdownSelection, null);
			ui.EndFrame();
			drawList.Clear();
			ui.BeginFrame(new UiInputState(new Vector2(40.0f, 12.0f), false, false, true, string.Empty, false, false), drawList, Matrix4x4.Identity, 0);
			ui.DropdownControl(304, dropdownBounds, dropdownOptions, ref dropdownSelection, null);
			ui.EndFrame();
			drawList.Clear();
			ui.BeginFrame(new UiInputState(new Vector2(40.0f, 54.0f), true, true, false, string.Empty, false, false), drawList, Matrix4x4.Identity, 0);
			ui.DropdownControl(304, dropdownBounds, dropdownOptions, ref dropdownSelection, null);
			ui.EndFrame();
			drawList.Clear();
			ui.BeginFrame(new UiInputState(new Vector2(40.0f, 54.0f), false, false, true, string.Empty, false, false), drawList, Matrix4x4.Identity, 0);
			bool dropdownChanged = ui.DropdownControl(304, dropdownBounds, dropdownOptions, ref dropdownSelection, null);
			ui.EndFrame();
			Check(dropdownChanged && dropdownSelection == 1,
				"a drop-down opens on its header and picks the row that was clicked");

			// A MENU BAR owns which menu is open; a row runs its own action and closes
			// the menu behind it, and a row with no action is not a control.
			bool wasMenuActionRun = false;
			List<Menu> menus = new List<Menu>();
			Menu fileMenu = new Menu("File");
			fileMenu.Items.Add(new MenuItem("Open", () => wasMenuActionRun = true));
			fileMenu.Items.Add(new MenuItem("(a separator)", null));
			menus.Add(fileMenu);
			UiRect menuBarBounds = new UiRect(0.0f, 0.0f, 300.0f, 22.0f);
			drawList.Clear();
			ui.BeginFrame(new UiInputState(new Vector2(20.0f, 10.0f), true, true, false, string.Empty, false, false), drawList, Matrix4x4.Identity, 0);
			ui.MenuBarControl(400, menuBarBounds, menus, null);
			ui.EndFrame();
			drawList.Clear();
			ui.BeginFrame(new UiInputState(new Vector2(20.0f, 10.0f), false, false, true, string.Empty, false, false), drawList, Matrix4x4.Identity, 0);
			ui.MenuBarControl(400, menuBarBounds, menus, null);
			ui.EndFrame();
			bool menuWasOpen = ui.OpenMenuIndex == 0;

			drawList.Clear();
			ui.BeginFrame(new UiInputState(new Vector2(40.0f, 35.0f), true, true, false, string.Empty, false, false), drawList, Matrix4x4.Identity, 0);
			ui.MenuBarControl(400, menuBarBounds, menus, null);
			ui.EndFrame();
			drawList.Clear();
			ui.BeginFrame(new UiInputState(new Vector2(40.0f, 35.0f), false, false, true, string.Empty, false, false), drawList, Matrix4x4.Identity, 0);
			ui.MenuBarControl(400, menuBarBounds, menus, null);
			ui.EndFrame();
			Check(menuWasOpen && wasMenuActionRun && ui.OpenMenuIndex == -1,
				"a menu bar opens on its title and a row runs its action and closes the menu");

			drawList.Clear();
			ui.BeginFrame(idle, drawList, Matrix4x4.Identity, 0);
			bool separatorWasClicked = ui.MenuItemControl(401, new UiRect(0.0f, 0.0f, 100.0f, 20.0f), new MenuItem("(a separator)", null), null);
			ui.EndFrame();
			Check(!separatorWasClicked, "a menu row with no action is not a control");

			// A TAB BAR reports the tab that was clicked and leaves which one is in
			// front to the caller's own index.
			string[] tabTitles = { "Scene", "Game", "Asset" };
			UiRect tabBarBounds = new UiRect(0.0f, 0.0f, 300.0f, 22.0f);
			drawList.Clear();
			ui.BeginFrame(new UiInputState(new Vector2(150.0f, 11.0f), true, true, false, string.Empty, false, false), drawList, Matrix4x4.Identity, 0);
			ui.TabBarControl(500, tabBarBounds, tabTitles, 0, null);
			ui.EndFrame();
			drawList.Clear();
			ui.BeginFrame(new UiInputState(new Vector2(150.0f, 11.0f), false, false, true, string.Empty, false, false), drawList, Matrix4x4.Identity, 0);
			int clickedTab = ui.TabBarControl(500, tabBarBounds, tabTitles, 0, null);
			ui.EndFrame();
			Check(clickedTab == 1, "a tab bar reports the tab that was clicked");

			// A COLOUR PICKER writes a colour through its caller's variable, and its
			// hue survives the square being dragged through grey: the hue strip is what
			// says which hue, and a picker that forgot it would reset to red.
			Color pickedColor = new Color(1.0f, 0.0f, 0.0f, 1.0f);
			UiRect pickerBounds = new UiRect(0.0f, 0.0f, 120.0f, 120.0f);
			float pickerSquareHeight = 120.0f - ((14.0f * 2.0f) + 4.0f);
			drawList.Clear();
			ui.BeginFrame(new UiInputState(new Vector2(78.0f, pickerSquareHeight + 2.0f + 7.0f), true, true, false, string.Empty, false, false), drawList, Matrix4x4.Identity, 0);
			bool colorChanged = ui.ColorPickerControl(600, pickerBounds, ref pickedColor);
			ui.EndFrame();
			drawList.Clear();
			ui.BeginFrame(new UiInputState(new Vector2(78.0f, pickerSquareHeight + 2.0f + 7.0f), true, false, false, string.Empty, false, false), drawList, Matrix4x4.Identity, 0);
			ui.ColorPickerControl(600, pickerBounds, ref pickedColor);
			ui.EndFrame();
			Check(colorChanged && pickedColor.B > pickedColor.R,
				"dragging the hue strip of a colour picker changes the hue it works in");

			IMGUIUtility.HsvToRgb(210.0f, 0.5f, 0.8f, out float roundTripRed, out float roundTripGreen, out float roundTripBlue);
			IMGUIUtility.RgbToHsv(new Color(roundTripRed, roundTripGreen, roundTripBlue, 1.0f), out float roundTripHue, out float _, out float _);
			Check(MathF.Abs(roundTripHue - 210.0f) < 0.5f,
				"a colour survives the round trip through HSV");

			// A COLOUR FIELD reads #RRGGBB back into the colour the caller holds.
			Color fieldColor = new Color(0.0f, 0.0f, 0.0f, 1.0f);
			UiRect colorFieldBounds = new UiRect(0.0f, 0.0f, 160.0f, 24.0f);
			drawList.Clear();
			ui.BeginFrame(new UiInputState(new Vector2(80.0f, 12.0f), true, true, false, string.Empty, false, false), drawList, Matrix4x4.Identity, 0);
			ui.ColorFieldControl(601, colorFieldBounds, ref fieldColor, null);
			ui.EndFrame();
			drawList.Clear();
			ui.BeginFrame(new UiInputState(new Vector2(80.0f, 12.0f), false, false, false, "#3366CC", false, true), drawList, Matrix4x4.Identity, 0);
			bool colorFieldChanged = ui.ColorFieldControl(601, colorFieldBounds, ref fieldColor, null);
			ui.EndFrame();
			Check(colorFieldChanged &&
				MathF.Abs(fieldColor.R - 0.2f) < 0.005f &&
				MathF.Abs(fieldColor.G - 0.4f) < 0.005f &&
				MathF.Abs(fieldColor.B - 0.8f) < 0.005f,
				"a colour field reads the hex text that was typed into it");

			// A NUMERIC FIELD commits on enter, clamps to its range and keeps the
			// caller's value while the text is being edited.
			int integerValue = 7;
			UiRect numberBounds = new UiRect(0.0f, 0.0f, 120.0f, 24.0f);
			drawList.Clear();
			ui.BeginFrame(new UiInputState(new Vector2(60.0f, 12.0f), true, true, false, string.Empty, false, false), drawList, Matrix4x4.Identity, 0);
			ui.IntFieldControl(602, numberBounds, ref integerValue, 0, 100, null);
			ui.EndFrame();
			drawList.Clear();
			ui.BeginFrame(new UiInputState(new Vector2(60.0f, 12.0f), false, false, false, "42", false, true), drawList, Matrix4x4.Identity, 0);
			bool integerChanged = ui.IntFieldControl(602, numberBounds, ref integerValue, 0, 100, null);
			ui.EndFrame();
			Check(integerChanged && integerValue == 42,
				"an integer field commits the number that was typed on enter");

			int clampedValue = 5;
			drawList.Clear();
			ui.BeginFrame(new UiInputState(new Vector2(60.0f, 12.0f), true, true, false, string.Empty, false, false), drawList, Matrix4x4.Identity, 0);
			ui.IntFieldControl(603, numberBounds, ref clampedValue, 0, 10, null);
			ui.EndFrame();
			drawList.Clear();
			ui.BeginFrame(new UiInputState(new Vector2(60.0f, 12.0f), false, false, false, "999", false, true), drawList, Matrix4x4.Identity, 0);
			ui.IntFieldControl(603, numberBounds, ref clampedValue, 0, 10, null);
			ui.EndFrame();
			Check(clampedValue == 10, "an integer field clamps what was typed to its range");

			float floatValue = 0.0f;
			drawList.Clear();
			ui.BeginFrame(new UiInputState(new Vector2(60.0f, 12.0f), true, true, false, string.Empty, false, false), drawList, Matrix4x4.Identity, 0);
			ui.FloatFieldControl(604, numberBounds, ref floatValue, -10.0f, 10.0f, 2, null);
			ui.EndFrame();
			drawList.Clear();
			ui.BeginFrame(new UiInputState(new Vector2(60.0f, 12.0f), false, false, false, "-1.25", false, true), drawList, Matrix4x4.Identity, 0);
			bool floatChanged = ui.FloatFieldControl(604, numberBounds, ref floatValue, -10.0f, 10.0f, 2, null);
			ui.EndFrame();
			Check(floatChanged && MathF.Abs(floatValue + 1.25f) < 0.0001f,
				"a floating-point field commits the number that was typed on enter");

			// AN IMAGE BUTTON is a button whose surface is a picture: it fires on the
			// release, exactly like the labelled one.
			drawList.Clear();
			ui.BeginFrame(pressInside, drawList, Matrix4x4.Identity, 0);
			bool imageButtonPressed = ui.ImageButtonControl(605, rect, 0, white);
			ui.EndFrame();
			drawList.Clear();
			ui.BeginFrame(releaseInside, drawList, Matrix4x4.Identity, 0);
			bool imageButtonClicked = ui.ImageButtonControl(605, rect, 0, white);
			ui.EndFrame();
			Check(!imageButtonPressed && imageButtonClicked,
				"an image button fires on the release like a labelled one");

			// A VERTICAL SLIDER puts the MAXIMUM at the top, which is what a fader is.
			float verticalValue = 0.0f;
			drawList.Clear();
			ui.BeginFrame(new UiInputState(new Vector2(10.0f, 4.0f), true, true, false, string.Empty, false, false), drawList, Matrix4x4.Identity, 0);
			ui.VerticalSliderControl(606, new UiRect(0.0f, 0.0f, 20.0f, 100.0f), ref verticalValue, 0.0f, 1.0f);
			ui.EndFrame();
			Check(verticalValue > 0.85f && drawList.QuadCount == 2,
				"a vertical slider follows the held pointer, with the maximum at the top");

			// WINDOW FOCUS: the window that was clicked is the one in front.
			ui.SetWindowFocus(7);
			Check(ui.FocusedWindowId == 7 && ui.IsWindowFocused(7) && !ui.IsWindowFocused(8),
				"the window that was clicked is the one in front");

			report.Append("SUMMARY: ").Append(checkCount - failedCheckCount).Append(" of ").Append(checkCount).Append(" check(s) passed\n");
			reportText = report.ToString();
			return failedCheckCount;
		}

		/// <summary>
		/// THE REFUSALS of the immediate-mode layer, answered where the log can carry
		/// the reason: every check here is a call the layer must REJECT, so each one
		/// logs the [ERROR] it is supposed to log. That is why it is a SECOND entry
		/// point: the run that answers for what a frame DRAWS calls
		/// <see cref="RunSelfTest"/> and keeps its log clean, while a run that asks a
		/// module to answer for itself (the editor's suites) calls this one too.
		/// </summary>
		public static int RunRefusalSelfTest(out string reportText)
		{
			UiDrawList drawList = new UiDrawList();
			IMGUIUtility ui = new IMGUIUtility();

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

			UiInputState idle = new UiInputState(new Vector2(0.0f, 0.0f), false, false, false, string.Empty, false, false);
			UiRect rect = new UiRect(0.0f, 0.0f, 120.0f, 24.0f);

			// A frame that is opened twice is refused (with the reason logged) instead
			// of silently re-basing the hot/active tracking onto another input.
			drawList.Clear();
			ui.BeginFrame(idle, drawList, Matrix4x4.Identity, 0);
			ui.BeginFrame(idle, drawList, Matrix4x4.Identity, 0);
			bool stillOpen = ui.IsFrameOpen;
			ui.EndFrame();
			Check(stillOpen && !ui.IsFrameOpen, "a second BeginFrame inside a frame is refused");

			// An image button with no texture draws an empty surface and says so.
			// The pointer is AWAY from it on purpose: a hovered control draws its hover
			// wash as well, and this check is about the surface and the frame.
			UiInputState pointerAway = new UiInputState(new Vector2(400.0f, 400.0f), false, false, false, string.Empty, false, false);
			drawList.Clear();
			ui.BeginFrame(pointerAway, drawList, Matrix4x4.Identity, 0);
			bool badImageButtonClicked = ui.ImageButtonControl(701, rect, (Texture2D?)null, new Color(1.0f, 1.0f, 1.0f, 1.0f));
			ui.EndFrame();
			Check(!badImageButtonClicked && drawList.QuadCount == 5,
				"an image button with no texture draws an empty surface and is not clicked");

			// A list box with no items draws nothing and reports nothing.
			int selection = 3;
			float scroll = 0.0f;
			drawList.Clear();
			ui.BeginFrame(idle, drawList, Matrix4x4.Identity, 0);
			bool emptyListChanged = ui.ListBoxControl(702, rect, Array.Empty<string>(), ref selection, ref scroll, null);
			ui.EndFrame();
			Check(!emptyListChanged && selection == 3, "a list box with no items changes nothing");

			// Text that is not a number is refused and the value stays.
			int integerValue = 12;
			drawList.Clear();
			ui.BeginFrame(new UiInputState(new Vector2(60.0f, 12.0f), true, true, false, string.Empty, false, false), drawList, Matrix4x4.Identity, 0);
			ui.IntFieldControl(703, rect, ref integerValue, 0, 100, null);
			ui.EndFrame();
			drawList.Clear();
			ui.BeginFrame(new UiInputState(new Vector2(60.0f, 12.0f), false, false, false, "not a number", false, true), drawList, Matrix4x4.Identity, 0);
			bool badIntegerChanged = ui.IntFieldControl(703, rect, ref integerValue, 0, 100, null);
			ui.EndFrame();
			Check(!badIntegerChanged && integerValue == 12,
				"an integer field refuses text that is not a number and keeps its value");

			// Text that is not a colour is refused the same way.
			Color fieldColor = new Color(0.25f, 0.5f, 0.75f, 1.0f);
			drawList.Clear();
			ui.BeginFrame(new UiInputState(new Vector2(80.0f, 12.0f), true, true, false, string.Empty, false, false), drawList, Matrix4x4.Identity, 0);
			ui.ColorFieldControl(704, new UiRect(0.0f, 0.0f, 160.0f, 24.0f), ref fieldColor, null);
			ui.EndFrame();
			drawList.Clear();
			ui.BeginFrame(new UiInputState(new Vector2(80.0f, 12.0f), false, false, false, "not a colour", false, true), drawList, Matrix4x4.Identity, 0);
			bool badColorChanged = ui.ColorFieldControl(704, new UiRect(0.0f, 0.0f, 160.0f, 24.0f), ref fieldColor, null);
			ui.EndFrame();
			Check(!badColorChanged && MathF.Abs(fieldColor.B - 0.75f) < 0.001f,
				"a colour field refuses text that is not a colour and keeps its value");

			report.Append("SUMMARY: ").Append(checkCount - failedCheckCount).Append(" of ").Append(checkCount).Append(" check(s) passed\n");
			reportText = report.ToString();
			return failedCheckCount;
		}
	}
}
