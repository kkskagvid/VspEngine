using System;
using System.Numerics;

using VspEngine.Rendering;

namespace VspEngine.UI.IMGUI
{
	/// <summary>
	/// THE BUTTON: a labelled surface that fires ONCE, on the release.
	///
	/// The rule is the retained-mode Button's, so the two paradigms feel the same:
	/// a press that began inside the button and a release that lands inside it is a
	/// click; a release anywhere else is not, and a disabled button is never
	/// clicked. The rule itself lives in <see cref="IMGUIUtilityInteraction"/> - this
	/// class is only what makes it a BUTTON: a surface, a hairline border, an
	/// accent underline while it is held, and a centred label.
	///
	/// It also RAISES the frame's pointer events
	/// (<see cref="IMGUIUtility.PointerEvent"/>) through the shared state machine, so
	/// a caller may react to the click either way - the returned bool or the
	/// subscription.
	/// </summary>
	public sealed partial class IMGUIUtility
	{
		/// <summary>True on the frame this button was clicked.</summary>
		public bool ButtonControl(
			int id,
			UiRect bounds,
			string label = "",
			Font? font = null,
			bool isEnabled = true)
		{
			bool isHovered = UpdateInteraction(id, bounds, isEnabled, out bool isPressed);
			bool wasClicked = CompleteClick(id, isHovered, isPressed);

			Color surfaceColor = ResolveSurfaceColor(isEnabled, isHovered, isPressed);
			Rectangle(bounds, surfaceColor);
			Border(bounds, theme.BorderColor, theme.LineThickness);

			if (isPressed)
			{
				// A one-pixel accent rule along the bottom is what makes a held
				// button read as held even while the pointer is over it.
				Rectangle(
					new UiRect(bounds.Left, bounds.Bottom - theme.LineThickness, bounds.Width, theme.LineThickness),
					theme.AccentColor);
			}

			if (!string.IsNullOrEmpty(label))
			{
				Color labelColor = isEnabled ? theme.TextColor : theme.TextDisabledColor;
				LabelCentered(font, label, bounds, labelColor);
			}

			return wasClicked;
		}
	}
}
