using System;
using System.Numerics;

using VspEngine.Rendering;

namespace VspEngine.UI.IMGUI
{
	/// <summary>
	/// THE INTERACTION STATE MACHINE of immediate mode: hover, press, drag and
	/// keyboard focus - and the EVENTS the transitions raise.
	///
	/// One widget is HOT (the pointer is over it), one is ACTIVE (it holds the
	/// press) and one is FOCUSED (it receives typed characters) at a time; who that
	/// is is decided as the widgets are submitted. This is the single place that
	/// bookkeeping lives, so every control in this directory reacts to the pointer
	/// and the keyboard the same way and none of them reimplements hit testing.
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
	public sealed partial class IMGUIUtility
	{
		/// <summary>Suppresses controls behind a modal menu while their geometry is still drawn.</summary>
		public bool IsInputBlocked { get; set; }
		/// <summary>Raised for every pointer event of the frame.</summary>
		public event Action<UiPointerEvent>? PointerEvent;

		/// <summary>Raised when a Toggle or a Slider changes value.</summary>
		public event Action<UiValueEvent>? ValueChanged;

		/// <summary>
		/// The hover/press/drag bookkeeping every control shares: marks this widget
		/// hot when the pointer is over it, takes the press when one starts inside,
		/// reports whether this widget is the one being pressed, and raises the
		/// pointer events that follow from it.
		/// </summary>
		internal bool UpdateInteraction(int id, UiRect rect, bool isEnabled, out bool isPressed)
		{
			bool isHovered = !IsInputBlocked && !IsPopupBlockingPointer && isFrameOpen && isEnabled && rect.Contains(input.MousePosition) && (drawList?.ContainsVisiblePoint(input.MousePosition) ?? true);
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
		/// The WHOLE click rule of a control that fires once, on the release: a press
		/// that began inside it and a release that lands inside it still. Returns true
		/// on the frame the click happened.
		/// </summary>
		internal bool IsClicked(int id, UiRect rect, bool isEnabled)
		{
			bool isHovered = UpdateInteraction(id, rect, isEnabled, out bool isPressed);
			return CompleteClick(id, isHovered, isPressed);
		}

		/// <summary>
		/// Runs the shared hover/press/click state machine for a custom-rendered control
		/// without emitting default quads, returning true on click release.
		/// </summary>
		public bool InteractiveRegion(int id, UiRect rect, bool isEnabled, out bool isHovered, out bool isPressed)
		{
			isHovered = UpdateInteraction(id, rect, isEnabled, out isPressed);
			return CompleteClick(id, isHovered, isPressed);
		}

		/// <summary>True when the pointer is over this rectangle and the control is enabled.</summary>
		internal bool IsPointerOver(UiRect rect, bool isEnabled)
		{
			return !IsInputBlocked && !IsPopupBlockingPointer && isFrameOpen && isEnabled && rect.Contains(input.MousePosition) && (drawList?.ContainsVisiblePoint(input.MousePosition) ?? true);
		}

		/// <summary>
		/// Completes a press that is being released: raises Up, clears the active
		/// widget, and reports a CLICK when the release landed on the widget too.
		/// Returns true on the frame the click happened.
		/// </summary>
		internal bool CompleteClick(int id, bool isHovered, bool isPressed)
		{
			if (!isPressed || !input.WasMouseButtonReleased)
			{
				return false;
			}

			RaisePointerEvent(id, UiPointerEventKind.Up);
			activeId = InvalidId;
			isDraggingActive = false;

			if (!isHovered)
			{
				return false;
			}

			RaisePointerEvent(id, UiPointerEventKind.Click);
			return true;
		}

		/// <summary>
		/// Ends a press this widget was holding WITHOUT a click: the widget is the
		/// active one and the button came up. A control that owns its press over
		/// several frames (a scrollbar, a slider, an input field) calls this instead
		/// of <see cref="CompleteClick"/>, so it can still raise <c>Up</c>.
		/// </summary>
		internal bool ReleasePress(int id)
		{
			if (activeId != id || !input.WasMouseButtonReleased)
			{
				return false;
			}

			RaisePointerEvent(id, UiPointerEventKind.Up);
			activeId = InvalidId;
			isDraggingActive = false;
			return true;
		}

		/// <summary>
		/// The keyboard-focus rule, shared by every control that reads typed text:
		/// a press inside takes the focus, a press anywhere else gives it up. Returns
		/// true while this widget is the one typed characters go to.
		/// </summary>
		internal bool UpdateFocus(int id, UiRect rect, bool isEnabled)
		{
			bool wasFocused = focusedId == id;
			if (IsInputBlocked || IsPopupBlockingPointer) return false;

			if (!isFrameOpen || !isEnabled)
			{
				if (focusedId == id) focusedId = InvalidId;
				return false;
			}

			if (input.WasMouseButtonPressed)
			{
				if (rect.Contains(input.MousePosition) && (drawList?.ContainsVisiblePoint(input.MousePosition) ?? true))
				{
					focusedId = id;
				}
				else if (focusedId == id)
				{
					focusedId = InvalidId;
				}
			}

			bool isFocused = focusedId == id;
			if (isFocused && !wasFocused)
			{
				// A control that has just TAKEN the focus starts its caret at the END of
				// what it already holds: the clamp is the field's job (it knows how long
				// its text is), and this tells it that this is the frame it happened on.
				caretIndex = int.MaxValue;
			}

			return isFocused;
		}

		/// <summary>The surface colour of a control for its current state.</summary>
		internal Color ResolveSurfaceColor(bool isEnabled, bool isHovered, bool isPressed)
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

		internal void RaisePointerEvent(int widgetId, UiPointerEventKind kind)
		{
			PointerEvent?.Invoke(new UiPointerEvent(widgetId, kind, input.MousePosition));
		}

		internal void RaiseValueEvent(int widgetId, UiValueEventKind kind, float value, bool isOn)
		{
			ValueChanged?.Invoke(new UiValueEvent(widgetId, kind, value, isOn));
		}

		/// <summary>
		/// THE FRAME'S INPUT, for a caller that has to reason about the pointer over
		/// SEVERAL controls at once. The widgets never need it - a control asks the
		/// shared state machine whether it was clicked and gets an answer - but a
		/// composite that owns a multi-frame gesture of its own (the editor's draggable
		/// window, which moves on its title bar and resizes on its grip) has to read the
		/// press and the position the frame captured.
		///
		/// It is READ-only and it is the frame's: nothing a caller does here can change
		/// what the layer will report.
		/// </summary>
		public UiInputState FrameInput => IsInputBlocked || IsPopupBlockingPointer ? default : input;
	}
}
