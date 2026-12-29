using System;
using System.Globalization;

namespace VspEngine.UI.IMGUI
{
	/// <summary>
	/// THE NUMERIC FIELD: an integer or floating-point input with a range, committed
	/// on ENTER or when the field loses the focus.
	///
	/// WHY IT IS NOT A PLAIN INPUT FIELD. A number is a VALUE rather than a run of
	/// text: it has a range, it has a shape, and half-typed text is not a number. So
	/// the text is a BUFFER that exists while the field is being edited, the value is
	/// what the caller's variable holds the rest of the time, and the commit parses,
	/// clamps and writes it back. Committing on every keystroke would refuse "-" on
	/// the way to "-12" and "1." on the way to "1.5".
	///
	/// TYPING REPLACES THE VALUE. The frame the field takes the focus its buffer is
	/// empty and the value it holds is shown as the field's PLACEHOLDER, so what a
	/// person types IS the new number instead of being appended to the old one - and
	/// an empty field that is committed is "no change" rather than a mistake.
	///
	/// Text that is not a number is REFUSED with the reason logged and the field
	/// keeps the value it had: an inspector that turned a typo into zero would lose
	/// work without saying so.
	/// </summary>
	public sealed partial class IMGUIUtility
	{
		/// <summary>
		/// Whole-number input. True on the frame the VALUE changed; the new value is
		/// clamped to [minimum, maximum] and written back.
		/// </summary>
		public bool IntFieldControl(
			int id,
			UiRect bounds,
			ref int value,
			int minimum = int.MinValue,
			int maximum = int.MaxValue,
			Font? font = null,
			bool isEnabled = true)
		{
			if (maximum < minimum)
			{
				(minimum, maximum) = (maximum, minimum);
			}

			string shownValue = value.ToString(CultureInfo.InvariantCulture);
			if (!BufferedField(id, bounds, shownValue, font, isEnabled, out string text)) return false;

			if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedValue))
			{
				Debug.LogError("IMGUIUtility: '" + text + "' is not a whole number, so the field keeps " + shownValue + ".");
				return false;
			}

			int clampedValue = Math.Clamp(parsedValue, minimum, maximum);
			if (clampedValue == value)
			{
				return false;
			}

			value = clampedValue;
			RaiseValueEvent(id, UiValueEventKind.Number, value, false);
			return true;
		}

		/// <summary>
		/// Floating-point input with a fixed number of decimals, so what a person sees
		/// is what is stored rather than a run of binary noise. True on the frame the
		/// VALUE changed.
		/// </summary>
		public bool FloatFieldControl(
			int id,
			UiRect bounds,
			ref float value,
			float minimum = float.MinValue,
			float maximum = float.MaxValue,
			int decimals = -1,
			Font? font = null,
			bool isEnabled = true)
		{
			if (maximum < minimum)
			{
				(maximum, minimum) = (minimum, maximum);
			}
			int usedDecimals = Math.Clamp(decimals < 0 ? ConfiguredNumericFieldDecimals : decimals, 0, 6);

			string shownValue = FormatFloat(value, usedDecimals);
			// Keep the sign and integer part visible in narrow vector fields.
			if (usedDecimals > 0 && MeasureTextWidth(font, shownValue) > bounds.Width - 2 * theme.ControlPaddingX)
				shownValue = shownValue.TrimEnd('0').TrimEnd('.');
			if (!BufferedField(id, bounds, shownValue, font, isEnabled, out string text)) return false;

			if (!float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out float parsedValue) ||
				!float.IsFinite(parsedValue))
			{
				Debug.LogError("IMGUIUtility: '" + text + "' is not a number, so the field keeps " + shownValue + ".");
				return false;
			}

			float clampedValue = Math.Clamp(parsedValue, minimum, maximum);
			if (clampedValue == value)
			{
				return false;
			}

			value = clampedValue;
			RaiseValueEvent(id, UiValueEventKind.Number, value, false);
			return true;
		}

		/// <summary>A number with a fixed number of decimals and a point as the decimal separator, whatever the machine's locale is.</summary>
		public static string FormatFloat(float value, int decimals) =>
			float.IsFinite(value)
				? value.ToString("F" + Math.Clamp(decimals, 0, 6).ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture)
				: "0";
	}
}
