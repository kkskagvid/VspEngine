using System;
using System.Numerics;

using VspEngine.Rendering;

namespace VspEngine.UI.IMGUI
{
	/// <summary>How a label places its run inside the rectangle it was given.</summary>
	public enum UiLabelAlignment
	{
		/// <summary>Left, inset by the theme's control padding.</summary>
		Left,

		/// <summary>Centred on the rectangle.</summary>
		Center,
	}

	/// <summary>
	/// THE LABEL: a run of text drawn inside a rectangle, optionally on a surface,
	/// and - when it has an id - clickable.
	///
	/// It is a CONTROL and not the positioned-text primitive
	/// (<see cref="IMGUIUtility.Label(Font?, string, Vector2, Color)"/>): it owns a
	/// rectangle, it measures the run, it centres or insets it, it can trim the run
	/// to fit, and it reports a click like every other control here.
	///
	/// A READ-ONLY LABEL IS THE SAME CALL with <c>id</c> left at
	/// <see cref="IMGUIUtility.InvalidId"/>: no id means no hit test, no hover, no
	/// click - which is what a caption wants and what keeps a label from stealing a
	/// click meant for the control behind it.
	/// </summary>
	public sealed partial class IMGUIUtility
	{
		/// <summary>
		/// Draws a label and reports whether it was clicked. The text is trimmed
		/// with an ellipsis when it does not fit, so a long name is readable rather
		/// than clipped at an arbitrary pixel.
		/// </summary>
		public bool LabelControl(
			int id,
			UiRect bounds,
			string text,
			Font? font,
			Color textColor,
			Color? backgroundFill = null,
			UiLabelAlignment alignment = UiLabelAlignment.Left,
			bool isEnabled = true,
			bool isTrimmedToFit = true)
		{
			// A LABEL WITH AN ID IS A CONTROL and takes the press like one: the shared
			// state machine is what marks it hot and claims a press that lands on it.
			// A label WITHOUT an id is read-only and never hit-tests, so a caption
			// cannot steal a click meant for the control behind it.
			bool wasClicked = false;
			if (id != InvalidId)
			{
				bool isHovered = UpdateInteraction(id, bounds, isEnabled, out bool isPressed);
				wasClicked = CompleteClick(id, isHovered, isPressed);
			}

			DrawLabelSurface(bounds, backgroundFill);

			if (!CanDraw() || font == null || !font.IsValid || string.IsNullOrEmpty(text) || bounds.Width <= 0.0f)
			{
				return wasClicked;
			}

			Color resolvedTextColor = isEnabled ? textColor : theme.TextDisabledColor;
			float availableWidth = MathF.Max(0.0f, bounds.Width - (theme.ControlPaddingX * 2.0f));
			string drawnText = isTrimmedToFit ? Ellipsize(font, text, availableWidth) : text;

			if (alignment == UiLabelAlignment.Center)
			{
				LabelCentered(font, drawnText, bounds, resolvedTextColor);
				return wasClicked;
			}

			float textTop = bounds.Top + MathF.Max(0.0f, (bounds.Height - font.LineHeight) * 0.5f);
			Label(font, drawnText, new Vector2(bounds.Left + theme.ControlPaddingX, textTop), resolvedTextColor);
			return wasClicked;
		}

		private void DrawLabelSurface(UiRect bounds, Color? backgroundFill)
		{
			if (!backgroundFill.HasValue || bounds.Width <= 0.0f || bounds.Height <= 0.0f)
			{
				return;
			}

			Rectangle(bounds, backgroundFill.Value);
		}
	}
}
