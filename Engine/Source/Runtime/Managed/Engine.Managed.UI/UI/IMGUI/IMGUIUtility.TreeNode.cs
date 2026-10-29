using System;

using VspEngine.Rendering;

namespace VspEngine.UI.IMGUI
{
	/// <summary>
	/// THE TREE NODE: one row of a tree - an indent, an optional caret that folds
	/// the node's children away, a run of text and a selected state.
	///
	/// IT IS ONE ROW AND NOTHING MORE. Immediate mode keeps no tree, so this control
	/// cannot know that a row HAS children: whether a node folds is the caller's
	/// (it knows its own hierarchy), which is why the caret is drawn from
	/// `hasChildren` and the expanded state is the caller's variable - written back
	/// through `ref`.
	///
	/// A click on the CARET folds; a click anywhere else on the row selects. Both are
	/// reported through the return value, which is true on the frame the row was
	/// clicked (the caller decides whether that means "select" or "activate").
	/// </summary>
	public sealed partial class IMGUIUtility
	{
		/// <summary>How far one level of the tree indents its children, in pixels.</summary>
		public float TreeIndentPerLevel { get; set; } = 14.0f;

		/// <summary>The side of a tree node's caret box, in pixels.</summary>
		public float TreeCaretSize { get; set; } = 12.0f;

		/// <summary>
		/// One tree row. `depth` is how far it is indented, `isExpanded` is the
		/// caller's fold state (written back when the caret is clicked) and the return
		/// value is true when the row - not the caret - was clicked.
		/// </summary>
		public bool TreeNodeControl(
			int id,
			UiRect bounds,
			string label,
			int depth,
			ref bool isExpanded,
			bool isSelected,
			Font? font,
			bool hasChildren = true,
			bool isEnabled = true)
		{
			float indent = MathF.Max(0.0f, depth) * TreeIndentPerLevel;
			UiRect rowBounds = new UiRect(bounds.Left + indent, bounds.Top,
				MathF.Max(0.0f, bounds.Width - indent), bounds.Height);
			if (rowBounds.Width <= 0.0f || rowBounds.Height <= 0.0f)
			{
				return false;
			}

			bool isHovered = UpdateInteraction(id, rowBounds, isEnabled, out bool isPressed);
			bool wasClicked = CompleteClick(id, isHovered, isPressed);

			// WHERE the click landed decides what it meant: the caret folds, the rest
			// of the row selects. The zone is computed the same way it is drawn, so a
			// person clicks what they see.
			UiRect caretBounds = new UiRect(
				rowBounds.Left + 2.0f,
				rowBounds.Top + ((rowBounds.Height - TreeCaretSize) * 0.5f),
				TreeCaretSize,
				TreeCaretSize);
			bool wasCaretClicked = false;
			if (wasClicked && hasChildren && caretBounds.Contains(input.MousePosition))
			{
				isExpanded = !isExpanded;
				wasCaretClicked = true;
			}

			Color rowColor = !isEnabled
				? theme.SurfaceDisabledColor
				: (isSelected ? theme.AccentMutedColor : (isHovered ? theme.SurfaceHoverColor : theme.SurfaceColor));
			Rectangle(rowBounds, rowColor);

			if (hasChildren)
			{
				DrawTreeCaret(caretBounds, isExpanded, isEnabled);
			}

			if (font != null && font.IsValid && !string.IsNullOrEmpty(label))
			{
				float textLeft = rowBounds.Left + TreeCaretSize + 6.0f;
				float textWidth = MathF.Max(0.0f, rowBounds.Right - textLeft - theme.ControlPaddingX);
				float textTop = rowBounds.Top + MathF.Max(0.0f, (rowBounds.Height - font.LineHeight) * 0.5f);
				Label(font, Ellipsize(font, label, textWidth),
					new System.Numerics.Vector2(textLeft, textTop),
					!isEnabled ? theme.TextDisabledColor : (isSelected ? theme.TextColor : theme.TextMutedColor));
			}

			return wasClicked && !wasCaretClicked;
		}

		/// <summary>
		/// The caret a node folds with: a triangle drawn from rows of pixels, because a
		/// glyph a font may not carry would leave the node looking like a plain row.
		/// Expanded points down, collapsed points right.
		/// </summary>
		private void DrawTreeCaret(UiRect caretBounds, bool isExpanded, bool isEnabled)
		{
			Color caretColor = isEnabled ? theme.TextMutedColor : theme.TextDisabledColor;
			float centreY = caretBounds.Center.Y;
			float centreX = caretBounds.Center.X;

			if (isExpanded)
			{
				for (int step = 0; step < 4; ++step)
				{
					float halfWidth = 4.0f - step;
					Rectangle(
						new UiRect(centreX - halfWidth, centreY - 2.0f + step, halfWidth * 2.0f, 1.0f),
						caretColor);
				}
				return;
			}

			for (int step = 0; step < 4; ++step)
			{
				float halfHeight = 4.0f - step;
				Rectangle(
					new UiRect(centreX - 2.0f + step, centreY - halfHeight, 1.0f, halfHeight * 2.0f),
					caretColor);
			}
		}
	}
}
