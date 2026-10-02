using System.Numerics;
using VspEngine.UI;
using VspEngine.UI.IMGUI;

namespace VspEngine.Editor
{
	/// <summary>
	/// THE SHARED SHAPE OF THE EDITOR'S VIEWS.
	///
	/// A view is a title bar and a column of rows inside a rectangle; what each row
	/// MEANS is the view's own business. Keeping the frame, the row and the field
	/// row here is what makes the three views look like one editor, and it is also
	/// why they are cheap: the editor draws through the IMMEDIATE-MODE layer
	/// (<see cref="ImmediateUi"/>), so a row exists for exactly as long as this
	/// frame's call to draw it, and nothing is created or freed between frames.
	/// </summary>
	internal abstract class EditorPanel
	{
		protected const float TitleHeight = 24.0f;
		protected const float RowHeight = 22.0f;

		// Where a field's VALUE starts: far enough right that a field name stays on
		// one line, close enough that a value is still readable.
		protected const float FieldNameWidth = 110.0f;

		/// <summary>The area inside the title bar, with a margin on every side.</summary>
		protected static UiRect GetContentBounds(UiRect bounds) =>
			new UiRect(
				bounds.Left + 6.0f,
				bounds.Top + TitleHeight + 6.0f,
				bounds.Width - 12.0f,
				bounds.Height - TitleHeight - 12.0f);

		/// <summary>The panel itself: a background, a title bar and a hairline border.</summary>
		protected static void DrawFrame(ImmediateUi ui, UiRect bounds, Font? font, string title)
		{
			ui.Rectangle(bounds, ui.Theme.PanelColor);

			UiRect titleBounds = new UiRect(bounds.Left, bounds.Top, bounds.Width, TitleHeight);
			ui.Rectangle(titleBounds, ui.Theme.SurfaceColor);
			ui.Rectangle(
				new UiRect(bounds.Left, bounds.Top + TitleHeight, bounds.Width, ui.Theme.LineThickness),
				ui.Theme.BorderColor);
			ui.Label(font, title, new Vector2(titleBounds.Left + 10.0f, titleBounds.Top + 5.0f), ui.Theme.TextColor);

			ui.Border(bounds, ui.Theme.BorderColor, ui.Theme.LineThickness);
		}

		/// <summary>
		/// One clickable row of a list. Returns true when it was clicked THIS frame.
		/// <paramref name="rowId"/> is what the immediate-mode layer remembers the
		/// row by, so it must be the same for the same row from frame to frame and
		/// different from every other row of the frame.
		/// </summary>
		protected static bool DrawRow(ImmediateUi ui, UiRect rowBounds, Font? font, string text, bool isSelected, int rowId)
		{
			bool wasClicked = ui.Button(rowId, rowBounds);

			if (isSelected)
			{
				// The accent bar is what says "this is the selection" even while the
				// pointer is nowhere near it.
				ui.Rectangle(
					new UiRect(rowBounds.Left, rowBounds.Top, 3.0f, rowBounds.Height),
					ui.Theme.AccentColor);
			}

			ui.Label(
				font,
				text,
				new Vector2(rowBounds.Left + 12.0f, rowBounds.Top + 3.0f),
				isSelected ? ui.Theme.TextOnAccentColor : ui.Theme.TextColor);
			return wasClicked;
		}

		/// <summary>A read-only row: the name of a field on the left, its value on the right.</summary>
		protected static void DrawFieldRow(ImmediateUi ui, UiRect rowBounds, Font? font, string name, string value)
		{
			ui.Label(font, name, new Vector2(rowBounds.Left + 6.0f, rowBounds.Top + 3.0f), ui.Theme.TextMutedColor);
			ui.Label(font, value, new Vector2(rowBounds.Left + FieldNameWidth, rowBounds.Top + 3.0f), ui.Theme.TextColor);
		}
	}
}
