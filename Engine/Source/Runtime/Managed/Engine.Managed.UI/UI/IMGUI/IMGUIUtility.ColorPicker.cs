using System;
using System.Globalization;
using System.Numerics;

using VspEngine.Rendering;

namespace VspEngine.UI.IMGUI
{
	/// <summary>Which part of a colour picker a drag is editing.</summary>
	public enum UiColorPickerRegion
	{
		/// <summary>Nothing.</summary>
		None,

		/// <summary>The saturation/value square.</summary>
		SaturationValue,

		/// <summary>The hue strip.</summary>
		Hue,

		/// <summary>The alpha strip.</summary>
		Alpha,
	}

	/// <summary>
	/// THE COLOUR PICKER: a saturation/value square, a hue strip and an alpha strip,
	/// each one draggable, writing a <see cref="Color"/> through the caller's
	/// variable.
	///
	/// THE HUE SURVIVES A GREY. A saturation/value square cannot say which hue a
	/// black or a white is - every hue is the same colour there - so the picker keeps
	/// the hue it last had in a small per-id memory of its own and reuses it while the
	/// square is dragged through grey. Without that, dragging a square to black and
	/// back would silently reset the hue to red.
	///
	/// The colour is written back as RGBA in 0..1, which is the shape every other
	/// part of the engine takes a colour in.
	/// </summary>
	public sealed partial class IMGUIUtility
	{
		/// <summary>The side of a picker's hue and alpha strips, in pixels.</summary>
		public float ColorPickerStripHeight { get; set; } = 14.0f;

		// The hue the picker is working in, per id, and which region the pointer
		// grabbed: a square dragged through grey has to remember a hue the colour
		// itself no longer carries.
		private int colorPickerId = InvalidId;
		private float colorPickerHue;
		private UiColorPickerRegion colorPickerDragRegion = UiColorPickerRegion.None;

