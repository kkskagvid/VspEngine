using System;
using System.Globalization;
using System.Numerics;

using VspEngine.Rendering;
using VspEngine.Serialization;

namespace VspEngine.UI
{
	/// <summary>
	/// Builds a <see cref="Canvas"/> from a YAML DOCUMENT - the declarative half of
	/// the engine's UI layout, next to the code half.
	///
	/// The two halves have one job each, and this is what keeps them from drifting
	/// into each other:
	///
	///   * the YAML layout says WHAT THE INTERFACE IS: which elements exist, where
	///     they sit, how they look and which localisation key a static label shows.
	///     It is data, it is read once, and changing the interface is editing the
	///     file rather than recompiling the game;
	///   * code (<see cref="Canvas"/> and the widgets, built and updated per frame)
	///     says WHAT THE INTERFACE SHOWS NOW: a live readout, an element that
	///     appears only in some state, what a click does. It is behaviour, and it
	///     stays in the game.
	///
	/// THE DOCUMENT IS THE REPOSITORY'S YAML SUBSET (docs/Yaml-Configuration.md):
	///
	///     canvas:
	///       defaultTextPixelSize: 18
	///     theme:                      # optional overrides
	///       PanelColor: "#1C1F26EB"
	///     elements:
	///       - type: Image
	///         name: HudPanel
	///         rect:                   # a sequence of four numbers
	///           - 18
	///           - 18
	///           - 330
	///           - 214
	///         color: PanelColor
	///         children:
	///           - type: Text
	///             name: Title
	///             key: demo.title
	///
	/// (flow form is accepted ONLY for the empty containers [] and {}.)
	///
	/// A colour is either a THEME ROLE by name ("PanelColor", "AccentColor", ...)
	/// or a literal "#RRGGBB" / "#RRGGBBAA". A text is either a localisation "key"
	/// or a literal "text". Every field has a default, so a layout can state only
	/// what it cares about.
	///
	/// Nothing here throws and nothing fails the frame: a member that is missing
	/// or of the wrong type keeps its default, and an element that cannot be built
	/// is reported and skipped.
	/// </summary>
	public static class UiLayoutLoader
	{
		/// <summary>Builds the canvas a layout document describes. The document is already parsed YAML.</summary>
		public static Canvas? BuildCanvas(YamlValue? root)
		{
			if (root == null || !root.IsMapping)
			{
				Debug.LogError("UiLayoutLoader: the layout document's root is not a mapping.");
				return null;
			}

			Canvas canvas = new Canvas(UiTheme.CreateFromConfiguration())
			{
				Name = GetString(root, "name", "Canvas"),
			};

			YamlValue? canvasNode = root.GetMember("canvas");
			canvas.DefaultTextPixelSize = GetFloat(canvasNode, "defaultTextPixelSize", canvas.DefaultTextPixelSize);

			ApplyThemeOverrides(canvas.Theme, root.GetMember("theme"));

			YamlValue? elements = root.GetMember("elements");
			if (elements == null || !elements.IsSequence)
			{
				Debug.LogError("UiLayoutLoader: the layout document has no 'elements' sequence.");
				return canvas;
			}

			int elementCount = 0;
			for (int elementIndex = 0; elementIndex < elements.ItemCount; ++elementIndex)
			{
				UiElement? element = BuildElement(canvas, elements.GetItem(elementIndex));
				if (element == null)
				{
					continue;
				}

				canvas.AddChild(element);
				++elementCount;
			}

			if (elementCount == 0)
			{
				Debug.LogError("UiLayoutLoader: none of the " + elements.ItemCount + " element(s) could be built.");
			}
			return canvas;
		}

