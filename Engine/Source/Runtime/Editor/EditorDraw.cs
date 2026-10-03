using System;
using System.Numerics;

using VspEngine.Rendering;
using VspEngine.UI;
using VspEngine.UI.IMGUI;

namespace VspEditor
{
	/// <summary>
	/// THE EDITOR'S DRAWING VOCABULARY: the shapes every part of the editor is built
	/// out of - a tab bar, a list row, an icon, a value field, a tool button.
	///
	/// WHY IT IS SHARED AND STATIC. The chrome (the menu bar, the toolbar, the status
	/// bar) and the views (the panels) are different classes with different jobs, but
	/// they are ONE interface: a row of the hierarchy and a row of the asset grid have
	/// to be the same row. Keeping the shapes here is what makes that true, and it is
	/// why a panel does not carry its own copy of "twenty pixels, one indent".
	///
	/// INTERACTION COMES FROM THE IMMEDIATE LAYER, the look from here. Every helper
	/// that reacts submits an id through <see cref="ImmediateUi.ButtonControl"/> and
	/// then draws the editor's own surface over the one the control drew, so the
	/// click rules - press inside, release inside - stay the layer's and only the
	/// pixels are the editor's.
	/// </summary>
	internal static class EditorDraw
	{
		/// <summary>
		/// The strip a panel's title sits in: a tab bar with ONE active tab, which is
		/// what tells a person what they are looking at without a window frame.
		/// </summary>
		public static void TabBar(ImmediateUi ui, Font? font, UiRect bounds, string title)
		{
			ui.Rectangle(bounds, EditorPalette.TabBarBackground);
			ui.Rectangle(
				new UiRect(bounds.Left, bounds.Bottom - ui.Theme.LineThickness, bounds.Width, ui.Theme.LineThickness),
				EditorPalette.Border);

			float tabWidth = MeasureText(font, title) + 40.0f;
			UiRect tabBounds = new UiRect(bounds.Left + 2.0f, bounds.Top, MathF.Min(tabWidth, bounds.Width), bounds.Height);
			ui.Rectangle(tabBounds, EditorPalette.PanelBackground);

			// The tab's own mark: a small filled square, drawn rather than typed, so
			// the tab reads the same in a font that has the glyph and one that does not.
			Icon(ui, tabBounds.Left + 10.0f, tabBounds.Top + ((tabBounds.Height - EditorPalette.IconSize) * 0.5f), EditorPalette.IconSize, EditorPalette.TextFaint);
			Text(ui, font, new UiRect(tabBounds.Left + 26.0f, tabBounds.Top, tabBounds.Width - 30.0f, tabBounds.Height), title, EditorPalette.TextBright);
		}

		/// <summary>
		/// One row of a list or a tree: the whole row is the control, and it draws the
		/// selection fill, the hover fill or nothing at all. Returns true when it was
		/// clicked this frame.
		/// </summary>
		public static bool Row(
			ImmediateUi ui,
			Font? font,
			UiRect bounds,
			int id,
			string text,
			bool isSelected,
			float indent = 0.0f,
			Color? textColor = null,
			bool hasCaret = false,
			bool isExpanded = false,
			Color? iconColor = null)
		{
			bool wasClicked = ui.ButtonControl(id, bounds);
			Rectangle(ui, bounds, isSelected, ui.HotId == id);

			float left = bounds.Left + indent;
			if (hasCaret)
			{
				Caret(ui, left + 2.0f, bounds.Top + ((bounds.Height - EditorPalette.IconSize) * 0.5f), isExpanded);
				left += 14.0f;
			}

			if (iconColor.HasValue)
			{
				Icon(ui, left, bounds.Top + ((bounds.Height - EditorPalette.IconSize) * 0.5f), EditorPalette.IconSize, iconColor.Value);
				left += EditorPalette.IconSize + 6.0f;
			}

			Text(
				ui,
				font,
				new UiRect(left + 2.0f, bounds.Top, MathF.Max(0.0f, bounds.Right - left - 4.0f), bounds.Height),
				text,
				isSelected ? EditorPalette.TextBright : (textColor ?? EditorPalette.Text));
			return wasClicked;
		}

		/// <summary>A row that is not a control: a heading, a note, a hint.</summary>
		public static void LabelRow(ImmediateUi ui, Font? font, UiRect bounds, string text, Color color, float indent = 0.0f)
		{
			Text(ui, font, new UiRect(bounds.Left + indent, bounds.Top, MathF.Max(0.0f, bounds.Width - indent), bounds.Height), text, color);
		}

