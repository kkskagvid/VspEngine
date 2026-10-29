using System;

using VspEngine.Rendering;

namespace VspEngine.UI.IMGUI
{
	/// <summary>
	/// THE TOGGLE: a labelled surface with a box that a click flips.
	///
	/// It keeps its state in the CALLER's variable - that is what makes it
	/// immediate mode: the widget is drawn from the value and writes the new value
	/// back through the same reference, so there is no place for the widget's idea
	/// of the value and the caller's to drift apart.
	///
	/// A change raises <see cref="IMGUIUtility.ValueChanged"/> as well as returning
	/// true, so a caller that would rather subscribe than poll can.
	/// </summary>
	public sealed partial class IMGUIUtility
	{
		/// <summary>The side of the box the toggle draws, in pixels.</summary>
		public float ToggleBoxSize { get; set; } = 16.0f;

		/// <summary>True on the frame the value CHANGED; the new value is written back.</summary>
		public bool ToggleControl(int id, UiRect bounds, ref bool value, bool isEnabled = true)
		{
			bool isHovered = UpdateInteraction(id, bounds, isEnabled, out bool isPressed);

			bool wasChanged = false;
			if (isPressed && input.WasMouseButtonReleased)
			{
				if (isHovered)
				{
					value = !value;
					wasChanged = true;
					RaiseValueEvent(id, UiValueEventKind.Toggle, value ? 1.0f : 0.0f, value);
				}
				RaisePointerEvent(id, UiPointerEventKind.Up);
				activeId = InvalidId;
				isDraggingActive = false;
			}

			Rectangle(bounds, ResolveSurfaceColor(isEnabled, isHovered, isPressed));

			float boxTop = bounds.Top + ((bounds.Height - ToggleBoxSize) * 0.5f);
			UiRect box = new UiRect(bounds.Left + theme.ControlPaddingX, boxTop, ToggleBoxSize, ToggleBoxSize);
			Rectangle(box, !isEnabled
				? theme.SurfaceDisabledColor
				: (value ? theme.AccentColor : theme.SurfacePressedColor));
			Border(box, theme.BorderColor, theme.LineThickness);
			return wasChanged;
		}
	}
}
