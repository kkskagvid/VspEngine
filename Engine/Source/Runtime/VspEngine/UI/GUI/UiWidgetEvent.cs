namespace VspEngine.UI
{
	/// <summary>What a retained-mode widget reported.</summary>
	public enum UiWidgetEventKind
	{
		/// <summary>The pointer moved onto the widget.</summary>
		Hover,

		/// <summary>The widget was activated (a button clicked, a panel's title bar grabbed).</summary>
		Click,

		/// <summary>A widget that carries a value changed it.</summary>
		ValueChanged,

		/// <summary>A container was moved.</summary>
		Moved,

		/// <summary>A container was resized.</summary>
		Resized,

		/// <summary>A container was shown or hidden.</summary>
		VisibilityChanged,
	}

	/// <summary>
	/// ONE EVENT from a retained-mode element - the GUI layer's counterpart of the
	/// immediate-mode events. It carries the element itself, so a subscriber that
	/// listens to a subtree can tell which child spoke, and a value for the kinds
	/// that carry one.
	///
	/// It is a struct, so raising one allocates nothing.
	/// </summary>
	public readonly struct UiWidgetEvent
	{
		/// <summary>The element the event is about.</summary>
		public readonly UiElement Widget;

		/// <summary>What happened to it.</summary>
		public readonly UiWidgetEventKind Kind;

		/// <summary>The value, for the kinds that carry one (a toggle's state, a slider's value).</summary>
		public readonly float Value;

		public UiWidgetEvent(UiElement widget, UiWidgetEventKind kind, float value = 0.0f)
		{
			Widget = widget;
			Kind = kind;
			Value = value;
		}

		public override string ToString() =>
			"UiWidgetEvent(" + (Widget != null ? Widget.Name : "null") + ", " + Kind + ", value=" + Value + ")";
	}
}
