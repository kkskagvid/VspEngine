using System;
using System.Collections.Generic;

using VspEngine.Rendering;
using VspEngine.UI;
using VspEngine.UI.IMGUI;

namespace VspEditor
{
	/// <summary>Which of a toolbar's three groups a control belongs to.</summary>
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
	/// THE STRIP IS THE DESIGN'S, in three sections: the tools at the left, the play
	/// controls centred (where the eye goes when something is running), and the view
	/// controls at the right. A tool is a MARK - the design draws tools as icons, not as
	/// words - while a control that names a state ("Grid", "Layout") is a word with a
	/// caret. Both are the same button underneath.
	///
	/// IT OWNS A TOGGLE GROUP, NOT THE ACTIONS. Every button hands its work to a
	/// callback the editor supplies, and a group of buttons that behave as ONE choice
	/// (the tools, the play state) is expressed as a SELECTED index the caller reads -
	/// so this class does not know what a transform tool is or what playing means.
	///
	/// A GROUP IS ALSO WHY THIS EXISTS AT ALL: a toolbar is where a person expects the
	/// buttons to look pressed when they are the current mode, which is one piece of
	/// state the immediate layer deliberately does not keep.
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

		// The design's measurements: a 30x26 square for a mark, a 1-pixel rule between
		// two groups with 5 pixels either side of it.
		private const float IconButtonWidth = 30.0f;
		private const float IconButtonHeight = 26.0f;
		private const float TextButtonInset = 9.0f;
		private const float CaretWidth = 12.0f;
		private const float ButtonGap = 1.0f;
		private const float GroupGap = 10.0f;
		private const float SeparatorWidth = 1.0f;
		private const float SeparatorMargin = 5.0f;
		private const float EdgePadding = 6.0f;

		/// <summary>One button of the strip.</summary>
		public sealed class ToolbarButton
		{
			public ToolbarButton(string label, Action action, string groupName, ToolbarSection section, EditorIcon icon)
			{
				Label = label ?? string.Empty;
				Action = action;
				GroupName = groupName ?? string.Empty;
				Section = section;
				Icon = icon;
			}

			/// <summary>What the button says (empty for a mark with no word).</summary>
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

			/// <summary>The mark it draws, or <see cref="EditorIcon.None" /> for a word.</summary>
			public EditorIcon Icon { get; }

			/// <summary>True draws the mark and no word; false draws the word.</summary>
			public bool IsIconOnly => Icon != EditorIcon.None && Label.Length == 0;

			/// <summary>True draws the design's caret after the word (a control that opens).</summary>
			public bool ShowCaret { get; set; }

			/// <summary>False draws it as unavailable and no press reaches it.</summary>
			public bool IsEnabled { get; set; } = true;

			/// <summary>
			/// What its label draws with when it is not selected. Null uses the ordinary
			/// text colour; the play control is the one that wants its own, because it is
			/// the control that starts something.
			/// </summary>
			public Color? LabelColor { get; set; }
		}

		/// <summary>One entry of the strip: a control or the rule that separates two groups.</summary>
		private readonly struct Entry
		{
			public Entry(ToolbarButton? button)
			{
				Button = button;
			}

			/// <summary>Null for a separator rule.</summary>
			public readonly ToolbarButton? Button;
			public bool IsSeparator => Button == null;
		}

