using VspEngine.UI;
using VspEngine.UI.IMGUI;

namespace VspEditor
{
	/// <summary>
	/// THE SHARED SHAPE OF THE EDITOR'S VIEWS.
	///
	/// A view is a tab bar and a column of rows inside a rectangle; what each row
	/// MEANS is the view's own business. Keeping the frame, the row and the field row
	/// here is what makes the views look like one editor, and it is also why they are
	/// cheap: the editor draws through the IMMEDIATE-MODE layer
	/// (<see cref="ImmediateUi"/>), so a row exists for exactly as long as this
	/// frame's call to draw it, and nothing is created or freed between frames.
	///
	/// The LOOK of all of it is <see cref="EditorDraw"/>, so a panel never names a
	/// colour of its own.
	/// </summary>
	internal abstract class EditorPanel
	{
		/// <summary>Height of the tab bar a panel's title sits in.</summary>
		protected const float TitleHeight = EditorPalette.TabBarHeight;

		/// <summary>Height one row of a list takes.</summary>
		protected const float RowHeight = EditorPalette.RowHeight;

		// Where a field's VALUE starts: far enough right that a field name stays on
		// one line, close enough that a value is still readable.
		protected const float FieldNameWidth = 110.0f;

		/// <summary>
		/// Whether the panel draws its OWN frame - the background and the tab bar - or
		/// leaves the chrome to whatever is hosting it.
		///
		/// A view hosted in an <see cref="EditorWindowPanel"/> sets this to false: the
		/// WINDOW already drew a title bar a person drags, and a second one inside it
		/// would be a title bar that moves nothing. The content rectangle layout and
		/// every row stay exactly as they are, so a panel reads the same either way.
		/// </summary>
		public bool ShowFrame { get; set; } = true;

		/// <summary>The area inside the tab bar, with a margin on every side.</summary>
		protected static UiRect GetContentBounds(UiRect bounds) =>
			new UiRect(
				bounds.Left + 6.0f,
				bounds.Top + TitleHeight + 6.0f,
				bounds.Width - 12.0f,
				bounds.Height - TitleHeight - 12.0f);

		/// <summary>
		/// The panel's own chrome: a background and the tab bar that names it. It is a
		/// no-op while <see cref="ShowFrame"/> is false, which is what lets a view be
		/// hosted inside a window that already drew a title bar.
		/// </summary>
		protected void DrawFrame(ImmediateUi ui, UiRect bounds, Font? font, string title, EditorIcon icon = EditorIcon.None)
		{
			if (!ShowFrame)
			{
				return;
			}

			ui.Rectangle(bounds, EditorPalette.PanelBackground);
			EditorDraw.TabBar(ui, font, new UiRect(bounds.Left, bounds.Top, bounds.Width, TitleHeight), title, icon);
			ui.Border(bounds, EditorPalette.Border, ui.Theme.LineThickness);
		}

		/// <summary>
		/// One clickable row of a list. Returns true when it was clicked THIS frame.
		/// <paramref name="rowId"/> is what the immediate-mode layer remembers the
		/// row by, so it must be the same for the same row from frame to frame and
		/// different from every other row of the frame.
		/// </summary>
		protected static bool DrawRow(ImmediateUi ui, UiRect rowBounds, Font? font, string text, bool isSelected, int rowId)
		{
			return EditorDraw.Row(ui, font, rowBounds, rowId, text, isSelected);
		}

		/// <summary>A read-only row: the name of a field on the left, its value on the right.</summary>
		protected static void DrawFieldRow(ImmediateUi ui, UiRect rowBounds, Font? font, string name, string value)
		{
			EditorDraw.PropertyRow(ui, font, rowBounds, name, value);
		}
	}
}