		/// <summary>
		/// A small square button - the tool buttons of the view toolbars and the tool
		/// strip. It is a surface, the editor's selection fill when it is the current
		/// mode, and its label centred.
		/// </summary>
		public static bool ToolButton(ImmediateUi ui, Font? font, UiRect bounds, int id, string label, bool isSelected, Color? labelColor = null)
		{
			bool wasClicked = ui.ButtonControl(id, bounds);
			Rectangle(ui, bounds, isSelected, ui.HotId == id);
			Text(ui, font, bounds, label, isSelected ? EditorPalette.TextBright : (labelColor ?? EditorPalette.Text));
			return wasClicked;
		}

		/// <summary>A read-only value box: what a field of the inspector shows.</summary>
		public static void Field(ImmediateUi ui, Font? font, UiRect bounds, string text, Color? textColor = null)
		{
			ui.Rectangle(bounds, EditorPalette.InputBackground);
			ui.Border(bounds, EditorPalette.BorderSoft, ui.Theme.LineThickness);
			Text(ui, font, new UiRect(bounds.Left + 6.0f, bounds.Top, MathF.Max(0.0f, bounds.Width - 10.0f), bounds.Height), text, textColor ?? EditorPalette.Text);
		}

		/// <summary>
		/// The head of a component block: the card's title strip with its caret and its
		/// menu mark. It is a control, because a component can be collapsed.
		/// </summary>
		public static bool ComponentHead(ImmediateUi ui, Font? font, UiRect bounds, int id, string title, bool isExpanded, Color iconColor)
		{
			bool wasClicked = ui.ButtonControl(id, bounds);
			ui.Rectangle(bounds, EditorPalette.ComponentBackground);
			ui.Rectangle(
				new UiRect(bounds.Left, bounds.Bottom - ui.Theme.LineThickness, bounds.Width, ui.Theme.LineThickness),
				EditorPalette.BorderSoft);

			Caret(ui, bounds.Left + 6.0f, bounds.Top + ((bounds.Height - EditorPalette.IconSize) * 0.5f), isExpanded);
			Icon(ui, bounds.Left + 20.0f, bounds.Top + ((bounds.Height - EditorPalette.IconSize) * 0.5f), EditorPalette.IconSize, iconColor);
			Text(ui, font, new UiRect(bounds.Left + 36.0f, bounds.Top, MathF.Max(0.0f, bounds.Width - 60.0f), bounds.Height), title, EditorPalette.TextBright);

			// The "⋮" of the design, drawn as three dots: the component's own menu is
			// not implemented, and a mark that opened nothing would be a lie, so it is
			// drawn as the decoration it is.
			float dotsLeft = bounds.Right - 16.0f;
			for (int dotIndex = 0; dotIndex < 3; ++dotIndex)
			{
				ui.Rectangle(
					new UiRect(dotsLeft, bounds.Top + 5.0f + (dotIndex * 4.0f), 2.0f, 2.0f),
					EditorPalette.TextFaint);
			}
			return wasClicked;
		}

		/// <summary>
		/// A name and a VECTOR of three read-only boxes, which is how a transform is
		/// written: the axis letter is part of each box, so a value says which axis it
		/// belongs to without a second row of headings.
		/// </summary>
		public static void VectorField(ImmediateUi ui, Font? font, UiRect bounds, string name, Vector3 value)
		{
			float labelWidth = MathF.Min(78.0f, bounds.Width * 0.36f);
			Text(ui, font, new UiRect(bounds.Left, bounds.Top, labelWidth, bounds.Height), name, EditorPalette.TextDim);

			string[] axisNames = { "X", "Y", "Z" };
			float[] axisValues = { value.X, value.Y, value.Z };
			float fieldsLeft = bounds.Left + labelWidth;
			float fieldGap = 4.0f;
			float fieldWidth = MathF.Max(30.0f, (bounds.Width - labelWidth - (fieldGap * 2.0f)) / 3.0f);

			for (int axisIndex = 0; axisIndex < 3; ++axisIndex)
			{
				UiRect fieldBounds = new UiRect(
					fieldsLeft + (axisIndex * (fieldWidth + fieldGap)),
					bounds.Top,
					fieldWidth,
					bounds.Height);

				ui.Rectangle(fieldBounds, EditorPalette.InputBackground);
				ui.Border(fieldBounds, EditorPalette.BorderSoft, ui.Theme.LineThickness);
				Text(ui, font, new UiRect(fieldBounds.Left + 4.0f, fieldBounds.Top, 12.0f, fieldBounds.Height), axisNames[axisIndex], AxisColor(axisIndex));
				Text(
					ui,
					font,
					new UiRect(fieldBounds.Left + 16.0f, fieldBounds.Top, MathF.Max(0.0f, fieldBounds.Width - 20.0f), fieldBounds.Height),
					axisValues[axisIndex].ToString("0.###", System.Globalization.CultureInfo.InvariantCulture),
					EditorPalette.Text);
			}
		}