		private readonly List<ToolbarButton> buttons = new List<ToolbarButton>();
		private readonly List<Entry> entries = new List<Entry>();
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
			ToolbarSection section = ToolbarSection.Left,
			EditorIcon icon = EditorIcon.None)
		{
			ToolbarButton button = new ToolbarButton(label, action, groupName, section, icon);
			buttons.Add(button);
			entries.Add(new Entry(button));
			return button;
		}

		/// <summary>A word with a caret after it: a control that names a state ("Layout").</summary>
		public ToolbarButton AddTextButton(string label, Action action, ToolbarSection section)
		{
			ToolbarButton button = AddButton(label, action, string.Empty, section);
			button.ShowCaret = true;
			return button;
		}

		/// <summary>
		/// The rule the design draws between two groups of the strip. It belongs to the
		/// SECTION OF THE BUTTON THAT FOLLOWS IT - the entries are walked in order, so a
		/// separator carries no section of its own and one at the very end of the strip
		/// falls into the right-hand section.
		/// </summary>
		public void AddSeparator() => entries.Add(new Entry(null));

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

			float buttonTop = bounds.Top + ((bounds.Height - IconButtonHeight) * 0.5f);

			// Each section is measured first, because the CENTRED one has to know its own
			// width before it can be placed - and the right one is placed from the right
			// edge inwards.
			float leftWidth = MeasureSection(font, ToolbarSection.Left);
			float centerWidth = MeasureSection(font, ToolbarSection.Center);
			float rightWidth = MeasureSection(font, ToolbarSection.Right);

			float leftStart = bounds.Left + EdgePadding;
			float centerStart = bounds.Left + MathF.Max(leftStart + leftWidth + 12.0f, (bounds.Width - centerWidth) * 0.5f);
			float rightStart = bounds.Right - EdgePadding - rightWidth;

			DrawSection(ui, font, bounds, leftStart, buttonTop, IconButtonHeight, ToolbarSection.Left, idBase);
			DrawSection(ui, font, bounds, centerStart, buttonTop, IconButtonHeight, ToolbarSection.Center, idBase);
			DrawSection(ui, font, bounds, rightStart, buttonTop, IconButtonHeight, ToolbarSection.Right, idBase);
			return bounds.Height;
		}

		/// <summary>
		/// Draws one section from a left edge, in the entry order, and stops when the
		/// strip has no room left - a control that would be drawn past the edge is not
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
			float entryLeft = startLeft;
			string previousGroup = string.Empty;
			bool isFirst = true;
			bool isFirstOfSection = true;

			for (int entryIndex = 0; entryIndex < entries.Count; ++entryIndex)
			{
				Entry entry = entries[entryIndex];
				if (entry.IsSeparator)
				{
					// A rule belongs to the section of the button that follows it. The one
					// at the very end of the strip would have no section, and is skipped.
					ToolbarSection separatorSection = NextButtonSection(entryIndex);
					if (separatorSection != section)
					{
						continue;
					}

					float separatorLeft = entryLeft + (isFirstOfSection ? 0.0f : SeparatorMargin);
					if (separatorLeft + SeparatorWidth > bounds.Right - EdgePadding)
					{
						break;
					}
					ui.Rectangle(
						new UiRect(separatorLeft, buttonTop + 3.0f, SeparatorWidth, MathF.Max(1.0f, buttonHeight - 6.0f)),
						EditorPalette.BorderSoft);
					entryLeft = separatorLeft + SeparatorWidth + SeparatorMargin;
					isFirstOfSection = false;
					isFirst = false;
					continue;
				}

				ToolbarButton button = entry.Button!;
				if (button.Section != section)
				{
					continue;
				}

				if (!isFirstOfSection && !isFirst)
				{
					entryLeft += GapBefore(previousGroup, button.GroupName);
				}
				isFirst = false;
				isFirstOfSection = false;
				previousGroup = button.GroupName;

				float buttonWidth = ButtonWidth(font, button);
				if (entryLeft + buttonWidth > bounds.Right - EdgePadding)
				{
					break;
				}

				UiRect buttonBounds = new UiRect(entryLeft, buttonTop, buttonWidth, buttonHeight);
				int id = idBase + buttons.IndexOf(button);
				bool wasClicked = ui.ButtonControl(id, buttonBounds, isEnabled: button.IsEnabled);

				bool isSelected = !string.IsNullOrEmpty(button.GroupName)
					&& GetSelectedIndex(button.GroupName) == buttons.IndexOf(button);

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

				Color labelColor = !button.IsEnabled
					? EditorPalette.TextFaint
					: (isSelected ? EditorPalette.TextBright : (button.LabelColor ?? EditorPalette.Text));

				if (button.Icon != EditorIcon.None)
				{
					EditorDraw.Icon(
						ui,
						button.Icon,
						new UiRect(
							buttonBounds.Left + ((buttonBounds.Width - EditorPalette.ToolIconSize) * 0.5f),
							buttonBounds.Top + ((buttonBounds.Height - EditorPalette.ToolIconSize) * 0.5f),
							EditorPalette.ToolIconSize,
							EditorPalette.ToolIconSize),
						labelColor);
				}
				else
				{
					float caretWidth = button.ShowCaret ? CaretWidth : 0.0f;
					EditorDraw.Text(
						ui,
						font,
						new UiRect(buttonBounds.Left + TextButtonInset, buttonBounds.Top, MathF.Max(0.0f, buttonBounds.Width - (TextButtonInset * 2.0f) - caretWidth), buttonBounds.Height),
						button.Label,
						labelColor);
					if (button.ShowCaret)
					{
						// The caret says the control opens something, which is the one
						// difference between a button and a menu.
						EditorDraw.Caret(ui, buttonBounds.Right - 14.0f, buttonBounds.Top + ((buttonBounds.Height - EditorPalette.IconSize) * 0.5f), true);
					}
				}

				++DrawnButtonCount;

				if (wasClicked && button.Action != NoAction)
				{
					// A group button SELECTS ITSELF before it acts, so a handler can read the new
					// mode off the toolbar rather than remembering it a second time.
					if (!string.IsNullOrEmpty(button.GroupName))
					{
						SetSelectedIndex(button.GroupName, buttons.IndexOf(button));
					}
					button.Action.Invoke();
				}

				entryLeft += buttonWidth + ButtonGap;
			}
		}

		/// <summary>The section of the next real button after an entry, which places a separator.</summary>
		private ToolbarSection NextButtonSection(int entryIndex)
		{
			for (int index = entryIndex + 1; index < entries.Count; ++index)
			{
				if (!entries[index].IsSeparator)
				{
					return entries[index].Button!.Section;
				}
			}
			return ToolbarSection.Right;
		}

		/// <summary>The width a section takes, using exactly the rule the drawing loop does.</summary>
		private float MeasureSection(Font? font, ToolbarSection section)
		{
			float width = 0.0f;
			string previousGroup = string.Empty;
			bool isFirst = true;

			for (int entryIndex = 0; entryIndex < entries.Count; ++entryIndex)
			{
				Entry entry = entries[entryIndex];
				if (entry.IsSeparator)
				{
					if (NextButtonSection(entryIndex) != section)
					{
						continue;
					}
					width += SeparatorWidth + (SeparatorMargin * 2.0f);
					isFirst = false;
					continue;
				}

				ToolbarButton button = entry.Button!;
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
			if (button.IsIconOnly)
			{
				return IconButtonWidth;
			}

			float width = EditorDraw.MeasureText(font, button.Label) + (TextButtonInset * 2.0f);
			return button.ShowCaret ? width + CaretWidth : width;
		}

		/// <summary>
		/// The gap before a button: wider between two GROUPS, which is the only thing
		/// that makes a strip of buttons readable.
		/// </summary>
		private static float GapBefore(string previousGroup, string groupName) =>
			string.Equals(previousGroup, groupName, StringComparison.Ordinal) ? 0.0f : GroupGap;
	}
}
