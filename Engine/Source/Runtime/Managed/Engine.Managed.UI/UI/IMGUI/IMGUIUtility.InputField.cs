using System;

using VspEngine.Rendering;

namespace VspEngine.UI.IMGUI
{
	/// <summary>
	/// THE INPUT FIELD: a single line of editable text.
	///
	/// FOCUS IS THE WHOLE WIDGET. The frame's typed characters are DRAINED when the
	/// frame's input is captured (<see cref="UiInputState.Capture"/>), so two fields
	/// that both read them would split one keystroke between them; only the field
	/// whose id is the frame's focused one
	/// (<see cref="IMGUIUtility.FocusedId"/>) consumes them. A press inside takes
	/// the focus, a press anywhere else gives it up.
	///
	/// THE CARET SITS AT THE END of the run: typing appends and backspace deletes
	/// the last code point, edited by CODE POINT rather than by UTF-16 unit so an
	/// astral character (an emoji) is inserted and deleted whole instead of leaving
	/// half a surrogate pair. Placing the caret with the pointer is the next step
	/// for this control, not something it claims to do.
	///
	/// The value is a LITERAL: what a person types is data and is never looked up as
	/// a translation key.
	/// </summary>
	public sealed partial class IMGUIUtility
	{
		// Keep the previous field until it can commit, even if the new field
		// is drawn first. Only the focused field carries text into the next frame.
		private (int Id, string Text) previousEdit, currentEdit;
		private int submitId;

		/// <summary>Commit the focused field when it is drawn this frame, including any new input.</summary>
		public void SubmitFocusedField() => submitId = focusedId;

		private bool BufferedField(int id, UiRect bounds, string shown, Font? font, bool enabled, out string text)
		{
			bool editing = id != InvalidId && previousEdit.Id == id;
			text = editing ? previousEdit.Text : string.Empty;
			bool submitted = DrawInputField(id, bounds, ref text, font, shown, enabled, true);
			if (focusedId == id && !submitted)
			{
				currentEdit = (id, text);
				return false;
			}
			if (submitted) SetFocus(InvalidId);
			return (editing || submitted) && text.Length > 0;
		}

		/// <summary>Longest value an input field keeps, in UTF-16 units.</summary>
		public int InputFieldMaximumLength { get; set; } = 256;

		/// <summary>
		/// True on the frame the field was SUBMITTED (enter pressed while focused).
		/// The value is edited through <paramref name="value"/>, which is what makes
		/// it immediate mode.
		/// </summary>
		public bool InputFieldControl(
			int id,
			UiRect bounds,
			ref string value,
			Font? font = null,
			string placeholder = "",
			bool isEnabled = true) =>
			DrawInputField(id, bounds, ref value, font, placeholder, isEnabled, false);

		/// <summary>Input field with extra inner padding reserved for inline icons or badges.</summary>
		public bool InputFieldControl(
			int id,
			UiRect bounds,
			ref string value,
			Font? font,
			string placeholder,
			bool isEnabled,
			float leftInset,
			float rightInset) =>
			DrawInputField(id, bounds, ref value, font, placeholder, isEnabled, false, leftInset, rightInset);