		/// <summary>Builds one element and, recursively, everything it holds.</summary>
		private static UiElement? BuildElement(Canvas canvas, YamlValue? elementNode)
		{
			if (elementNode == null || !elementNode.IsMapping)
			{
				Debug.LogError("UiLayoutLoader: an element is not a mapping; it is skipped.");
				return null;
			}

			string elementType = GetString(elementNode, "type", "Image");
			string elementName = GetString(elementNode, "name", elementType);

			UiElement? element;
			if (elementType.Equals("Text", StringComparison.OrdinalIgnoreCase))
			{
				element = BuildText(canvas, elementNode);
			}
			else if (elementType.Equals("Button", StringComparison.OrdinalIgnoreCase))
			{
				element = BuildButton(canvas, elementNode);
			}
			else if (elementType.Equals("Image", StringComparison.OrdinalIgnoreCase))
			{
				element = BuildImage(canvas, elementNode);
			}
			else if (elementType.Equals("Panel", StringComparison.OrdinalIgnoreCase))
			{
				element = BuildPanel(canvas, elementNode);
			}
			else
			{
				Debug.LogError("UiLayoutLoader: the element '" + elementName + "' has the unknown type '"
					+ elementType + "'; it is skipped.");
				return null;
			}

			if (element == null)
			{
				return null;
			}

			element.Name = elementName;
			element.Bounds = ReadRect(elementNode, elementName);
			element.IsVisible = GetBool(elementNode, "visible", true);
			element.IsEnabled = GetBool(elementNode, "enabled", true);

			YamlValue? children = elementNode.GetMember("children");
			if (children != null && children.IsSequence)
			{
				for (int childIndex = 0; childIndex < children.ItemCount; ++childIndex)
				{
					UiElement? child = BuildElement(canvas, children.GetItem(childIndex));
					if (child != null)
					{
						element.AddChild(child);
					}
				}
			}

			return element;
		}

		private static Image BuildImage(Canvas canvas, YamlValue elementNode)
		{
			return new Image
			{
				Color = ReadColor(canvas.Theme, elementNode, "color", canvas.Theme.TextColor),
				BorderColor = ReadColor(canvas.Theme, elementNode, "borderColor", Image.DefaultBorderColor),
				BorderThickness = GetFloat(elementNode, "borderThickness", 1.0f),
			};
		}

		private static Text BuildText(Canvas canvas, YamlValue elementNode)
		{
			return new Text
			{
				TranslationKey = GetString(elementNode, "key", string.Empty),
				Literal = GetString(elementNode, "text", string.Empty),
				PixelSize = GetFloat(elementNode, "pixelSize", 0.0f),
				Color = ReadColor(canvas.Theme, elementNode, "color", canvas.Theme.TextColor),
				Alignment = ReadAlignment(GetString(elementNode, "alignment", "Left")),
				VerticalAlignment = ReadVerticalAlignment(GetString(elementNode, "verticalAlignment", "Top")),
			};
		}

		private static Panel BuildPanel(Canvas canvas, YamlValue elementNode)
		{
			// A panel is a container: its title and its chrome come from the layout,
			// and whatever the layout puts in "children" is laid out inside it.
			Panel panel = new Panel(GetString(elementNode, "title", string.Empty))
			{
				ShowTitleBar = GetBool(elementNode, "showTitleBar", true),
				ShowBorder = GetBool(elementNode, "showBorder", true),
				ShowCloseButton = GetBool(elementNode, "showCloseButton", true),
				CanMove = GetBool(elementNode, "canMove", true),
				CanResize = GetBool(elementNode, "canResize", true),
				TitleHeight = GetFloat(elementNode, "titleHeight", 24.0f),
				Padding = GetFloat(elementNode, "padding", 6.0f),
				ChildSpacing = GetFloat(elementNode, "childSpacing", 4.0f),
				TitleLabel =
				{
					Color = ReadColor(canvas.Theme, elementNode, "titleColor", canvas.Theme.TextColor),
					PixelSize = GetFloat(elementNode, "titlePixelSize", 0.0f),
				},
			};

			YamlValue? background = elementNode.GetMember("background");
			if (background != null && background.IsScalar && background.GetString().Length > 0)
			{
				panel.BackgroundOverride = ReadColor(canvas.Theme, elementNode, "background", canvas.Theme.PanelColor);
			}
			return panel;
		}

		private static Button BuildButton(Canvas canvas, YamlValue elementNode)
		{
			Button button = new Button(GetString(elementNode, "key", string.Empty))
			{
				Literal = GetString(elementNode, "text", string.Empty),
				ShowBorder = GetBool(elementNode, "showBorder", true),
				ShowPressAccent = GetBool(elementNode, "showPressAccent", true),
				Label =
				{
					Color = ReadColor(canvas.Theme, elementNode, "labelColor", canvas.Theme.TextColor),
					PixelSize = GetFloat(elementNode, "labelPixelSize", 0.0f),
				},
			};

			YamlValue? background = elementNode.GetMember("background");
			if (background != null && background.IsScalar && background.GetString().Length > 0)
			{
				button.BackgroundOverride = ReadColor(canvas.Theme, elementNode, "background", canvas.Theme.SurfaceColor);
			}

			return button;
		}