		/// <summary>
		/// Draws a full picker in the given rectangle and reports whether the colour
		/// changed this frame.
		/// </summary>
		public bool ColorPickerControl(int id, UiRect bounds, ref Color color, bool showAlpha = true, bool isEnabled = true)
		{
			float stripHeight = MathF.Max(6.0f, ColorPickerStripHeight);
			float stripsHeight = showAlpha ? (stripHeight * 2.0f) + 4.0f : stripHeight + 2.0f;
			float squareHeight = bounds.Height - stripsHeight;
			if (bounds.Width <= 0.0f || squareHeight <= 0.0f)
			{
				return false;
			}

			UiRect squareBounds = new UiRect(bounds.Left, bounds.Top, bounds.Width, squareHeight);
			UiRect hueBounds = new UiRect(bounds.Left, squareBounds.Bottom + 2.0f, bounds.Width, stripHeight);
			UiRect alphaBounds = new UiRect(bounds.Left, hueBounds.Bottom + 2.0f, bounds.Width, stripHeight);

			if (colorPickerId != id)
			{
				colorPickerId = id;
				colorPickerHue = RgbToHue(color);
			}

			bool isHovered = UpdateInteraction(id, bounds, isEnabled, out bool isPressed);
			bool wasChanged = false;

			if (isEnabled && isPressed && input.WasMouseButtonPressed)
			{
				colorPickerDragRegion = ResolveColorPickerRegion(squareBounds, hueBounds, alphaBounds, showAlpha);
			}

			if (isEnabled && colorPickerDragRegion != UiColorPickerRegion.None && input.IsMouseButtonDown)
			{
				wasChanged = ApplyColorPickerDrag(squareBounds, hueBounds, alphaBounds, ref color);
			}

			if (!input.IsMouseButtonDown)
			{
				colorPickerDragRegion = UiColorPickerRegion.None;
			}

			// THE SQUARE: the hue at full value on the right, white along the top, so
			// the four corners are white, the hue, black and black.
			float hue = colorPickerHue;
			HsvToRgb(hue, 1.0f, 1.0f, out float hueRed, out float hueGreen, out float hueBlue);
			int checkerSteps = ConfiguredColorPickerCheckerSteps;
			for (int step = 0; step <= checkerSteps; ++step)
			{
				float t = step / (float)checkerSteps;
				// Each column is the hue blended towards white, drawn as a thin slice:
				// enough resolution that the square reads as a gradient at the sizes an
				// editor uses, without a texture the engine would have to own.
				float columnLeft = squareBounds.Left + (squareBounds.Width * t);
				float columnWidth = MathF.Max(1.0f, (squareBounds.Width / checkerSteps) + 1.0f);
				for (int shadeStep = 0; shadeStep <= checkerSteps; ++shadeStep)
				{
					float shade = shadeStep / (float)checkerSteps;
					float rowTop = squareBounds.Top + (squareBounds.Height * shade);
					float rowHeight = MathF.Max(1.0f, (squareBounds.Height / checkerSteps) + 1.0f);
					float red = (hueRed + ((1.0f - hueRed) * (1.0f - shade))) * (1.0f - t) + (t * 1.0f);
					float green = (hueGreen + ((1.0f - hueGreen) * (1.0f - shade))) * (1.0f - t) + (t * 1.0f);
					float blue = (hueBlue + ((1.0f - hueBlue) * (1.0f - shade))) * (1.0f - t) + (t * 1.0f);
					Rectangle(
						new UiRect(columnLeft, rowTop, columnWidth, rowHeight),
						new Color(red, green, blue, 1.0f));
				}
			}

			RgbToHsv(color, out float _, out float saturation, out float value);
			float markerX = squareBounds.Left + (saturation * squareBounds.Width);
			float markerY = squareBounds.Top + ((1.0f - value) * squareBounds.Height);
			Border(new UiRect(markerX - 3.0f, markerY - 3.0f, 6.0f, 6.0f), theme.TextOnAccentColor, theme.LineThickness);
			Border(squareBounds, theme.BorderColor, theme.LineThickness);

			// THE HUE STRIP: the six primaries, drawn as slices of the same width.
			int hueSteps = ConfiguredColorPickerHueSteps;
			for (int step = 0; step < hueSteps; ++step)
			{
				HsvToRgb(step / (float)hueSteps, 1.0f, 1.0f, out float red, out float green, out float blue);
				Rectangle(
					new UiRect(hueBounds.Left + (hueBounds.Width * step / hueSteps), hueBounds.Top,
						(hueBounds.Width / hueSteps) + 1.0f, hueBounds.Height),
					new Color(red, green, blue, 1.0f));
			}
			Rectangle(
				new UiRect(hueBounds.Left + (hueBounds.Width * (colorPickerHue / 360.0f)) - 2.0f, hueBounds.Top - 1.0f, 4.0f, hueBounds.Height + 2.0f),
				theme.TextOnAccentColor);
			Border(hueBounds, theme.BorderColor, theme.LineThickness);

			if (showAlpha)
			{
				// The alpha strip runs from transparent to the colour itself, so what a
				// person sees is the alpha they are choosing.
				Rectangle(alphaBounds, new Color(color.R, color.G, color.B, 0.0f));
				for (int step = 0; step < 16; ++step)
				{
					float t = step / 16.0f;
					Rectangle(
						new UiRect(alphaBounds.Left + (alphaBounds.Width * t), alphaBounds.Top,
							(alphaBounds.Width / 16.0f) + 1.0f, alphaBounds.Height),
						new Color(color.R, color.G, color.B, t));
				}
				Rectangle(
					new UiRect(alphaBounds.Left + (alphaBounds.Width * color.A) - 2.0f, alphaBounds.Top - 1.0f, 4.0f, alphaBounds.Height + 2.0f),
					theme.TextOnAccentColor);
				Border(alphaBounds, theme.BorderColor, theme.LineThickness);
			}

			if (wasChanged)
			{
				RaiseValueEvent(id, UiValueEventKind.Color, color.A, false);
			}
			return wasChanged;
		}

		private UiColorPickerRegion ResolveColorPickerRegion(UiRect squareBounds, UiRect hueBounds, UiRect alphaBounds, bool showAlpha)
		{
			if (squareBounds.Contains(input.MousePosition))
			{
				return UiColorPickerRegion.SaturationValue;
			}
			if (hueBounds.Contains(input.MousePosition))
			{
				return UiColorPickerRegion.Hue;
			}
			if (showAlpha && alphaBounds.Contains(input.MousePosition))
			{
				return UiColorPickerRegion.Alpha;
			}
			return UiColorPickerRegion.None;
		}