		private bool DrawInputField(int id, UiRect bounds, ref string value, Font? font, string placeholder, bool isEnabled, bool buffered, float leftInset = 0.0f, float rightInset = 0.0f)
		{
			value ??= string.Empty;
			bool isFocused = UpdateFocus(id, bounds, isEnabled);

			// THE CARET IS CLAMPED TO THE RUN EVERY FRAME, including the one the field
			// took the focus on: <see cref="UpdateFocus"/> marks a freshly focused field
			// with the largest index it can, and this is where that becomes "at the end
			// of what the field already holds". Without it a field that took the focus
			// with text in it would delete from the FRONT until the caret caught up.
			if (isFocused)
			{
				caretIndex = Math.Clamp(caretIndex, 0, value.Length);
			}

			bool wasSubmitted = isFocused && (ApplyTypedText(ref value) || (submitId != InvalidId && submitId == id));

			bool isHovered = IsPointerOver(bounds, isEnabled);
			Color vFill = !isEnabled
				? theme.SurfaceDisabledColor
				: (isFocused ? theme.InputColor : (isHovered ? theme.InputHoverColor : theme.InputColor));
			Rectangle(bounds, vFill);

			// The frame doubles as the focus indicator: the accent while the field
			// takes typed characters, a softened accent on hover, hairline otherwise.
			Color vBorder = !isEnabled
				? theme.BorderColor
				: (isFocused ? theme.AccentColor : (isHovered ? theme.AccentMutedColor : theme.BorderColor));
			Border(bounds, vBorder, theme.LineThickness);

			if (font != null && font.IsValid)
			{
				float textTop = bounds.Top + MathF.Max(0.0f, (bounds.Height - font.LineHeight) * 0.5f);
				float textLeft = bounds.Left + theme.ControlPaddingX + MathF.Max(0.0f, leftInset);

				bool showPlaceholder = value.Length == 0 && (buffered || !isFocused);
				float width = MathF.Max(0, bounds.Width - (theme.ControlPaddingX * 2) - MathF.Max(0.0f, leftInset) - MathF.Max(0.0f, rightInset));
				string visibleText = showPlaceholder ? Ellipsize(font, placeholder, width) : ClipToBounds(font, value, width);
				var textColor = showPlaceholder && (!buffered || isFocused) ? theme.TextMutedColor : theme.TextColor;
				Label(font, visibleText, new System.Numerics.Vector2(textLeft, textTop),
					isEnabled ? textColor : theme.TextDisabledColor);

				if (isFocused)
				{
					float caretLeft = MathF.Min(
						textLeft + MeasureTextWidth(font, visibleText),
						bounds.Right - theme.ControlPaddingX - MathF.Max(0.0f, rightInset));
					Rectangle(
						new UiRect(caretLeft, bounds.Top + theme.ControlPaddingY, theme.LineThickness,
							MathF.Max(0.0f, bounds.Height - (theme.ControlPaddingY * 2.0f))),
						theme.AccentColor);
				}
			}

			return wasSubmitted;
		}

		/// <summary>
		/// The tail of the run that fits the given width, so a long value shows what
		/// was typed LAST - which is where the caret is.
		/// </summary>
		private static string ClipToBounds(Font? font, string text, float maximumWidth)
		{
			if (font == null || !font.IsValid || text.Length == 0 || maximumWidth <= 0.0f)
			{
				return text;
			}

			if (MeasureTextWidth(font, text) <= maximumWidth)
			{
				return text;
			}

			int startIndex = 0;
			while (startIndex < text.Length &&
				MeasureTextWidth(font, text.Substring(startIndex)) > maximumWidth)
			{
				++startIndex;
			}

			return text.Substring(startIndex);
		}

		/// <summary>
		/// Takes this frame's typed characters, a backspace and an enter, editing the
		/// run by CODE POINT. Returns true when enter was pressed.
		/// </summary>
		private bool ApplyTypedText(ref string value)
		{
			if (input.WasBackspacePressed && caretIndex > 0)
			{
				int removeCount = 1;
				if (caretIndex >= 2 &&
					char.IsLowSurrogate(value[caretIndex - 1]) &&
					char.IsHighSurrogate(value[caretIndex - 2]))
				{
					removeCount = 2;
				}

				value = value.Remove(caretIndex - removeCount, removeCount);
				caretIndex -= removeCount;
			}

			string typedText = input.TypedText ?? string.Empty;
			for (int index = 0; index < typedText.Length; ++index)
			{
				char character = typedText[index];

				// Control characters are keys, not text (enter is handled below).
				if (char.IsControl(character) || value.Length >= InputFieldMaximumLength)
				{
					continue;
				}

				if (char.IsHighSurrogate(character) &&
					index + 1 < typedText.Length &&
					char.IsLowSurrogate(typedText[index + 1]))
				{
					value = value.Insert(caretIndex, typedText.Substring(index, 2));
					caretIndex += 2;
					++index;
				}
				else
				{
					value = value.Insert(caretIndex, character.ToString());
					++caretIndex;
				}
			}

			return input.WasEnterPressed;
		}
	}
}