		/// <summary>
		/// "rect": [x, y, width, height] in pixels, relative to the element's
		/// parent. A layout that names four numbers gets them; anything else falls
		/// back to an empty rectangle at the origin.
		/// </summary>
		private static UiRect ReadRect(YamlValue elementNode, string elementName)
		{
			float[] values = new float[4];
			if (!TryGetNumberArray(elementNode, "rect", values))
			{
				if (elementNode.GetMember("rect") != null)
				{
					Debug.LogError("UiLayoutLoader: the element '" + elementName + "' has a 'rect' that is not a sequence of numbers.");
				}
				return new UiRect(0.0f, 0.0f, 0.0f, 0.0f);
			}

			return new UiRect(values[0], values[1], values[2], values[3]);
		}

		/// <summary>
		/// A colour is a theme ROLE by name ("PanelColor") or a literal
		/// "#RRGGBB" / "#RRGGBBAA"; anything else keeps the fallback and is
		/// reported, because a silent black rectangle is worse than a log line.
		/// </summary>
		private static Color ReadColor(UiTheme theme, YamlValue elementNode, string memberName, Color fallback)
		{
			string colorText = GetString(elementNode, memberName, string.Empty);
			if (colorText.Length == 0)
			{
				return fallback;
			}

			if (TryResolveThemeColor(theme, colorText, out Color themeColor))
			{
				return themeColor;
			}

			if (TryParseHexColor(colorText, out Color literalColor))
			{
				return literalColor;
			}

			Debug.LogError("UiLayoutLoader: '" + colorText + "' is neither a theme colour nor a #RRGGBB(A) literal; '"
				+ memberName + "' keeps its default.");
			return fallback;
		}

		/// <summary>The colours a layout may name, by the theme field they read.</summary>
		public static bool TryResolveThemeColor(UiTheme theme, string colorName, out Color color)
		{
			switch (colorName)
			{
				case "CanvasColor": color = theme.CanvasColor; return true;
				case "PanelColor": color = theme.PanelColor; return true;
				case "SurfaceColor": color = theme.SurfaceColor; return true;
				case "SurfaceHoverColor": color = theme.SurfaceHoverColor; return true;
				case "SurfacePressedColor": color = theme.SurfacePressedColor; return true;
				case "SurfaceDisabledColor": color = theme.SurfaceDisabledColor; return true;
				case "AccentColor": color = theme.AccentColor; return true;
				case "AccentMutedColor": color = theme.AccentMutedColor; return true;
				case "BorderColor": color = theme.BorderColor; return true;
				case "DividerColor": color = theme.DividerColor; return true;
				case "TextColor": color = theme.TextColor; return true;
				case "TextMutedColor": color = theme.TextMutedColor; return true;
				case "TextOnAccentColor": color = theme.TextOnAccentColor; return true;
				case "TextDisabledColor": color = theme.TextDisabledColor; return true;
				default:
					color = default;
					return false;
			}
		}

		/// <summary>"#RGB", "#RRGGBB" and "#RRGGBBAA" (with or without the '#').</summary>
		public static bool TryParseHexColor(string colorText, out Color color)
		{
			color = default;

			string digits = colorText.StartsWith("#", StringComparison.Ordinal) ? colorText.Substring(1) : colorText;
			if (digits.Length != 3 && digits.Length != 6 && digits.Length != 8)
			{
				return false;
			}

			if (digits.Length == 3)
			{
				// #RGB: every digit is doubled, so "#F80" is "#FF8800".
				digits = string.Concat(digits[0], digits[0], digits[1], digits[1], digits[2], digits[2]);
			}

			if (!uint.TryParse(digits, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint packed))
			{
				return false;
			}

			if (digits.Length == 6)
			{
				packed = (packed << 8) | 0xFFu;
			}

			color = new Color(
				((packed >> 24) & 0xFFu) / 255.0f,
				((packed >> 16) & 0xFFu) / 255.0f,
				((packed >> 8) & 0xFFu) / 255.0f,
				(packed & 0xFFu) / 255.0f);
			return true;
		}