		/// <summary>A name and a single read-only value on one row.</summary>
		public static void PropertyRow(ImmediateUi ui, Font? font, UiRect bounds, string name, string value)
		{
			float labelWidth = MathF.Min(110.0f, bounds.Width * 0.45f);
			Text(ui, font, new UiRect(bounds.Left, bounds.Top, labelWidth, bounds.Height), name, EditorPalette.TextDim);
			Text(ui, font, new UiRect(bounds.Left + labelWidth, bounds.Top, MathF.Max(0.0f, bounds.Width - labelWidth), bounds.Height), value, EditorPalette.Text);
		}

		/// <summary>
		/// THE GRID the scene view shows: faint lines every
		/// <paramref name="spacing"/> pixels, so a view with nothing in it is
		/// recognisably a view rather than a black rectangle.
		/// </summary>
		public static void Grid(ImmediateUi ui, UiRect bounds, float spacing, Color color)
		{
			if (spacing < 4.0f || bounds.Width <= 0.0f || bounds.Height <= 0.0f)
			{
				return;
			}

			float thickness = ui.Theme.LineThickness;
			for (float x = bounds.Left + spacing; x < bounds.Right; x += spacing)
			{
				ui.Rectangle(new UiRect(x, bounds.Top, thickness, bounds.Height), color);
			}
			for (float y = bounds.Top + spacing; y < bounds.Bottom; y += spacing)
			{
				ui.Rectangle(new UiRect(bounds.Left, y, bounds.Width, thickness), color);
			}
		}

		/// <summary>A filled square: the mark a row, a tab or a component carries.</summary>
		public static void Icon(ImmediateUi ui, float left, float top, float size, Color color)
		{
			ui.Rectangle(new UiRect(left, top, size, size), color);
		}

		/// <summary>One line of text, vertically centred in its rectangle.</summary>
		public static void Text(ImmediateUi ui, Font? font, UiRect bounds, string text, Color color)
		{
			if (bounds.Width <= 0.0f || string.IsNullOrEmpty(text))
			{
				return;
			}

			float lineHeight = font != null && font.IsValid ? font.LineHeight : bounds.Height;
			float top = bounds.Top + MathF.Max(0.0f, (bounds.Height - lineHeight) * 0.5f);
			ui.Label(font, text, new Vector2(bounds.Left, top), color);
		}

		/// <summary>
		/// A triangle that says whether a parent is open. It is DRAWN rather than
		/// typed, because a font that lacks the glyph would turn a collapsed parent
		/// into an invisible child.
		/// </summary>
		public static void Caret(ImmediateUi ui, float left, float top, bool isExpanded)
		{
			float size = EditorPalette.IconSize;
			Color color = EditorPalette.TextDim;
			if (isExpanded)
			{
				// A downward triangle: three rows, each one narrower.
				for (int rowIndex = 0; rowIndex < 3; ++rowIndex)
				{
					ui.Rectangle(
						new UiRect(left + rowIndex, top + 2.0f + rowIndex, size - (rowIndex * 2.0f), 2.0f),
						color);
				}
				return;
			}

			// A rightward triangle: three columns, each one shorter.
			for (int columnIndex = 0; columnIndex < 3; ++columnIndex)
			{
				ui.Rectangle(
					new UiRect(left + 2.0f + columnIndex, top + columnIndex, 2.0f, size - (columnIndex * 2.0f)),
					color);
			}
		}

		/// <summary>
		/// A run of text cut to fit a width, ending in an ellipsis. A tile is seventy pixels
		/// wide and a file name can be anything, so the name is what gives way - never the
		/// tile, which would spill its neighbour.
		/// </summary>
		public static string FitText(Font? font, string text, float maximumWidth)
		{
			if (string.IsNullOrEmpty(text) || maximumWidth <= 0.0f)
			{
				return string.Empty;
			}

			if (MeasureText(font, text) <= maximumWidth)
			{
				return text;
			}

			int length = text.Length;
			while (length > 1 && MeasureText(font, text.Substring(0, length)) > maximumWidth)
			{
				--length;
			}
			return text.Substring(0, Math.Max(1, length - 3)) + "...";
		}

		/// <summary>The width a run of text takes, or a fixed guess while there is no font.</summary>
		public static float MeasureText(Font? font, string text) => ImmediateUi.MeasureTextWidth(font, text);

		/// <summary>The one place a row's own fill is decided.</summary>
		private static void Rectangle(ImmediateUi ui, UiRect bounds, bool isSelected, bool isHovered)
		{
			if (isSelected)
			{
				ui.Rectangle(bounds, EditorPalette.Selection);
				return;
			}

			if (isHovered)
			{
				ui.Rectangle(bounds, EditorPalette.Hover);
			}
		}

		private static Color AxisColor(int axisIndex) => axisIndex switch
		{
			0 => EditorPalette.AssetMaterial,
			1 => EditorPalette.AssetTexture,
			_ => EditorPalette.AssetScript,
		};
	}
}
