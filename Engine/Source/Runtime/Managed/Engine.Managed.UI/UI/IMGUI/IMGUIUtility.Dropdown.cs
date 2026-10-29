using System;
using System.Collections.Generic;

using VspEngine.Rendering;

namespace VspEngine.UI.IMGUI
{
	/// <summary>
	/// THE DROP-DOWN BOX: a header that shows the current choice and an open list of
	/// the other choices.
	///
	/// THE OPEN STATE IS THE ONLY STATE, and it is one id for the whole layer: two
	/// open lists over one another would be two menus with neither in front, so
	/// opening one CLOSES whatever was open.
	///
	/// THE OPEN LIST IS DRAWN AFTER THE HEADER, in the frame's own order, which is
	/// what puts it over the controls below it - and the caller therefore adds the
	/// drop-down after the elements its open list must cover, exactly like the
	/// retained-mode Dropdown documents.
	/// </summary>
	public sealed partial class IMGUIUtility
	{
		/// <summary>Height of a drop-down row when the caller names none.</summary>
		public float DropdownRowHeight { get; set; } = 20.0f;

		// Which drop-down is open (InvalidId when none) and the row the pointer is
		// over, so the open list can be hovered and picked.
		private int openDropdownId = InvalidId;

		/// <summary>
		/// Draws the drop-down and reports whether the SELECTION changed this frame.
		/// `selectedIndex` is -1 for "nothing chosen"; the header then shows
		/// `placeholder`.
		/// </summary>
		public bool DropdownControl(
			int id,
			UiRect bounds,
			IReadOnlyList<string> options,
			ref int selectedIndex,
			Font? font = null,
			string placeholder = "",
			bool isEnabled = true)
		{
			if (options == null || bounds.Width <= 0.0f || bounds.Height <= 0.0f)
			{
				return false;
			}

			bool isOpen = openDropdownId == id;
			bool isHovered = UpdateInteraction(id, bounds, isEnabled, out bool isPressed);
			bool wasClicked = CompleteClick(id, isHovered, isPressed);

			// A PRESS ANYWHERE ELSE CLOSES THE LIST: it is the same rule a menu
			// follows, and it is what keeps an open list from outliving the gesture
			// that opened it.
			if (input.WasMouseButtonPressed && !bounds.Contains(input.MousePosition) && !IsPointerOverOpenDropdownRows(id, bounds, options.Count))
			{
				openDropdownId = InvalidId;
				isOpen = false;
			}

			if (wasClicked && isEnabled)
			{
				openDropdownId = isOpen ? InvalidId : id;
				isOpen = openDropdownId == id;
			}

			string headerText = (selectedIndex >= 0 && selectedIndex < options.Count)
				? options[selectedIndex]
				: placeholder;
			if (string.IsNullOrEmpty(headerText))
			{
				headerText = "-";
			}

			Color headerColor = ResolveSurfaceColor(isEnabled, isHovered, isPressed || isOpen);
			Rectangle(bounds, headerColor);
			Border(bounds, isOpen ? theme.AccentColor : theme.BorderColor, theme.LineThickness);

			if (font != null && font.IsValid)
			{
				float textTop = bounds.Top + MathF.Max(0.0f, (bounds.Height - font.LineHeight) * 0.5f);
				Label(font, Ellipsize(font, headerText, MathF.Max(0.0f, bounds.Width - (theme.ControlPaddingX * 2.0f) - 12.0f)),
					new System.Numerics.Vector2(bounds.Left + theme.ControlPaddingX, textTop),
					isEnabled ? theme.TextColor : theme.TextDisabledColor);
			}

			// The caret says the control opens, which is the whole visual difference
			// between a drop-down and a button.
			DrawDropdownCaret(bounds, isEnabled);

			if (!isOpen)
			{
				return false;
			}

			bool wasSelectionChanged = false;
			float rowHeight = DropdownRowHeight;
			UiRect listBounds = new UiRect(bounds.Left, bounds.Bottom, bounds.Width, options.Count * rowHeight);
			Rectangle(listBounds, theme.PanelColor);
			Border(listBounds, theme.BorderColor, theme.LineThickness);

			for (int optionIndex = 0; optionIndex < options.Count; ++optionIndex)
			{
				UiRect rowBounds = new UiRect(listBounds.Left + 1.0f, listBounds.Top + (optionIndex * rowHeight),
					MathF.Max(0.0f, listBounds.Width - 2.0f), rowHeight);
				int rowId = id + 1 + optionIndex;
				bool isRowHovered = UpdateInteraction(rowId, rowBounds, isEnabled, out bool isRowPressed);
				bool isRowSelected = optionIndex == selectedIndex;

				Color rowColor = isRowSelected
					? theme.AccentMutedColor
					: (isRowHovered ? theme.SurfaceHoverColor : theme.PanelColor);
				Rectangle(rowBounds, rowColor);

				if (font != null && font.IsValid)
				{
					float textTop = rowBounds.Top + MathF.Max(0.0f, (rowBounds.Height - font.LineHeight) * 0.5f);
					Label(font, Ellipsize(font, options[optionIndex], MathF.Max(0.0f, rowBounds.Width - (theme.ControlPaddingX * 2.0f))),
						new System.Numerics.Vector2(rowBounds.Left + theme.ControlPaddingX, textTop),
						isEnabled ? theme.TextColor : theme.TextDisabledColor);
				}

				if (CompleteClick(rowId, isRowHovered, isRowPressed) && isEnabled && optionIndex != selectedIndex)
				{
					selectedIndex = optionIndex;
					wasSelectionChanged = true;
					RaiseValueEvent(id, UiValueEventKind.Selection, selectedIndex, false);
					openDropdownId = InvalidId;
				}
			}

			return wasSelectionChanged;
		}

		/// <summary>True while the pointer is over the rows the OPEN list of this drop-down drew.</summary>
		private bool IsPointerOverOpenDropdownRows(int id, UiRect bounds, int optionCount)
		{
			if (openDropdownId != id)
			{
				return false;
			}

			UiRect listBounds = new UiRect(bounds.Left, bounds.Bottom, bounds.Width, optionCount * DropdownRowHeight);
			return listBounds.Contains(input.MousePosition);
		}

		/// <summary>The little triangle that says a control opens onto a list.</summary>
		private void DrawDropdownCaret(UiRect bounds, bool isEnabled)
		{
			Color caretColor = isEnabled ? theme.TextMutedColor : theme.TextDisabledColor;
			float centreX = bounds.Right - 12.0f;
			float centreY = bounds.Center.Y;
			for (int step = 0; step < 4; ++step)
			{
				float halfWidth = 4.0f - step;
				Rectangle(new UiRect(centreX - halfWidth, centreY - 2.0f + step, halfWidth * 2.0f, 1.0f), caretColor);
			}
		}
	}
}
