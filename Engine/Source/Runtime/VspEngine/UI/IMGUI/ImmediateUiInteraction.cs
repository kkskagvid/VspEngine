using System;
using System.Numerics;

using VspEngine.Rendering;

namespace VspEngine.UI.IMGUI
{
	/// <summary>
	/// THE INTERACTION STATE MACHINE of immediate mode, and its EVENTS.
	///
	/// One widget is HOT (the pointer is over it) and one is ACTIVE (it holds the
	/// press) at a time; who that is is decided as the widgets are submitted. This
	/// is the single place that bookkeeping lives, so a Button, a Toggle and a
	/// Slider all react to the pointer the same way and none of them reimplements
	/// hit testing.
	///
	/// THE EVENTS a caller can subscribe to are
	///
	///   * <see cref="PointerEvent"/> - Enter, Exit, Down, Up, Click and Drag, each
	///     with the widget's id and the pointer position;
	///   * <see cref="ValueChanged"/> - a Toggle or a Slider reporting its new value.
	///
	/// Both are ordinary events over STRUCT arguments, so firing one allocates
	/// nothing per frame; subscribing allocates once, and with no subscriber the
	/// null-conditional call costs one test. Exit is fired from EndFrame so it also
	/// reaches a widget that is no longer submitted.
	///
	/// Nothing throws.
	/// </summary>
	public sealed partial class ImmediateUi
	{
		/// <summary>Raised for every pointer event of the frame.</summary>
		public event Action<UiPointerEvent>? PointerEvent;

		/// <summary>Raised when a Toggle or a Slider changes value.</summary>
		public event Action<UiValueEvent>? ValueChanged;

		/// <summary>
		/// The hover/press/drag bookkeeping every widget shares: marks this widget
		/// hot when the pointer is over it, takes the press when one starts inside,
		/// reports whether this widget is the one being pressed, and raises the
		/// pointer events that follow from it.
		/// </summary>
		private bool UpdateInteraction(int id, UiRect rect, bool isEnabled, out bool isPressed)
		{
			bool isHovered = isFrameOpen && isEnabled && rect.Contains(input.MousePosition);
			if (isHovered)
			{
				if (previousFrameHotId != id && hotId != id)
				{
					RaisePointerEvent(id, UiPointerEventKind.Enter);
				}
				hotId = id;
			}

			if (isHovered && input.WasMouseButtonPressed)
			{
				activeId = id;
				activePressPosition = input.MousePosition;
				isDraggingActive = false;
				RaisePointerEvent(id, UiPointerEventKind.Down);
			}

			isPressed = isFrameOpen && activeId == id;

			if (isPressed && !isDraggingActive && input.IsMouseButtonDown &&
				Vector2.Distance(input.MousePosition, activePressPosition) > theme.ClickDragThreshold)
			{
				// The press wandered: it is a drag now, which is what keeps a widget
				// from firing while the pointer is being used for something else.
				isDraggingActive = true;
				RaisePointerEvent(id, UiPointerEventKind.Drag);
			}

			return isHovered;
		}

		/// <summary>
		/// Completes a press that is being released: raises Up, clears the active
		/// widget, and reports a CLICK when the release landed on the widget too.
		/// Returns true on the frame the click happened.
		/// </summary>
		private bool CompleteClick(int id, bool isHovered, bool isPressed)
		{
			if (!isPressed || !input.WasMouseButtonReleased)
			{
				return false;
			}

			RaisePointerEvent(id, UiPointerEventKind.Up);
			activeId = 0;
			isDraggingActive = false;

			if (!isHovered)
			{
				return false;
			}

			RaisePointerEvent(id, UiPointerEventKind.Click);
			return true;
		}

		private void RaisePointerEvent(int widgetId, UiPointerEventKind kind)
		{
			PointerEvent?.Invoke(new UiPointerEvent(widgetId, kind, input.MousePosition));
		}

		private void RaiseValueEvent(int widgetId, UiValueEventKind kind, float value, bool isOn)
		{
			ValueChanged?.Invoke(new UiValueEvent(widgetId, kind, value, isOn));
		}

		private Color ResolveSurfaceColor(bool isEnabled, bool isHovered, bool isPressed)
		{
			if (!isEnabled)
			{
				return theme.SurfaceDisabledColor;
			}
			if (isPressed)
			{
				return theme.SurfacePressedColor;
			}
			return isHovered ? theme.SurfaceHoverColor : theme.SurfaceColor;
		}
	}
}
