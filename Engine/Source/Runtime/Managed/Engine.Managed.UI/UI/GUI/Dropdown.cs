using System;
using System.Collections.Generic;
using System.Numerics;
using VspEngine.Rendering;

namespace VspEngine.UI
{
	/// <summary>
	/// A drop-down: a header that shows the current choice and, while it is open,
	/// one row per option underneath it.
	///
	/// The header IS a <see cref="Button"/>, so opening and closing it follows the
	/// convention every other control does (a click fires on release, and a press
	/// that wanders away is a drag, not a click). The rows are children of the
	/// drop-down, which is what makes them hit-test and hover correctly even though
	/// they are drawn BELOW the element's own rectangle.
	///
	/// THE ROWS ARE CHILDREN, NOT AN OVERLAY. The framework draws a subtree in
	/// order, so a sibling of the drop-down that was added AFTER it is drawn on
	/// top of an open list. Add the drop-down after the elements it must cover
	/// (or give it the whole panel) until the framework grows a real overlay
	/// layer - this is a limitation of the current design, not a promise.
	///
	/// An option is a TRANSLATION KEY, like a button's label: a drop-down lists
	/// interface text (a quality level, a locale), not user data.
	/// </summary>
	public class Dropdown : UiElement
	{
		private readonly Button header;
		private readonly List<Image> optionRows = new List<Image>();
		private readonly List<Text> optionLabels = new List<Text>();
		private readonly List<string> optionKeys = new List<string>();

		private string placeholderKey = string.Empty;
		private int selectedIndex = -1;
		private bool isExpanded;

		public Dropdown()
			: this(Array.Empty<string>(), string.Empty)
		{
		}

		public Dropdown(IReadOnlyList<string> optionTranslationKeys, string placeholderTranslationKey = "")
		{
			Name = "Dropdown";

			header = new Button(placeholderTranslationKey)
			{
				Name = "DropdownHeader",
				ShowPressAccent = false,
			};
			header.Clicked += OnHeaderClicked;
			AddChild(header);

			placeholderKey = placeholderTranslationKey;
			SetOptions(optionTranslationKeys);
		}

		/// <summary>Raised when the selected option changes.</summary>
		public event Action<Dropdown>? SelectionChanged;

		/// <summary>Raised when the list opens or closes.</summary>
		public event Action<Dropdown>? ExpandedChanged;

		/// <summary>True while the list of options is open.</summary>
		public bool IsExpanded => isExpanded;

		/// <summary>Index of the selected option, or -1 while nothing is selected.</summary>
		public int SelectedIndex
		{
			get => selectedIndex;
			set
			{
				int clamped = (value < 0 || value >= optionKeys.Count) ? -1 : value;
				if (clamped == selectedIndex)
				{
					return;
				}
				selectedIndex = clamped;
				SelectionChanged?.Invoke(this);
			}
		}

		/// <summary>Translation key of the selected option; empty while none is.</summary>
		public string SelectedOptionKey =>
			(selectedIndex >= 0 && selectedIndex < optionKeys.Count) ? optionKeys[selectedIndex] : string.Empty;

		/// <summary>Opens or closes the list.</summary>
		public void SetExpanded(bool expanded)
		{
			if (isExpanded == expanded)
			{
				return;
			}
			isExpanded = expanded;
			ExpandedChanged?.Invoke(this);
		}

		/// <summary>
		/// Replaces the options. A selection that still names one of the new options
		/// is kept; otherwise the drop-down goes back to its placeholder.
		/// </summary>
		public void SetOptions(IReadOnlyList<string> optionTranslationKeys)
		{
			string previousKey = SelectedOptionKey;

			// Only the rows are rebuilt: the header is not an option and stays.
			for (int index = 0; index < optionRows.Count; ++index)
			{
				RemoveChild(optionRows[index]);
			}

			optionRows.Clear();
			optionLabels.Clear();
			optionKeys.Clear();
			isExpanded = false;

			for (int index = 0; index < optionTranslationKeys.Count; ++index)
			{
				Image row = new Image { Name = "DropdownOptionRow", IsVisible = false };
				Text label = new Text
				{
					Name = "DropdownOptionLabel",
					Alignment = UiTextAlignment.Left,
					VerticalAlignment = UiTextVerticalAlignment.Middle,
					TranslationKey = optionTranslationKeys[index],
				};
				row.AddChild(label);
				AddChild(row);

				optionRows.Add(row);
				optionLabels.Add(label);
				optionKeys.Add(optionTranslationKeys[index]);
			}

			selectedIndex = optionKeys.IndexOf(previousKey);
		}

		protected override void OnUpdate(UiInputState input, UiTheme theme)
		{
			// The header is the element's own rectangle; the rows stack beneath it,
			// each one control-height tall, which is why the caller sizes the
			// drop-down to ONE row and gets the list for free.
			float rowHeight = Bounds.Height;

			header.Bounds = new UiRect(0.0f, 0.0f, Bounds.Width, rowHeight);
			header.TranslationKey = (selectedIndex >= 0 && selectedIndex < optionKeys.Count) ? optionKeys[selectedIndex] : placeholderKey;
			header.Literal = string.Empty;

			float labelWidth = MathF.Max(0.0f, Bounds.Width - (theme.ControlPaddingX * 2.0f));

			for (int index = 0; index < optionRows.Count; ++index)
			{
				Image row = optionRows[index];
				row.IsVisible = isExpanded;
				row.Bounds = new UiRect(0.0f, rowHeight * (index + 1), Bounds.Width, rowHeight);
				row.Color = row.IsHovered ? theme.SurfaceHoverColor : theme.SurfaceColor;

				Text label = optionLabels[index];
				label.Bounds = new UiRect(theme.ControlPaddingX, 0.0f, labelWidth, rowHeight);
				label.Color = IsEnabled ? theme.TextColor : theme.TextDisabledColor;

				if (isExpanded && row.IsHovered && input.WasMouseButtonReleased)
				{
					SelectedIndex = index;
					SetExpanded(false);
				}
			}
		}

		private void OnHeaderClicked(Button button)
		{
			if (!IsEnabled)
			{
				return;
			}
			SetExpanded(!isExpanded);
		}
	}
}
