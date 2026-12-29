using VspEngine;
using VspEngine.Rendering;
using VspEngine.UI;

namespace VspEditor
{
	internal static class EditorColors
	{
		private static float Dimension(string key) =>
			System.Math.Max(1, EngineConfiguration.GetFloat(EngineConfiguration.EditorFileName, "layout." + key));

		public static UiTheme CreateTheme() => new UiTheme
		{
			CanvasColor = WindowBackground, PanelColor = PanelBackground, SurfaceColor = InputBackground,
			SurfaceHoverColor = Hover, SurfacePressedColor = Selection, SurfaceDisabledColor = TitleBackground,
			AccentColor = FromRgb(0x629BD9), AccentMutedColor = Selection, BorderColor = Border,
			DividerColor = HeaderBackground, TextColor = Text, TextMutedColor = TextDim,
			TextOnAccentColor = TextBright, TextDisabledColor = TextFaint, ControlHeight = RowHeight,
			ControlPaddingX = 8, ControlPaddingY = 4, Spacing = 4, PanelPadding = 6,
			LineThickness = 1, ClickDragThreshold = 4,
		};
		public static readonly Color WindowBackground = FromRgb(0x15171C);
		public static readonly Color PanelBackground = FromRgb(0x202329);
		public static readonly Color TitleBackground = FromRgb(0x1A1D23);
		public static readonly Color HeaderBackground = FromRgb(0x292D35);
		public static readonly Color InputBackground = FromRgb(0x171A20);
		public static readonly Color Border = FromRgb(0x111318);
		public static readonly Color Text = FromRgb(0xCDD3DE);
		public static readonly Color TextDim = FromRgb(0x919BAB);
		public static readonly Color TextBright = FromRgb(0xF0F3F9);
		public static readonly Color TextFaint = FromRgb(0x727E91);
		public static readonly Color Selection = FromRgb(0x284E73);
		public static readonly Color Hover = FromRgb(0x303641);

		/// <summary>Height of the menu bar across the top of the editor.</summary>
		public static readonly float MenuBarHeight = Dimension("menuBarHeight");

		/// <summary>Height of the toolbar under the menu bar.</summary>
		public static readonly float ToolbarHeight = Dimension("toolbarHeight");

		/// <summary>Height of the status bar across the bottom.</summary>
		public static readonly float StatusBarHeight = Dimension("statusBarHeight");

		/// <summary>Height of one row of a list.</summary>
		public static readonly float RowHeight = Dimension("rowHeight");

		/// <summary>Gap between two windows, and between the chrome and them.</summary>
		public static readonly float PanelGap = Dimension("panelGap");

		/// <summary>Width a field's name takes before its value starts.</summary>
		public static readonly float FieldNameWidth = Dimension("fieldNameWidth");

		// One mark colour per icon, in EditorIcon order.
		private static readonly Color[] s_vIconColors =
		{
			new Color(0.6039f, 0.6039f, 0.6039f, 1f),      // None
			new Color(0.7216f, 0.7216f, 0.7216f, 1f),     // Hierarchy
			new Color(0.6078f, 0.6824f, 0.7686f, 1f),     // Inspector
			new Color(0.8314f, 0.6902f, 0.3843f, 1f),       // Project
			new Color(0.498f, 0.7686f, 0.4196f, 1f),          // Play
			new Color(1f, 0.8471f, 0.4196f, 1f),         // Pause
			new Color(0.8784f, 0.4157f, 0.4157f, 1f),          // Stop
			new Color(0.5608f, 0.6471f, 0.7529f, 1f),          // Save
			new Color(0.4784f, 0.7647f, 0.4196f, 1f),        // Create
		};

		/// <summary>An 8-bit RGB literal as the linear colour the renderer takes.</summary>
		public static Color FromRgb(int iRgb) => new Color(
			((iRgb >> 16) & 0xFF) / 255.0f,
			((iRgb >> 8) & 0xFF) / 255.0f,
			(iRgb & 0xFF) / 255.0f,
			1.0f);

		/// <summary>The mark colour of one icon: what a window shows, at a glance.</summary>
		public static Color ForIcon(EditorIcon eIcon)
		{
			int iIconIndex = (int)eIcon;
			return (iIconIndex >= 0 && iIconIndex < s_vIconColors.Length) ? s_vIconColors[iIconIndex] : s_vIconColors[0];
		}
	}

}
