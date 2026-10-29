using System;
using System.Numerics;
using VspEngine.Rendering;

namespace VspEngine.UI
{
	/// <summary>
	/// A single-line text field: the value it holds, the caret, and the pointer
	/// rule that decides when it is the one receiving typed characters.
	///
	/// FOCUS is the whole state machine, and it is EXPLICIT: a press inside the
	/// field takes it, a press outside gives it up, and only the focused field
	/// consumes the frame's typed characters. That exclusivity is not a
	/// convenience - the typed queue is DRAINED when the frame's input is
	/// captured (<see cref="UiInputState.Capture"/>), so two fields that both read
	/// it would split one keystroke between them.
	///
	/// The value is a LITERAL string: what a person types is data and is never
	/// looked up as a translation key. The optional placeholder IS a key, because
	/// a prompt is interface text.
	///
	/// The caret sits at the END of the value: typing appends and backspace
	/// deletes the last code point. Placing the caret with the pointer (and
	/// selecting with it) is the next step for this widget, not something it
	/// claims to do.
	/// </summary>
	public class InputField : UiElement
	{
		private readonly Text text;
		private string fieldValue = string.Empty;
		private bool isFocused;
		private int caretIndex;

		public InputField()
			: this(string.Empty)
		{
		}

		public InputField(string placeholderTranslationKey)
		{
			Name = "InputField";

			text = new Text
			{
				Name = "InputFieldText",
				Alignment = UiTextAlignment.Left,
				VerticalAlignment = UiTextVerticalAlignment.Middle,
			};
			AddChild(text);

			PlaceholderTranslationKey = placeholderTranslationKey;
		}

		/// <summary>Raised whenever <see cref="Value"/> changes - by typing or by code.</summary>
		public event Action<InputField>? TextChanged;

		/// <summary>Raised when enter is pressed while the field has focus.</summary>
		public event Action<InputField>? Submitted;

		/// <summary>Raised when the field takes or gives up focus.</summary>
		public event Action<InputField>? FocusChanged;

		/// <summary>Key the placeholder is translated from; empty means "no placeholder".</summary>
		public string PlaceholderTranslationKey { get; set; } = string.Empty;

		/// <summary>The text the field holds. Setting it raises <see cref="TextChanged"/>.</summary>
		public string Value
		{
			get => fieldValue;
			set
			{
				string newValue = value ?? string.Empty;
				if (newValue == fieldValue)
				{
					return;
				}

				fieldValue = newValue;
				caretIndex = Math.Min(caretIndex, fieldValue.Length);
				TextChanged?.Invoke(this);
			}
		}

		/// <summary>True while this field is the one typed characters go to.</summary>
		public bool IsFocused => isFocused;

		/// <summary>Longest value the field keeps, in UTF-16 units.</summary>
		public int MaxLength { get; set; } = 256;

		/// <summary>Gives the field focus, wherever the pointer is.</summary>
		public void Focus()
		{
			if (isFocused)
			{
				return;
			}
			isFocused = true;
			caretIndex = fieldValue.Length;
			FocusChanged?.Invoke(this);
		}

		/// <summary>Takes focus away; what the field holds is kept.</summary>
		public void Blur()
		{
			if (!isFocused)
			{
				return;
			}
			isFocused = false;
			FocusChanged?.Invoke(this);
		}

		protected override void OnUpdate(UiInputState input, UiTheme theme)
		{
			// The text is inset by the control padding, so it never touches the frame.
			text.Bounds = new UiRect(
				theme.ControlPaddingX,
				theme.ControlPaddingY,
				MathF.Max(0.0f, Bounds.Width - (theme.ControlPaddingX * 2.0f)),
				MathF.Max(0.0f, Bounds.Height - (theme.ControlPaddingY * 2.0f)));

			if (!IsEnabled)
			{
				Blur();
				RefreshText(theme);
				return;
			}

			// A press inside takes focus, a press anywhere else gives it up - which
			// is what a person expects and what keeps the typed queue unambiguous.
			if (input.WasMouseButtonPressed)
			{
				if (IsHovered)
				{
					Focus();
				}
				else
				{
					Blur();
				}
			}

			if (isFocused)
			{
				ApplyTypedText(input);
			}

			RefreshText(theme);
		}