		private bool ApplyColorPickerDrag(UiRect squareBounds, UiRect hueBounds, UiRect alphaBounds, ref Color color)
		{
			switch (colorPickerDragRegion)
			{
				case UiColorPickerRegion.SaturationValue:
				{
					float saturation = Math.Clamp((input.MousePosition.X - squareBounds.Left) / MathF.Max(1.0f, squareBounds.Width), 0.0f, 1.0f);
					float value = 1.0f - Math.Clamp((input.MousePosition.Y - squareBounds.Top) / MathF.Max(1.0f, squareBounds.Height), 0.0f, 1.0f);
					HsvToRgb(colorPickerHue, saturation, value, out float red, out float green, out float blue);
					Color changed = new Color(red, green, blue, color.A);
					bool didChange = !changed.Equals(color);
					color = changed;
					return didChange;
				}
				case UiColorPickerRegion.Hue:
				{
					float hue = Math.Clamp((input.MousePosition.X - hueBounds.Left) / MathF.Max(1.0f, hueBounds.Width), 0.0f, 1.0f) * 360.0f;
					bool didChange = hue != colorPickerHue;
					colorPickerHue = hue;
					RgbToHsv(color, out float _, out float saturation, out float value);
					HsvToRgb(hue, saturation, value, out float red, out float green, out float blue);
					color = new Color(red, green, blue, color.A);
					return didChange;
				}
				case UiColorPickerRegion.Alpha:
				{
					float alpha = Math.Clamp((input.MousePosition.X - alphaBounds.Left) / MathF.Max(1.0f, alphaBounds.Width), 0.0f, 1.0f);
					if (alpha == color.A)
					{
						return false;
					}
					color = new Color(color.R, color.G, color.B, alpha);
					return true;
				}
				default:
					return false;
			}
		}

		/// <summary>
		/// THE COLOUR EDITOR: the picker plus a hex field, which is the pair an
		/// inspector shows for a colour - the field for a value somebody was given and
		/// the picker for one they are choosing.
		///
		/// The hex text is parsed and written in invariant culture (a colour is
		/// #RRGGBBAA wherever the machine is), and text that is not a colour is
		/// refused with the reason logged rather than silently becoming black.
		/// </summary>
		public bool ColorFieldControl(int id, UiRect bounds, ref Color color, Font? font = null, bool isEnabled = true)
		{
			float swatchWidth = MathF.Min(48.0f, bounds.Width * 0.4f);
			UiRect swatchBounds = new UiRect(bounds.Left, bounds.Top, swatchWidth, bounds.Height);
			UiRect fieldBounds = new UiRect(swatchBounds.Right + 4.0f, bounds.Top, MathF.Max(0.0f, bounds.Width - swatchWidth - 4.0f), bounds.Height);

			Rectangle(swatchBounds, color);
			Border(swatchBounds, theme.BorderColor, theme.LineThickness);

			// The buffer exists only while the field is being edited: the rest of the
			// time what it shows IS the colour, so a colour changed by something else
			// (a picker beside the field) is shown immediately.
			string shownColor = FormatColor(color);
			bool wasEditing = colorFieldId == id;
			string hexText = wasEditing ? colorFieldText : shownColor;
			bool wasSubmitted = InputFieldControl(id, fieldBounds, ref hexText, font, shownColor, isEnabled);

			bool isFocused = focusedId == id;
			if (isFocused && !wasSubmitted)
			{
				// TYPING REPLACES THE COLOUR: the field that just took the focus starts
				// from nothing and shows the colour it holds as its placeholder, so a
				// person typing #3366CC gets that colour rather than it appended to the
				// nine characters of the old one.
				colorFieldId = id;
				colorFieldText = wasEditing ? hexText : string.Empty;
				return false;
			}

			// A colour is committed on ENTER or when the field loses the focus - never
			// on every keystroke, which would refuse "#1" on the way to "#1A2B3C".
			bool didLoseFocus = wasEditing && !isFocused;
			if (!wasSubmitted && !didLoseFocus)
			{
				colorFieldId = InvalidId;
				return false;
			}

			colorFieldId = InvalidId;
			if (hexText.Length == 0)
			{
				// An empty field committed is "no change".
				return false;
			}

			if (!TryParseColor(hexText, out Color parsedColor))
			{
				Debug.LogError("IMGUIUtility: '" + hexText + "' is not a colour (#RRGGBB or #RRGGBBAA); the field keeps " + FormatColor(color) + ".");
				return false;
			}

			if (parsedColor.Equals(color))
			{
				return false;
			}

			color = parsedColor;
			RaiseValueEvent(id, UiValueEventKind.Color, color.A, false);
			return true;
		}

		// The hex text a colour field is being edited with, per id: it exists only
		// while the field is focused, because that is the only time it differs from
		// the colour itself.
		private int colorFieldId = InvalidId;
		private string colorFieldText = string.Empty;

		/// <summary>A colour as #RRGGBBAA, which is how a colour is written down.</summary>
		public static string FormatColor(Color color) =>
			"#" + ToHexByte(color.R) + ToHexByte(color.G) + ToHexByte(color.B) + ToHexByte(color.A);

