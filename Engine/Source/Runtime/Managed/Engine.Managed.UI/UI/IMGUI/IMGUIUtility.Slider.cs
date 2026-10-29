using System;

using VspEngine.Rendering;

namespace VspEngine.UI.IMGUI
{
	/// <summary>
	/// THE SLIDER: a horizontal track with a thumb the pointer drags, writing a
	/// value in a range through the caller's variable.
	///
	/// DRAGGING IS A PRESS THAT BEGAN INSIDE IT and is still down, so the pointer
	/// may leave the track without the drag stopping - which is what a slider is
	/// for, and why the thumb does not jump under the hand.
	///
	/// A whole-number range (<paramref name="step"/> above zero) snaps the value, so
	/// a caller that wants an integer does not have to round it back and fight the
	/// next frame's position.
	/// </summary>
	public sealed partial class IMGUIUtility
	{
		/// <summary>The half-width of the slider's thumb, in pixels.</summary>
		public float SliderThumbHalfWidth { get; set; } = 6.0f;

		/// <summary>
		/// True on the frame the value CHANGED. <paramref name="step"/> of 0 means
		/// "continuous"; a positive step snaps the value to that increment.
		/// </summary>
		public bool SliderControl(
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

			// The track the pointer travels: the rectangle less the thumb, so the two
			// ends are reachable.
			float travel = MathF.Max(1.0f, bounds.Width - (SliderThumbHalfWidth * 2.0f));

			bool wasChanged = false;
			if (isPressed && input.IsMouseButtonDown)
			{
				float t = Math.Clamp((input.MousePosition.X - (bounds.Left + SliderThumbHalfWidth)) / travel, 0.0f, 1.0f);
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
			float thumbLeft = bounds.Left + SliderThumbHalfWidth + (fraction * travel) - SliderThumbHalfWidth;

			Rectangle(bounds, !isEnabled ? theme.SurfaceDisabledColor : theme.SurfacePressedColor);
			Rectangle(
				new UiRect(thumbLeft, bounds.Top, SliderThumbHalfWidth * 2.0f, bounds.Height),
				!isEnabled ? theme.SurfaceDisabledColor : (isPressed || isHovered ? theme.AccentColor : theme.SurfaceHoverColor));
			return wasChanged;
		}
	}
}
