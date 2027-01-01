using System;
using System.Numerics;

using VspEngine.Rendering;

namespace VspEngine.UI.IMGUI
{
	/// <summary>Which way an immediate-mode scrollbar runs.</summary>
	public enum UiScrollbarAxis
	{
		/// <summary>Top to bottom.</summary>
		Vertical,

		/// <summary>Left to right.</summary>
		Horizontal,
	}

	/// <summary>
	/// THE SCROLLBAR: a track, a thumb whose length says how much of the content is
	/// visible, and a value in [0, 1] that says how far along it is.
	///
	/// Both ways of driving it are here, because both are expected: dragging the
	/// THUMB keeps the pixel the pointer grabbed (the thumb does not jump under the
	/// hand), while pressing the TRACK centres the thumb under the pointer.
	///
	/// The widget owns NO content. A caller binds the value to whatever it scrolls -
	/// a list's offset, a tree's first visible row - so one scrollbar drives a list,
	/// a panel and a text view without three copies of the same maths.
	/// </summary>
	public sealed partial class IMGUIUtility
	{
		private int draggingScrollbarId;
		private float scrollbarDragOffsetPixels;

		/// <summary>Thickness of a scrollbar across its axis, in pixels.</summary>
		public float ScrollbarThickness { get; set; } = 12.0f;

		/// <summary>Shortest a scrollbar's thumb may become, in pixels.</summary>
		public float ScrollbarMinimumThumbPixels { get; set; } = 24.0f;

		/// <summary>True while a scrollbar holds the pointer.</summary>
		public bool IsScrollbarDragging => draggingScrollbarId != InvalidId;

		/// <summary>
		/// True on the frame the value CHANGED. <paramref name="thumbFraction"/> is
		/// how much of the content is visible (0.05 .. 1) and is only read: a caller
		/// that knows its content height sets it before the call.
		/// </summary>
		public bool ScrollbarControl(
			int id,
			UiRect bounds,
			ref float value,
			float thumbFraction = -1.0f,
			UiScrollbarAxis axis = UiScrollbarAxis.Vertical,
			bool isEnabled = true)
		{
			if (thumbFraction < 0.0f)
			{
				thumbFraction = ConfiguredScrollbarThumbFraction;
			}
			thumbFraction = Math.Clamp(thumbFraction, 0.0f, 1.0f);

			bool isVertical = axis == UiScrollbarAxis.Vertical;
			float trackLength = MathF.Max(1.0f, isVertical ? bounds.Height : bounds.Width);

			// THE PRESS GOES THROUGH THE SHARED STATE MACHINE, like every other
			// control: it is what marks the bar hovered, raises Down and Enter, and
			// gives EndFrame the press it has to end when the pointer wanders off.
			// A bar that tracked its own press would be a second state machine, and
			// a second one is a second set of rules.
			bool isHovered = UpdateInteraction(id, bounds, isEnabled, out bool isPressed);
			bool wasChanged = false;

			if (isPressed && input.WasMouseButtonPressed)
			{
				// WHICH PIXEL THE DRAG GRABBED is decided ONCE, on the press: the
				// thumb when the pointer was on it (so the thumb does not jump under
				// the hand), the centre of the thumb when the press was on the track
				// (so the thumb comes to the pointer).
				UiRect pressedThumb = GetScrollbarThumb(bounds, trackLength, thumbFraction, value, isVertical);
				scrollbarDragOffsetPixels = pressedThumb.Contains(input.MousePosition)
					? (isVertical ? input.MousePosition.Y - pressedThumb.Top : input.MousePosition.X - pressedThumb.Left)
					: ((isVertical ? pressedThumb.Height : pressedThumb.Width) * 0.5f);
				draggingScrollbarId = id;

				// A press on the TRACK moves the value in the same frame it lands,
				// which is what a person sees: the thumb appears under the pointer
				// rather than one frame later.
				wasChanged = ApplyScrollbarValueFromPointer(id, bounds, trackLength, thumbFraction, isVertical, ref value);
			}

			if (draggingScrollbarId == id)
			{
				if (!input.IsMouseButtonDown)
				{
					// The button came up: the drag ends, and the press it held ends
					// with it (which is what raises Up exactly once).
					ReleasePress(id);
					draggingScrollbarId = InvalidId;
				}
				else if (!input.WasMouseButtonPressed)
				{
					wasChanged |= ApplyScrollbarValueFromPointer(id, bounds, trackLength, thumbFraction, isVertical, ref value);
				}
			}

			Rectangle(bounds, theme.InputColor);
			Color thumbColor = !isEnabled
				? theme.SurfaceDisabledColor
				: ((draggingScrollbarId == id || isHovered) ? theme.AccentColor : theme.SurfaceHoverColor);
			UiRect pThumb = GetScrollbarThumb(bounds, trackLength, thumbFraction, value, isVertical);
			UiRect pInsetThumb = isVertical && pThumb.Width > 5.0f
				? new UiRect(pThumb.Left + 2.0f, pThumb.Top + 1.0f, pThumb.Width - 4.0f, MathF.Max(2.0f, pThumb.Height - 2.0f))
				: (!isVertical && pThumb.Height > 5.0f
					? new UiRect(pThumb.Left + 1.0f, pThumb.Top + 2.0f, MathF.Max(2.0f, pThumb.Width - 2.0f), pThumb.Height - 4.0f)
					: pThumb);
			Rectangle(pInsetThumb, thumbColor);
			return wasChanged;
		}

