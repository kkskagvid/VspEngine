using System;

using VspEngine.Rendering;

namespace VspEngine.UI.IMGUI
{
	/// <summary>
	/// THE VERTICAL SLIDER: the same drag rule as the horizontal one - a press that
	/// began inside the track owns the value until the button comes up - with the
	/// track running top to bottom, so the TOP of the track is the MAXIMUM (which is
	/// what a person expects from a fader).
	///
	/// The two sliders are separate controls rather than one with a flag, because
	/// each one's geometry is a different set of formulas: sharing them behind a flag
	/// would put both in one function and make either one harder to read.
	/// </summary>
	public sealed partial class IMGUIUtility
	{
		/// <summary>The half-height of the vertical slider's thumb, in pixels.</summary>
		public float VerticalSliderThumbHalfHeight { get; set; } = 6.0f;

		/// <summary>
		/// True on the frame the value CHANGED. <paramref name="step"/> of 0 means
		/// "continuous"; a positive step snaps the value to that increment.
		/// </summary>
		public bool VerticalSliderControl(
			int id,
			UiRect bounds,
			ref float value,
			float minimum,
			float maximum,
			float step = 0.0f,
			bool isEnabled = true)
		{
			bool isHovered = UpdateInteraction(id, bounds, isEnabled, out bool isPressed);

			if (maximum < minimum)
			{
				(maximum, minimum) = (minimum, maximum);
			}

			float travel = MathF.Max(1.0f, bounds.Height - (VerticalSliderThumbHalfHeight * 2.0f));

			bool wasChanged = false;
			if (isPressed && input.IsMouseButtonDown)
			{
				// THE TOP IS THE MAXIMUM: the pointer's distance from the BOTTOM is how
				// far along the track it is.
				float t = Math.Clamp((bounds.Bottom - VerticalSliderThumbHalfHeight - input.MousePosition.Y) / travel, 0.0f, 1.0f);
				float newValue = minimum + ((maximum - minimum) * t);
				if (step > 0.0f)
				{
					newValue = minimum + (MathF.Round((newValue - minimum) / step) * step);
					newValue = Math.Clamp(newValue, minimum, maximum);
				}

				if (newValue != value)
				{
					value = newValue;
					wasChanged = true;
					RaiseValueEvent(id, UiValueEventKind.Slider, value, false);
				}
			}

			if (isPressed && input.WasMouseButtonReleased)
			{
				RaisePointerEvent(id, UiPointerEventKind.Up);
				activeId = InvalidId;
				isDraggingActive = false;
			}

			float fraction = maximum > minimum ? Math.Clamp((value - minimum) / (maximum - minimum), 0.0f, 1.0f) : 0.0f;
			float thumbTop = bounds.Bottom - VerticalSliderThumbHalfHeight - (fraction * travel) - VerticalSliderThumbHalfHeight;

			Rectangle(bounds, !isEnabled ? theme.SurfaceDisabledColor : theme.SurfacePressedColor);
			Rectangle(
				new UiRect(bounds.Left, thumbTop, bounds.Width, VerticalSliderThumbHalfHeight * 2.0f),
				!isEnabled ? theme.SurfaceDisabledColor : (isPressed || isHovered ? theme.AccentColor : theme.SurfaceHoverColor));
			return wasChanged;
		}
	}
}
