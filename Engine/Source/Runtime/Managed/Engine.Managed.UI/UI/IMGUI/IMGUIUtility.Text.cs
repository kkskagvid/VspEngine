using System;

namespace VspEngine.UI.IMGUI
{
	/// <summary>
	/// TEXT MEASUREMENT for the controls, in one place.
	///
	/// A control that centres, truncates or wraps a run has to ask how wide it is,
	/// and the answer comes from the face the native text service rasterized
	/// (<see cref="Font.Measure"/>). Keeping the question here means the controls
	/// share one definition of "how wide is this run" instead of each one calling
	/// the native measurement and interpreting its out-parameters differently.
	///
	/// Nothing throws: a missing font measures zero, which draws no text rather
	/// than a wrong position.
	/// </summary>
	public sealed partial class IMGUIUtility
	{
		/// <summary>
		/// Width of a run of text in pixels; 0 when it cannot be measured. It is PUBLIC
		/// because a composite that lays out its own rows - a menu bar whose drop-down has
		/// to be as wide as its widest item - has to measure the same way the controls do.
		/// </summary>
		public static float MeasureTextWidth(Font? font, string text)
		{
			if (font == null || !font.IsValid || string.IsNullOrEmpty(text))
			{
				return 0.0f;
			}

			return font.Measure(text, out float width, out float _) ? width : 0.0f;
		}

		/// <summary>
		/// The run TRIMMED with an ellipsis so it fits the given width. It is a
		/// character-at-a-time walk rather than a call into the text service, because
		/// the answer is only ever used to decide what to draw and never measured
		/// again.
		/// </summary>
		internal static string Ellipsize(Font? font, string text, float maximumWidth)
		{
			if (font == null || !font.IsValid || string.IsNullOrEmpty(text) || maximumWidth <= 0.0f)
			{
				return text;
			}

			if (MeasureTextWidth(font, text) <= maximumWidth)
			{
				return text;
			}

			string ellipsis = ConfiguredEllipsis;
			float ellipsisWidth = MeasureTextWidth(font, ellipsis);
			if (ellipsisWidth >= maximumWidth)
			{
				return ellipsis;
			}

			int lowIndex = 0;
			int highIndex = text.Length;
			while (lowIndex < highIndex)
			{
				int middleIndex = (lowIndex + highIndex + 1) / 2;
				if (MeasureTextWidth(font, text.Substring(0, middleIndex)) + ellipsisWidth <= maximumWidth)
				{
					lowIndex = middleIndex;
				}
				else
				{
					highIndex = middleIndex - 1;
				}
			}

			return text.Substring(0, lowIndex) + ellipsis;
		}
	}
}
