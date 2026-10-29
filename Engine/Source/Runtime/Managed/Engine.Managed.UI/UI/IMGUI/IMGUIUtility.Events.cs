using System.Numerics;

namespace VspEngine.UI.IMGUI
{
	/// <summary>What happened to the pointer over a widget.</summary>
	public enum UiPointerEventKind
	{
		/// <summary>The pointer moved onto the widget.</summary>
		Enter,

		/// <summary>The pointer left the widget.</summary>
		Exit,

		/// <summary>The primary button went down over the widget.</summary>
		Down,

		/// <summary>The primary button came up while the widget held the press.</summary>
		Up,

		/// <summary>The press and the release both landed on the widget.</summary>
		Click,

		/// <summary>The pointer moved past the drag threshold while the widget held the press.</summary>
		Drag,
	}

	/// <summary>
	/// ONE POINTER EVENT of an immediate-mode frame: which widget it is about, what
	/// happened and where the pointer was. It is a struct so firing one allocates
	/// nothing.
	/// </summary>
	public readonly struct UiPointerEvent
	{
		/// <summary>The id the widget was submitted with.</summary>
		public readonly int WidgetId;

		/// <summary>What happened.</summary>
		public readonly UiPointerEventKind Kind;

		/// <summary>Where the pointer was, in UI pixel space.</summary>
		public readonly Vector2 Position;

		public UiPointerEvent(int widgetId, UiPointerEventKind kind, Vector2 position)
		{
			WidgetId = widgetId;
			Kind = kind;
			Position = position;
		}

		public override string ToString() =>
			"UiPointerEvent(widget=" + WidgetId + ", kind=" + Kind + ", at " + Position + ")";
	}

	/// <summary>Which value-carrying widget changed.</summary>
	public enum UiValueEventKind
	{
		/// <summary>An <see cref="IMGUIUtilityToggle"/>.
		Toggle,

		/// <summary>An <see cref="IMGUIUtilitySlider"/>.
		Slider,

		/// <summary>An <see cref="IMGUIUtilityScrollbar"/>.</summary>
		Scroll,

		/// <summary>A selection changed: a list box, a dropdown or a tree node.</summary>
		Selection,

		/// <summary>A colour changed: a colour picker or a colour field.</summary>
		Color,

		/// <summary>A number changed: an integer or floating-point numeric field.</summary>
		Number,
	}

	/// <summary>
	/// ONE VALUE-CHANGE EVENT: which widget changed and what it became, so a caller
	/// can react without polling the frame. A struct, like the pointer event.
	/// </summary>
	public readonly struct UiValueEvent
	{
		/// <summary>The id the widget was submitted with.</summary>
		public readonly int WidgetId;

		/// <summary>Which kind of widget changed.</summary>
		public readonly UiValueEventKind Kind;

		/// <summary>The new value: 0 or 1 for a toggle, the slider's value otherwise.</summary>
		public readonly float Value;

		/// <summary>The new state, for a toggle.</summary>
		public readonly bool IsOn;

		public UiValueEvent(int widgetId, UiValueEventKind kind, float value, bool isOn)
		{
			WidgetId = widgetId;
			Kind = kind;
			Value = value;
			IsOn = isOn;
		}

		public override string ToString() =>
			"UiValueEvent(widget=" + WidgetId + ", kind=" + Kind + ", value=" + Value + ")";
	}
}