		/// <summary>
		/// Optional per-layout theme overrides: any colour a widget draws with can
		/// be replaced by name, so a layout carries its own look without a theme
		/// class of its own.
		/// </summary>
		private static void ApplyThemeOverrides(UiTheme theme, YamlValue? themeNode)
		{
			if (themeNode == null || !themeNode.IsMapping)
			{
				return;
			}

			foreach (System.Collections.Generic.KeyValuePair<string, YamlValue> member in themeNode.Members)
			{
				string memberText = member.Value != null && member.Value.IsScalar ? member.Value.GetString() : string.Empty;
				if (memberText.Length == 0)
				{
					continue;
				}

				// A theme override is always a literal colour: naming another theme
				// colour here would be a rename, not an override.
				if (!TryParseHexColor(memberText, out Color color))
				{
					Debug.LogError("UiLayoutLoader: the theme override '" + member.Key + "' is not a #RRGGBB(A) colour.");
					continue;
				}

				if (!TryApplyThemeColor(theme, member.Key, color))
				{
					Debug.LogError("UiLayoutLoader: '" + member.Key + "' is not a theme colour; the override is ignored.");
				}
			}
		}

		private static bool TryApplyThemeColor(UiTheme theme, string colorName, Color color)
		{
			switch (colorName)
			{
				case "CanvasColor": theme.CanvasColor = color; return true;
				case "PanelColor": theme.PanelColor = color; return true;
				case "SurfaceColor": theme.SurfaceColor = color; return true;
				case "SurfaceHoverColor": theme.SurfaceHoverColor = color; return true;
				case "SurfacePressedColor": theme.SurfacePressedColor = color; return true;
				case "SurfaceDisabledColor": theme.SurfaceDisabledColor = color; return true;
				case "AccentColor": theme.AccentColor = color; return true;
				case "AccentMutedColor": theme.AccentMutedColor = color; return true;
				case "BorderColor": theme.BorderColor = color; return true;
				case "DividerColor": theme.DividerColor = color; return true;
				case "TextColor": theme.TextColor = color; return true;
				case "TextMutedColor": theme.TextMutedColor = color; return true;
				case "TextOnAccentColor": theme.TextOnAccentColor = color; return true;
				case "TextDisabledColor": theme.TextDisabledColor = color; return true;
				default: return false;
			}
		}

		private static string GetString(YamlValue? parent, string memberName, string fallback)
		{
			YamlValue? member = parent != null && parent.IsMapping ? parent.GetMember(memberName) : null;
			return member != null && member.IsScalar ? member.GetString(fallback) : fallback;
		}

		private static float GetFloat(YamlValue? parent, string memberName, float fallback)
		{
			YamlValue? member = parent != null && parent.IsMapping ? parent.GetMember(memberName) : null;
			return member != null && member.TryGetNumber(out float value) ? value : fallback;
		}

		private static bool GetBool(YamlValue? parent, string memberName, bool fallback)
		{
			YamlValue? member = parent != null && parent.IsMapping ? parent.GetMember(memberName) : null;
			return member != null && member.TryGetBoolean(out bool value) ? value : fallback;
		}

		private static bool TryGetNumberArray(YamlValue? parent, string memberName, float[] values)
		{
			YamlValue? member = parent != null && parent.IsMapping ? parent.GetMember(memberName) : null;
			if (member == null || !member.IsSequence || member.ItemCount != values.Length)
			{
				return false;
			}

			for (int valueIndex = 0; valueIndex < values.Length; ++valueIndex)
			{
				YamlValue? item = member.GetItem(valueIndex);
				if (item == null || !item.TryGetNumber(out float value))
				{
					return false;
				}
				values[valueIndex] = value;
			}
			return true;
		}

		private static UiTextAlignment ReadAlignment(string alignmentText) => alignmentText.ToLowerInvariant() switch
		{
			"center" => UiTextAlignment.Center,
			"right" => UiTextAlignment.Right,
			_ => UiTextAlignment.Left,
		};

		private static UiTextVerticalAlignment ReadVerticalAlignment(string alignmentText) => alignmentText.ToLowerInvariant() switch
		{
			"middle" => UiTextVerticalAlignment.Middle,
			"bottom" => UiTextVerticalAlignment.Bottom,
			_ => UiTextVerticalAlignment.Top,
		};
	}
}