		/// <summary>
		/// Writes the value the pointer position implies and reports whether it
		/// CHANGED, raising the value event exactly once when it did.
		/// </summary>
		private bool ApplyScrollbarValueFromPointer(
			int id,
			UiRect bounds,
			float trackLength,
			float thumbFraction,
			bool isVertical,
			ref float value)
		{
			float newValue = Math.Clamp(
				GetScrollbarValueFromPointer(bounds, trackLength, thumbFraction, isVertical), 0.0f, 1.0f);
			if (newValue == value)
			{
				return false;
			}

			value = newValue;
			RaiseValueEvent(id, UiValueEventKind.Scroll, value, false);
			return true;
		}

		/// <summary>The thumb's rectangle: as long as the fraction says, never shorter than the minimum, slid by the value.</summary>
		private UiRect GetScrollbarThumb(UiRect bounds, float trackLength, float thumbFraction, float value, bool isVertical)
		{
			float fraction = Math.Clamp(thumbFraction, 0.05f, 1.0f);
			float thumbLength = MathF.Min(trackLength, MathF.Max(ScrollbarMinimumThumbPixels, trackLength * fraction));
			float travel = MathF.Max(0.0f, trackLength - thumbLength);
			value = Math.Clamp(value, 0.0f, 1.0f);

			return isVertical
				? new UiRect(bounds.Left, bounds.Top + (travel * value), MathF.Min(ScrollbarThickness, bounds.Width), thumbLength)
				: new UiRect(bounds.Left + (travel * value), bounds.Top, thumbLength, MathF.Min(ScrollbarThickness, bounds.Height));
		}

		/// <summary>
		/// The value the pointer's position implies, keeping the pixel the drag
		/// grabbed. The travel is what the track has left once the thumb is on it,
		/// so the thumb can never be dragged past either end.
		/// </summary>
		private float GetScrollbarValueFromPointer(UiRect bounds, float trackLength, float thumbFraction, bool isVertical)
		{
			float fraction = Math.Clamp(thumbFraction, 0.05f, 1.0f);
			float thumbLength = MathF.Min(trackLength, MathF.Max(ScrollbarMinimumThumbPixels, trackLength * fraction));
			float travel = MathF.Max(0.0f, trackLength - thumbLength);
			if (travel <= 0.0f)
			{
				return 0.0f;
			}

			float pointerAlongTrack = (isVertical ? input.MousePosition.Y : input.MousePosition.X) -
				(isVertical ? bounds.Top : bounds.Left);
			return (pointerAlongTrack - scrollbarDragOffsetPixels) / travel;
		}
	}
}