		protected override void OnDraw(UiDrawList drawList, UiTheme theme, Matrix4x4 projection)
		{
			if (AbsoluteBounds.Width <= 0.0f || AbsoluteBounds.Height <= 0.0f)
			{
				return;
			}

			int solidSlot = OwningCanvas?.SolidTextureBindlessSlot ?? -1;
			if (solidSlot < 0)
			{
				return;
			}

			Color fillColor = ResolveFillColor(theme);
			drawList.AddRectangle(AbsoluteBounds, UiTheme.ToVector(fillColor), solidSlot, projection);

			// The frame doubles as the focus indicator: the accent while the field
			// takes typed characters, the usual hairline otherwise.
			Vector4 borderColor = UiTheme.ToVector(isFocused ? theme.AccentColor : theme.BorderColor);
			float thickness = theme.LineThickness;
			UiRect bounds = AbsoluteBounds;
			drawList.AddRectangle(new UiRect(bounds.Left, bounds.Top, bounds.Width, thickness), borderColor, solidSlot, projection);
			drawList.AddRectangle(new UiRect(bounds.Left, bounds.Bottom - thickness, bounds.Width, thickness), borderColor, solidSlot, projection);
			drawList.AddRectangle(new UiRect(bounds.Left, bounds.Top, thickness, bounds.Height), borderColor, solidSlot, projection);
			drawList.AddRectangle(new UiRect(bounds.Right - thickness, bounds.Top, thickness, bounds.Height), borderColor, solidSlot, projection);

			if (!isFocused)
			{
				return;
			}

			// The caret: a one-pixel rule after the text. The width comes from the
			// child's LAST layout, so the caret follows the text by one frame - which
			// is invisible at frame rates and keeps the widget from measuring text twice.
			float caretLeft = MathF.Min(
				bounds.Left + theme.ControlPaddingX + text.MeasuredWidth,
				bounds.Right - theme.ControlPaddingX);
			float caretHeight = MathF.Max(0.0f, bounds.Height - (theme.ControlPaddingY * 2.0f));
			drawList.AddRectangle(
				new UiRect(caretLeft, bounds.Top + theme.ControlPaddingY, thickness, caretHeight),
				UiTheme.ToVector(theme.TextColor),
				solidSlot,
				projection);
		}

		/// <summary>
		/// Takes this frame's typed characters, a backspace and an enter. It edits
		/// the value by CODE POINT, not by UTF-16 unit, so an astral character (an
		/// emoji) is inserted and deleted whole instead of leaving half a pair.
		/// </summary>
		private void ApplyTypedText(UiInputState input)
		{
			if (input.WasBackspacePressed && caretIndex > 0)
			{
				int removeCount = 1;
				if (caretIndex >= 2 &&
					char.IsLowSurrogate(fieldValue[caretIndex - 1]) &&
					char.IsHighSurrogate(fieldValue[caretIndex - 2]))
				{
					removeCount = 2;
				}

				fieldValue = fieldValue.Remove(caretIndex - removeCount, removeCount);
				caretIndex -= removeCount;
				TextChanged?.Invoke(this);
			}

			string typedText = input.TypedText;
			for (int index = 0; index < typedText.Length; ++index)
			{
				char character = typedText[index];

				// Control characters are keys, not text (enter is handled below).
				if (char.IsControl(character))
				{
					continue;
				}
				if (fieldValue.Length >= MaxLength)
				{
					break;
				}

				if (char.IsHighSurrogate(character) &&
					index + 1 < typedText.Length &&
					char.IsLowSurrogate(typedText[index + 1]))
				{
					fieldValue = fieldValue.Insert(caretIndex, typedText.Substring(index, 2));
					caretIndex += 2;
					++index;
				}
				else
				{
					fieldValue = fieldValue.Insert(caretIndex, character.ToString());
					++caretIndex;
				}

				TextChanged?.Invoke(this);
			}

			if (input.WasEnterPressed)
			{
				Submitted?.Invoke(this);
			}
		}

		/// <summary>
		/// Points the child at what the field shows this frame: the value, or the
		/// translated placeholder while it is empty and unfocused. The two are set
		/// together and one of them is always cleared, because a Text draws its key
		/// in preference to its literal.
		/// </summary>
		private void RefreshText(UiTheme theme)
		{
			bool showPlaceholder = !isFocused && fieldValue.Length == 0 && !string.IsNullOrEmpty(PlaceholderTranslationKey);
			if (showPlaceholder)
			{
				text.TranslationKey = PlaceholderTranslationKey;
				text.Literal = string.Empty;
				text.Color = theme.TextMutedColor;
				return;
			}

			text.TranslationKey = string.Empty;
			text.Literal = fieldValue;
			text.Color = IsEnabled ? theme.TextColor : theme.TextDisabledColor;
		}

		private Color ResolveFillColor(UiTheme theme)
		{
			if (!IsEnabled)
			{
				return theme.SurfaceDisabledColor;
			}
			if (isFocused)
			{
				return theme.SurfacePressedColor;
			}
			return IsHovered ? theme.SurfaceHoverColor : theme.SurfaceColor;
		}
	}
}
