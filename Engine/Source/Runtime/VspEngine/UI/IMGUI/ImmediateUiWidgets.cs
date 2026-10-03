using System;

namespace VspEngine.UI.IMGUI
{
	/// <summary>
	/// THE WIDGETS of immediate mode: a button, a check box and a slider.
	///
	/// Each one is a call, not an object: it is drawn and it reacts within the
	/// frame that calls it, and it keeps its state in the CALLER's variable. What
	/// they share - hover, press, drag, click - lives in
	/// ImmediateUiInteraction.cs, so a widget here is only what makes it THAT
	/// widget: a surface, a box, a thumb.
	///
	/// The value-carrying widgets raise <see cref="ImmediateUi.ValueChanged"/>; the
	/// button raises Click through <see cref="ImmediateUi.PointerEvent"/>. Their
	/// bool return values are unchanged, so an existing caller that ignored the
	/// events still works.
	/// </summary>
	public sealed partial class ImmediateUi
	{
		/// <summary>
		/// A button. True on the frame it was CLICKED - a press that began inside it
		/// and a release that lands inside it still - which is the same rule the
		/// retained-mode Button follows, so the two feel the same.
		/// </summary>
		public bool Button(int id, UiRect rect, bool isEnabled = true)
		{
			bool isHovered = UpdateInteraction(id, rect, isEnabled, out bool isPressed);
			bool wasClicked = CompleteClick(id, isHovered, isPressed);

			Rectangle(rect, ResolveSurfaceColor(isEnabled, isHovered, isPressed));
			Border(rect, theme.BorderColor, theme.LineThickness);
			return wasClicked;
		}

		/// <summary>
		/// A check box. True on the frame the value CHANGED. The new value is written
		/// through <paramref name="value"/>, which is what makes it immediate mode:
		/// the caller's own variable is the widget's state. A change also raises
		/// <see cref="ImmediateUi.ValueChanged"/>.
		/// </summary>
		public bool Toggle(int id, UiRect rect, ref bool value, bool isEnabled = true)
		{
			const float BoxSize = 16.0f;

			bool isHovered = UpdateInteraction(id, rect, isEnabled, out bool isPressed);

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
				activeId = 0;
				isDraggingActive = false;
			}

			Rectangle(rect, ResolveSurfaceColor(isEnabled, isHovered, isPressed));

			float boxTop = rect.Top + ((rect.Height - BoxSize) * 0.5f);
			UiRect box = new UiRect(rect.Left + theme.ControlPaddingX, boxTop, BoxSize, BoxSize);
			Rectangle(box, !isEnabled
				? theme.SurfaceDisabledColor
				: (value ? theme.AccentColor : theme.SurfacePressedColor));
			Border(box, theme.BorderColor, theme.LineThickness);
			return wasChanged;
		}

		/// <summary>
		/// A horizontal slider. True on the frame the value CHANGED; the value is
		/// written through <paramref name="value"/>. Dragging is a press that began
		/// inside it and is still down, so the pointer may leave the rectangle
		/// without the drag stopping - which is what a slider is for. A change also
		/// raises <see cref="ImmediateUi.ValueChanged"/>.
		/// </summary>
		public bool Slider(int id, UiRect rect, ref float value, float minimum, float maximum, bool isEnabled = true)
		{
			const float ThumbHalfWidth = 6.0f;

			bool isHovered = UpdateInteraction(id, rect, isEnabled, out bool isPressed);

			// The track the pointer travels: the rectangle less the thumb, so the two
			// ends are reachable.
			float travel = MathF.Max(1.0f, rect.Width - (ThumbHalfWidth * 2.0f));

			bool wasChanged = false;
			if (isPressed && input.IsMouseButtonDown)
			{
				float t = Math.Clamp((input.MousePosition.X - (rect.Left + ThumbHalfWidth)) / travel, 0.0f, 1.0f);
				float newValue = minimum + ((maximum - minimum) * t);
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
				activeId = 0;
				isDraggingActive = false;
			}

			float fraction = maximum > minimum ? Math.Clamp((value - minimum) / (maximum - minimum), 0.0f, 1.0f) : 0.0f;
			float thumbLeft = rect.Left + ThumbHalfWidth + (fraction * travel) - ThumbHalfWidth;

			Rectangle(rect, !isEnabled ? theme.SurfaceDisabledColor : theme.SurfacePressedColor);
			Rectangle(
				new UiRect(thumbLeft, rect.Top, ThumbHalfWidth * 2.0f, rect.Height),
				!isEnabled ? theme.SurfaceDisabledColor : (isPressed || isHovered ? theme.AccentColor : theme.SurfaceHoverColor));
			return wasChanged;
		}
	}
}
