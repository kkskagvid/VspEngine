using System;
using System.Collections.Generic;

using VspEngine.Rendering;

namespace VspEngine.UI.IMGUI
{
	/// <summary>
	/// THE LIST BOX: a column of selectable rows inside a rectangle, with the
	/// scrollbar it needs when the rows do not fit.
	///
	/// IT OWNS THE SCROLL AND NOT THE SELECTION: what is selected is the caller's
	/// index (written back through `ref`) and what is scrolled to is the caller's
	/// offset, because immediate mode keeps nothing between frames. The wheel over
	/// the list scrolls it and dragging the scrollbar scrolls it, and both write the
	/// same number - there is one scroll position, not two.
	///
	/// A click selects the ROW the press started on, so a drag that ends over
	/// another row does not move the selection (the same rule a button follows).
	/// </summary>
	public sealed partial class IMGUIUtility
	{
		/// <summary>Height one row of a list box takes when the caller names none.</summary>
		public float ListRowHeight { get; set; } = 20.0f;

		// The row a press started on, per list: the selection is decided by where the
		// press BEGAN, which is what makes a drag off the row not select another one.
		private int listDragId = InvalidId;
		private int listDragRowIndex = -1;

		/// <summary>
		/// Draws the list and reports whether the SELECTION changed this frame.
		/// `selectedIndex` is -1 for "nothing selected"; `scroll` is the first visible
		/// row's offset in pixels (clamped to what the content allows).
		/// </summary>
		public bool ListBoxControl(
			int id,
			UiRect bounds,
			IReadOnlyList<string> items,
			ref int selectedIndex,
			ref float scroll,
			Font? font = null,
			float rowHeight = 0.0f,
			bool isEnabled = true)
		{
			float usedRowHeight = rowHeight > 0.0f ? rowHeight : ListRowHeight;
			if (items == null || bounds.Width <= 0.0f || bounds.Height <= 0.0f || usedRowHeight <= 0.0f)
			{
				return false;
			}

			float contentHeight = items.Count * usedRowHeight;
			float maximumScroll = MathF.Max(0.0f, contentHeight - bounds.Height);
			bool needsScrollbar = maximumScroll > 0.0f;
			float rowsWidth = needsScrollbar ? MathF.Max(0.0f, bounds.Width - ScrollbarThickness - 2.0f) : bounds.Width;

			// THE WHEEL SCROLLS THE LIST THE POINTER IS OVER, and nothing else: two
			// lists side by side must not both move when the pointer is over one.
			if (isEnabled && IsPointerOver(bounds, isEnabled) && input.ScrollDelta.Y != 0.0f)
			{
				scroll -= input.ScrollDelta.Y * usedRowHeight;
			}
			scroll = Math.Clamp(scroll, 0.0f, maximumScroll);

			bool isHovered = UpdateInteraction(id, new UiRect(bounds.Left, bounds.Top, rowsWidth, bounds.Height), isEnabled, out bool isPressed);
			if (isPressed && input.WasMouseButtonPressed)
			{
				listDragId = id;
				listDragRowIndex = GetListRowAt(bounds, usedRowHeight, scroll, input.MousePosition);
			}

			bool wasSelectionChanged = false;
			if (listDragId == id && input.WasMouseButtonReleased)
			{
				if (isHovered && listDragRowIndex >= 0 && listDragRowIndex < items.Count &&
					listDragRowIndex != selectedIndex)
				{
					selectedIndex = listDragRowIndex;
					wasSelectionChanged = true;
					RaiseValueEvent(id, UiValueEventKind.Selection, selectedIndex, false);
				}

				RaisePointerEvent(id, UiPointerEventKind.Up);
				activeId = InvalidId;
				isDraggingActive = false;
				listDragId = InvalidId;
				listDragRowIndex = -1;
			}

			Rectangle(bounds, theme.SurfacePressedColor);

			// THE ROWS ARE DRAWN FROM THE FIRST VISIBLE ONE: a list of a thousand items
			// costs what fits on screen, because nothing outside the rectangle is drawn.
			int firstVisibleRow = Math.Max(0, (int)MathF.Floor(scroll / usedRowHeight));
			int rowCount = (int)MathF.Ceiling(bounds.Height / usedRowHeight) + 1;
			for (int rowOffset = 0; rowOffset <= rowCount; ++rowOffset)
			{
				int rowIndex = firstVisibleRow + rowOffset;
				if (rowIndex >= items.Count)
				{
					break;
				}

				float rowTop = bounds.Top + (rowIndex * usedRowHeight) - scroll;
				if (rowTop + usedRowHeight <= bounds.Top || rowTop >= bounds.Bottom)
				{
					continue;
				}

				UiRect rowBounds = new UiRect(bounds.Left + 1.0f, rowTop, MathF.Max(0.0f, rowsWidth - 2.0f), usedRowHeight);
				bool isSelectedRow = rowIndex == selectedIndex;
				bool isHoveredRow = isEnabled && isHovered && listDragRowIndex < 0 &&
					rowBounds.Contains(input.MousePosition);

				Color rowColor = isSelectedRow
					? theme.AccentMutedColor
					: (isHoveredRow ? theme.SurfaceHoverColor : theme.PanelColor);
				Rectangle(rowBounds, rowColor);

				if (font != null && font.IsValid)
				{
					float textTop = rowBounds.Top + MathF.Max(0.0f, (rowBounds.Height - font.LineHeight) * 0.5f);
					Label(font, Ellipsize(font, items[rowIndex], MathF.Max(0.0f, rowBounds.Width - (theme.ControlPaddingX * 2.0f))),
						new System.Numerics.Vector2(rowBounds.Left + theme.ControlPaddingX, textTop),
						!isEnabled ? theme.TextDisabledColor : (isSelectedRow ? theme.TextColor : theme.TextMutedColor));
				}
			}

			Border(bounds, theme.BorderColor, theme.LineThickness);

			if (needsScrollbar)
			{
				float scrollbarValue = maximumScroll > 0.0f ? Math.Clamp(scroll / maximumScroll, 0.0f, 1.0f) : 0.0f;
				float thumbFraction = Math.Clamp(bounds.Height / contentHeight, 0.05f, 1.0f);
				UiRect scrollbarBounds = new UiRect(bounds.Right - ScrollbarThickness, bounds.Top, ScrollbarThickness, bounds.Height);
				// The bar is a widget of its own: it takes its own id (the caller's plus
				// one) so a press on the bar is never a press on a row.
				if (ScrollbarControl(id + 1, scrollbarBounds, ref scrollbarValue, thumbFraction, UiScrollbarAxis.Vertical, isEnabled))
				{
					// The bar reports 0..1 and the list stores pixels: the conversion is
					// here, in one place, so the two can never disagree.
					scroll = Math.Clamp(scrollbarValue * maximumScroll, 0.0f, maximumScroll);
				}
			}

			return wasSelectionChanged;
		}

		/// <summary>The row a pointer position is over, or -1 when it is over none.</summary>
		private int GetListRowAt(UiRect bounds, float rowHeight, float scroll, System.Numerics.Vector2 pointerPosition)
		{
			if (!bounds.Contains(pointerPosition))
			{
				return -1;
			}

			return (int)MathF.Floor((pointerPosition.Y - bounds.Top + scroll) / rowHeight);
		}
	}
}
