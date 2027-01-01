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
	/// Open lists are collected separately and appended at EndFrame, above every control.
	/// </summary>
	public sealed partial class IMGUIUtility
	{
		/// <summary>Height of a drop-down row when the caller names none.</summary>
		public float DropdownRowHeight { get; set; } = 20.0f;

		// Which drop-down is open (InvalidId when none) and the row the pointer is
		// over, so the open list can be hovered and picked.
		private int openDropdownId = InvalidId;
		private readonly UiDrawList m_pPopupDrawList = new UiDrawList();
		private UiRect m_pPopupBounds;
		private bool m_bRenderingPopup;
		private bool m_bPopupSubmitted;
		public bool IsPopupOpen => openDropdownId != InvalidId;
		private bool IsPopupBlockingPointer => IsPopupOpen && !m_bRenderingPopup && m_pPopupBounds.Contains(input.MousePosition);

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
			if (isOpen && input.WasMouseButtonPressed && !bounds.Contains(input.MousePosition) && !m_pPopupBounds.Contains(input.MousePosition))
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

			m_bPopupSubmitted = true;
			bool wasSelectionChanged = false;
			float rowHeight = DropdownRowHeight;
			float fListHeight = options.Count * rowHeight;
			float fViewportHeight = Math.Abs(projection.M22) > 0 ? 2 / Math.Abs(projection.M22) : 0;
			float fListTop = fViewportHeight > 32 && bounds.Bottom + fListHeight > fViewportHeight ? Math.Max(0, bounds.Top - fListHeight) : bounds.Bottom;
			UiRect listBounds = new UiRect(bounds.Left, fListTop, bounds.Width, fListHeight);
			m_pPopupBounds = listBounds;
			UiDrawList? pParentDrawList = drawList;
			drawList = m_pPopupDrawList;
			m_bRenderingPopup = true;
			Rectangle(new UiRect(listBounds.Left + 3.0f, listBounds.Top + 3.0f, listBounds.Width, listBounds.Height), theme.ShadowColor);
			Rectangle(listBounds, theme.PanelColor);
			Border(listBounds, theme.BorderColor, theme.LineThickness);

			for (int optionIndex = 0; optionIndex < options.Count; ++optionIndex)
			{
				UiRect rowBounds = new UiRect(listBounds.Left + 1.0f, listBounds.Top + (optionIndex * rowHeight),
					MathF.Max(0.0f, listBounds.Width - 2.0f), rowHeight);
				int rowId = unchecked(-1000000000 - ((id * 397) ^ optionIndex));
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
						isEnabled ? (isRowSelected ? theme.TextOnAccentColor : theme.TextColor) : theme.TextDisabledColor);
				}

				if (CompleteClick(rowId, isRowHovered, isRowPressed) && isEnabled)
				{
					wasSelectionChanged = optionIndex != selectedIndex;
					selectedIndex = optionIndex;
					if (wasSelectionChanged) RaiseValueEvent(id, UiValueEventKind.Selection, selectedIndex, false);
					openDropdownId = InvalidId;
				}
			}

			m_bRenderingPopup = false;
			drawList = pParentDrawList;
			return wasSelectionChanged;
		}

		/// <summary>The little triangle that says a control opens onto a list.</summary>
		private void DrawDropdownCaret(UiRect bounds, bool isEnabled)
		{
			Color caretColor = isEnabled ? theme.TextMutedColor : theme.TextDisabledColor;
			float centreX = bounds.Right - 12.0f;
			float centreY = bounds.Center.Y;
			Chevron(new UiRect(centreX - 5.0f, centreY - 5.0f, 10.0f, 10.0f), true, caretColor);
		}
	}
}
