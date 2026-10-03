using System;
using System.Collections.Generic;

using VspEngine.Rendering;
using VspEngine.UI;
using VspEngine.UI.IMGUI;

namespace VspEditor
{
	/// <summary>Which of a toolbar's three groups a button belongs to.</summary>
	public enum ToolbarSection
	{
		/// <summary>The tools, at the left end.</summary>
		Left,

		/// <summary>The controls a person reaches for most, centred.</summary>
		Center,

		/// <summary>The view controls, at the right end.</summary>
		Right,
	}

	/// <summary>
	/// THE EDITOR'S TOOLBAR: the controls a person reaches for constantly, in one strip
	/// under the menu bar.
	///
	/// IT OWNS A TOGGLE GROUP, NOT THE ACTIONS. Every button hands its work to a
	/// callback the editor supplies, and a group of buttons that behave as ONE choice
	/// (the transform channel, the play state) is expressed as a SELECTED index the
	/// caller reads - so this class does not know what a transform tool is or what
	/// playing means.
	///
	/// A GROUP IS ALSO WHY THIS EXISTS AT ALL: a toolbar is where a person expects the
	/// buttons to look pressed when they are the current mode, which is one piece of
	/// state the immediate layer deliberately does not keep.
	///
	/// THREE SECTIONS. The strip is the design's: the tools at the left, the play
	/// controls centred (where the eye goes when something is running), and the view
	/// controls at the right. A section is a POSITION rather than a behaviour, so a
	/// button never has to know which one it is in.
	///
	/// Nothing throws: a group with no buttons, a disabled button and a toolbar with no
	/// room all draw what they can.
	/// </summary>
	public sealed class Toolbar
	{
		/// <summary>Height of the strip, in pixels.</summary>
		public const float BarHeight = EditorPalette.ToolbarHeight;

		/// <summary>The id the first button is submitted with; each one takes the next.</summary>
		public const int ButtonIdBase = 7600;

		/// <summary>
		/// The action a button that is NOT a control carries: a label in the strip.
		/// Comparing against it is how this class tells the two apart, so a button always
		/// HAS an action and a caller cannot forget to give it one.
		/// </summary>
		public static readonly Action NoAction = DoNothing;

		private static void DoNothing()
		{
		}

		private const float ButtonGap = 4.0f;
		private const float GroupGap = 14.0f;
		private const float EdgePadding = 8.0f;
		private const float MinimumButtonWidth = 46.0f;

		/// <summary>One button of the strip.</summary>
		public sealed class ToolbarButton
		{
			public ToolbarButton(string label, Action action, string groupName, ToolbarSection section)
			{
				Label = label ?? string.Empty;
				Action = action;
				GroupName = groupName ?? string.Empty;
				Section = section;
			}

			/// <summary>What the button says.</summary>
			public string Label { get; }

			/// <summary>
			/// What it does. An EMPTY delegate is a button that does nothing - a label in the
			/// strip - which is what makes it a different thing from a control.
			/// </summary>
			public Action Action { get; }

			/// <summary>
			/// Which mutually exclusive GROUP it belongs to. Buttons of one group behave as
			/// one choice: pressing one leaves the others unselected. An empty name means
			/// "no group" - a button that is simply pressed.
			/// </summary>
			public string GroupName { get; }

			/// <summary>Which end of the strip it sits at.</summary>
			public ToolbarSection Section { get; }

			/// <summary>False draws it as unavailable and no press reaches it.</summary>
			public bool IsEnabled { get; set; } = true;

			/// <summary>
			/// What its label draws with when it is not selected. Null uses the ordinary
			/// text colour; the play control is the one that wants its own, because it is
			/// the control that starts something.
			/// </summary>
			public Color? LabelColor { get; set; }
		}

		private readonly List<ToolbarButton> buttons = new List<ToolbarButton>();
		private readonly Dictionary<string, int> selectedIndexByGroup = new Dictionary<string, int>();

		/// <summary>The buttons, in the order they appear across the strip.</summary>
		public IReadOnlyList<ToolbarButton> Buttons => buttons;

		/// <summary>Buttons the strip drew on the last frame.</summary>
		public int DrawnButtonCount { get; private set; }

		/// <summary>Adds a button and returns it, so a caller can fill it as it builds.</summary>
		public ToolbarButton AddButton(
			string label,
			Action action,
			string groupName = "",
			ToolbarSection section = ToolbarSection.Left)
		{
			ToolbarButton button = new ToolbarButton(label, action, groupName, section);
			buttons.Add(button);
			return button;
		}

		/// <summary>
		/// Which button of a group is currently SELECTED (-1 while none is). The caller
		/// reads it to know the mode, and writes it to set the mode from code - which is
		/// how a keyboard shortcut and a click reach the same state.
		/// </summary>
		public int GetSelectedIndex(string groupName) =>
			selectedIndexByGroup.TryGetValue(groupName ?? string.Empty, out int index) ? index : -1;

		/// <summary>Selects one button of a group by its index in <see cref="Buttons" />.</summary>
		public void SetSelectedIndex(string groupName, int buttonIndex)
		{
			selectedIndexByGroup[groupName ?? string.Empty] = buttonIndex;
		}