		/// <summary>Reads #RRGGBB or #RRGGBBAA (the # is optional). False when the text is not a colour.</summary>
		public static bool TryParseColor(string text, out Color color)
		{
			color = new Color(0.0f, 0.0f, 0.0f, 1.0f);
			if (string.IsNullOrEmpty(text))
			{
				return false;
			}

			string digits = text.Trim();
			if (digits.StartsWith("#", StringComparison.Ordinal))
			{
				digits = digits.Substring(1);
			}
			if (digits.Length != 6 && digits.Length != 8)
			{
				return false;
			}

			if (!uint.TryParse(digits, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint packed))
			{
				return false;
			}

			if (digits.Length == 6)
			{
				color = new Color(
					((packed >> 16) & 0xFFu) / 255.0f,
					((packed >> 8) & 0xFFu) / 255.0f,
					(packed & 0xFFu) / 255.0f,
					1.0f);
				return true;
			}

			color = new Color(
				((packed >> 24) & 0xFFu) / 255.0f,
				((packed >> 16) & 0xFFu) / 255.0f,
				((packed >> 8) & 0xFFu) / 255.0f,
				(packed & 0xFFu) / 255.0f);
			return true;
		}

		private static string ToHexByte(float value)
		{
			int byteValue = (int)MathF.Round(Math.Clamp(value, 0.0f, 1.0f) * 255.0f);
			return byteValue.ToString("X2", CultureInfo.InvariantCulture);
		}

		/// <summary>RGB (0..1) to HSV, with the hue in degrees (0..360) and the rest in 0..1.</summary>
		public static void RgbToHsv(Color color, out float hueDegrees, out float saturation, out float value)
		{
			float red = Math.Clamp(color.R, 0.0f, 1.0f);
			float green = Math.Clamp(color.G, 0.0f, 1.0f);
			float blue = Math.Clamp(color.B, 0.0f, 1.0f);
			float maximum = MathF.Max(red, MathF.Max(green, blue));
			float minimum = MathF.Min(red, MathF.Min(green, blue));
			float delta = maximum - minimum;

			value = maximum;
			saturation = maximum <= 0.0f ? 0.0f : delta / maximum;

			if (delta <= 0.0f)
			{
				hueDegrees = 0.0f;
				return;
			}

			float hue;
			if (maximum == red)
			{
				hue = ((green - blue) / delta) % 6.0f;
			}
			else if (maximum == green)
			{
				hue = ((blue - red) / delta) + 2.0f;
			}
			else
			{
				hue = ((red - green) / delta) + 4.0f;
			}

			hueDegrees = hue * 60.0f;
			if (hueDegrees < 0.0f)
			{
				hueDegrees += 360.0f;
			}
		}

		/// <summary>HSV (hue in degrees) to RGB (0..1). The alpha is not part of the conversion.</summary>
		public static void HsvToRgb(float hueDegrees, float saturation, float value, out float red, out float green, out float blue)
		{
			float hue = hueDegrees % 360.0f;
			if (hue < 0.0f)
			{
				hue += 360.0f;
			}

			float clampedSaturation = Math.Clamp(saturation, 0.0f, 1.0f);
			float clampedValue = Math.Clamp(value, 0.0f, 1.0f);
			float chroma = clampedValue * clampedSaturation;
			float secondary = chroma * (1.0f - MathF.Abs(((hue / 60.0f) % 2.0f) - 1.0f));
			float match = clampedValue - chroma;

			float redPrime;
			float greenPrime;
			float bluePrime;
			if (hue < 60.0f) { redPrime = chroma; greenPrime = secondary; bluePrime = 0.0f; }
			else if (hue < 120.0f) { redPrime = secondary; greenPrime = chroma; bluePrime = 0.0f; }
			else if (hue < 180.0f) { redPrime = 0.0f; greenPrime = chroma; bluePrime = secondary; }
			else if (hue < 240.0f) { redPrime = 0.0f; greenPrime = secondary; bluePrime = chroma; }
			else if (hue < 300.0f) { redPrime = secondary; greenPrime = 0.0f; bluePrime = chroma; }
			else { redPrime = chroma; greenPrime = 0.0f; bluePrime = secondary; }

			red = redPrime + match;
			green = greenPrime + match;
			blue = bluePrime + match;
		}

		/// <summary>The hue of a colour, for a picker that has to survive a grey.</summary>
		private static float RgbToHue(Color color)
		{
			RgbToHsv(color, out float hue, out float _, out float _);
			return hue;
		}
	}
}