		/// <summary>
		/// Draws the strip inside <paramref name="bounds" /> and returns its height. A
		/// button is submitted with an id derived from its place, so two toolbars in one
		/// frame never share one.
		/// </summary>
		public float Draw(ImmediateUi ui, Font? font, UiRect bounds, int idBase)
		{
			DrawnButtonCount = 0;
			if (ui == null || !ui.IsFrameOpen || bounds.Width <= 0.0f || bounds.Height <= 0.0f)
			{
				return 0.0f;
			}

			ui.Rectangle(bounds, EditorPalette.HeaderBackground);
			ui.Rectangle(
				new UiRect(bounds.Left, bounds.Bottom - ui.Theme.LineThickness, bounds.Width, ui.Theme.LineThickness),
				EditorPalette.Border);

			float buttonTop = bounds.Top + 4.0f;
			float buttonHeight = bounds.Height - 8.0f;

			// Each section is measured first, because the CENTRED one has to know its own
			// width before it can be placed - and the right one is placed from the right
			// edge inwards.
			float leftWidth = MeasureSection(font, ToolbarSection.Left);
			float centerWidth = MeasureSection(font, ToolbarSection.Center);
			float rightWidth = MeasureSection(font, ToolbarSection.Right);

			float leftStart = bounds.Left + EdgePadding;
			float centerStart = bounds.Left + MathF.Max(leftStart + leftWidth + 12.0f, (bounds.Width - centerWidth) * 0.5f);
			float rightStart = bounds.Right - EdgePadding - rightWidth;

			DrawSection(ui, font, bounds, leftStart, buttonTop, buttonHeight, ToolbarSection.Left, idBase);
			DrawSection(ui, font, bounds, centerStart, buttonTop, buttonHeight, ToolbarSection.Center, idBase);
			DrawSection(ui, font, bounds, rightStart, buttonTop, buttonHeight, ToolbarSection.Right, idBase);
			return bounds.Height;
		}

		/// <summary>
		/// Draws one section from a left edge, in the button order, and stops when the
		/// strip has no room left - a button that would be drawn past the edge is not
		/// drawn at all, which is what keeps a narrow toolbar readable instead of clipped.
		/// </summary>
		private void DrawSection(
			ImmediateUi ui,
			Font? font,
			UiRect bounds,
			float startLeft,
			float buttonTop,
			float buttonHeight,
			ToolbarSection section,
			int idBase)
		{
			float buttonLeft = startLeft;
			string previousGroup = string.Empty;
			bool isFirst = true;

			for (int buttonIndex = 0; buttonIndex < buttons.Count; ++buttonIndex)
			{
				ToolbarButton button = buttons[buttonIndex];
				if (button.Section != section)
				{
					continue;
				}

				if (!isFirst)
				{
					buttonLeft += GapBefore(previousGroup, button.GroupName);
				}
				isFirst = false;
				previousGroup = button.GroupName;

				float buttonWidth = ButtonWidth(font, button);
				if (buttonLeft + buttonWidth > bounds.Right - EdgePadding)
				{
					break;
				}

				UiRect buttonBounds = new UiRect(buttonLeft, buttonTop, buttonWidth, buttonHeight);
				int id = idBase + buttonIndex;
				bool wasClicked = ui.ButtonControl(id, buttonBounds, isEnabled: button.IsEnabled);

				bool isSelected = !string.IsNullOrEmpty(button.GroupName)
					&& GetSelectedIndex(button.GroupName) == buttonIndex;

				// The editor's own surface over the control's: what a person sees is the
				// design's fill, and the SELECTED member of a group is what carries the
				// accent - which is what makes "the current mode" visible at a glance.
				if (isSelected)
				{
					ui.Rectangle(buttonBounds, EditorPalette.Selection);
				}
				else if (ui.HotId == id)
				{
					ui.Rectangle(buttonBounds, EditorPalette.Hover);
				}
				else
				{
					ui.Rectangle(buttonBounds, EditorPalette.HeaderBackground);
				}

				EditorDraw.Text(
					ui,
					font,
					buttonBounds,
					button.Label,
					!button.IsEnabled
						? EditorPalette.TextFaint
						: (isSelected ? EditorPalette.TextBright : (button.LabelColor ?? EditorPalette.Text)));
				++DrawnButtonCount;

				if (wasClicked && button.Action != NoAction)
				{
					// A group button SELECTS ITSELF before it acts, so a handler can read the new
					// mode off the toolbar rather than remembering it a second time.
					if (!string.IsNullOrEmpty(button.GroupName))
					{
						SetSelectedIndex(button.GroupName, buttonIndex);
					}
					button.Action.Invoke();
				}

				buttonLeft += buttonWidth + ButtonGap;
			}
		}

		/// <summary>The width a section takes, using exactly the rule the drawing loop does.</summary>
		private float MeasureSection(Font? font, ToolbarSection section)
		{
			float width = 0.0f;
			string previousGroup = string.Empty;
			bool isFirst = true;

			for (int buttonIndex = 0; buttonIndex < buttons.Count; ++buttonIndex)
			{
				ToolbarButton button = buttons[buttonIndex];
				if (button.Section != section)
				{
					continue;
				}

				if (!isFirst)
				{
					width += GapBefore(previousGroup, button.GroupName);
				}
				isFirst = false;
				previousGroup = button.GroupName;
				width += ButtonWidth(font, button) + ButtonGap;
			}

			return width > 0.0f ? width - ButtonGap : 0.0f;
		}

		private static float ButtonWidth(Font? font, ToolbarButton button)
		{
			float width = EditorDraw.MeasureText(font, button.Label) + 22.0f;
			return width < MinimumButtonWidth ? MinimumButtonWidth : width;
		}

		/// <summary>
		/// The gap before a button: wider between two GROUPS, which is the only thing
		/// that makes a strip of buttons readable.
		/// </summary>
		private static float GapBefore(string previousGroup, string groupName) =>
			string.Equals(previousGroup, groupName, StringComparison.Ordinal) ? 0.0f : GroupGap;
	}
}
