using VspEngine;
using VspEngine.Rendering;
using VspEngine.UI;

namespace VspEditor
{
	internal static class EditorColors
	{
		private static float Dimension(string sKey) =>
			System.Math.Max(1, EngineConfiguration.GetFloat(EngineConfiguration.EditorFileName, "layout." + sKey));

		public static UiTheme CreateTheme() => new UiTheme
		{
			CanvasColor = WindowBackground,
			PanelColor = ChromeBackground,
			SurfaceColor = ButtonBackground,
			SurfaceHoverColor = Hover,
			SurfacePressedColor = ButtonPressed,
			SurfaceDisabledColor = TitleBackground,
			InputColor = InputBackground,
			InputHoverColor = InputHover,
			ShadowColor = new Color(0.0f, 0.0f, 0.0f, 0.55f),
			AccentColor = Accent,
			AccentMutedColor = Selection,
			BorderColor = ControlBorder,
			DividerColor = SubtleDivider,
			TextColor = Text,
			TextMutedColor = TextDim,
			TextOnAccentColor = TextBright,
			TextDisabledColor = TextFaint,
			ControlHeight = RowHeight,
			ControlPaddingX = 8,
			ControlPaddingY = 4,
			Spacing = 4,
			PanelPadding = 6,
			LineThickness = 1,
			ClickDragThreshold = 4,
		};

		// 6-tier Dark Studio surface hierarchy
		public static readonly Color WindowBackground = FromRgb(0x111318);
		public static readonly Color ChromeBackground = FromRgb(0x171A21);
		public static readonly Color TitleBackground = FromRgb(0x1B1F27);
		public static readonly Color PanelBackground = FromRgb(0x21252F);
		public static readonly Color HeaderBackground = FromRgb(0x272C37);
		public static readonly Color ButtonBackground = FromRgb(0x2B3240);
		public static readonly Color ButtonHighlight = FromRgb(0x3D4657);
		public static readonly Color ButtonPressed = FromRgb(0x1C222D);
		public static readonly Color InputBackground = FromRgb(0x14171E);
		public static readonly Color InputHover = FromRgb(0x191D26);
		public static readonly Color PopupBackground = FromRgb(0x1D222B);

		// Borders & structural dividers
		public static readonly Color Border = FromRgb(0x2C323E);
		public static readonly Color ControlBorder = FromRgb(0x394252);
		public static readonly Color SubtleDivider = FromRgb(0x282D38);

		// Text hierarchy
		public static readonly Color Text = FromRgb(0xD5DCE8);
		public static readonly Color TextDim = FromRgb(0x929DAE);
		public static readonly Color TextBright = FromRgb(0xF3F6FC);
		public static readonly Color TextFaint = FromRgb(0x636E80);

		// Interactive & semantic accents
		public static readonly Color Selection = FromRgb(0x234B78);
		public static readonly Color SelectionTint = FromRgb(0x1D334D);
		public static readonly Color Hover = FromRgb(0x353E4E);
		public static readonly Color Accent = FromRgb(0x4C9AFF);
		public static readonly Color AccentPlay = FromRgb(0x4CC37A);
		public static readonly Color AccentPlaySurface = FromRgb(0x1D3B2B);
		public static readonly Color AccentPause = FromRgb(0xEAB354);
		public static readonly Color AccentPauseSurface = FromRgb(0x3D301A);
		public static readonly Color AccentStop = FromRgb(0xE05D5D);
		public static readonly Color AccentStopSurface = FromRgb(0x3D2024);
		public static readonly Color AxisX = FromRgb(0xDE5858);
		public static readonly Color AxisY = FromRgb(0x52B86A);
		public static readonly Color AxisZ = FromRgb(0x4B8EE6);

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
			FromRgb(0x929DAE), // None
			FromRgb(0x8FA8C8), // Hierarchy
			FromRgb(0x6EB0FF), // Inspector
			FromRgb(0xEAB354), // Project
			FromRgb(0x4CC37A), // Play
			FromRgb(0xEAB354), // Pause
			FromRgb(0xE05D5D), // Stop
			FromRgb(0x5CA3F2), // Save
			FromRgb(0x4CC37A), // Create
			FromRgb(0x6EB0FF), // Step
			FromRgb(0x7EC8A0), // Console
			FromRgb(0xB48BE8), // Profiler
			FromRgb(0x6EB0FF), // Scene
			FromRgb(0x4CC37A), // Game
			FromRgb(0x5CA3F2), // Camera
			FromRgb(0xF2C96B), // Light
			FromRgb(0x7AA6DC), // Mesh
			FromRgb(0x8A95A8), // EmptyObject
			FromRgb(0xA48CE8), // Script
			FromRgb(0x58C4B0), // Physics
			FromRgb(0xEAB354), // Folder
			FromRgb(0x9AA5B8), // FileText
			FromRgb(0x66C7D6), // FileShader
			FromRgb(0x5CA3F2), // FileScene
			FromRgb(0xB8A47C), // FileConfig
			FromRgb(0x7E8B9E), // Search
			FromRgb(0x79B4F2), // Refresh
			FromRgb(0xE05D5D), // Trash
			FromRgb(0x929DAE), // Clear
			FromRgb(0x6EB0FF), // Frame
			FromRgb(0xB0BBCB), // Maximize
			FromRgb(0xB0BBCB), // Restore
			FromRgb(0x6EB0FF), // Perspective
			FromRgb(0x6EB0FF), // Orthographic
			FromRgb(0xEAB354), // Warning
			FromRgb(0xE05D5D), // Error
			FromRgb(0x5CA3F2), // Info
			FromRgb(0x85B89A), // Transform
			FromRgb(0xC98BE8), // Material
		};

		/// <summary>An 8-bit RGB literal as the linear colour the renderer takes.</summary>
		public static Color FromRgb(int iRgb) => new Color(
			((iRgb >> 16) & 0xFF) / 255.0f,
			((iRgb >> 8) & 0xFF) / 255.0f,
			(iRgb & 0xFF) / 255.0f,
			1.0f);

		/// <summary>Returns <paramref name="pColor"/> with overridden alpha.</summary>
		public static Color WithAlpha(Color pColor, float fAlpha) =>
			new Color(pColor.R, pColor.G, pColor.B, System.Math.Clamp(fAlpha, 0.0f, 1.0f));

		/// <summary>Linearly blends two colours.</summary>
		public static Color Mix(Color pA, Color pB, float fT)
		{
			float fClamped = System.Math.Clamp(fT, 0.0f, 1.0f);
			return new Color(
				pA.R + ((pB.R - pA.R) * fClamped),
				pA.G + ((pB.G - pA.G) * fClamped),
				pA.B + ((pB.B - pA.B) * fClamped),
				pA.A + ((pB.A - pA.A) * fClamped));
		}

		/// <summary>The mark colour of one icon: what a window shows, at a glance.</summary>
		public static Color ForIcon(EditorIcon eIcon)
		{
			int iIconIndex = (int)eIcon;
			return (iIconIndex >= 0 && iIconIndex < s_vIconColors.Length) ? s_vIconColors[iIconIndex] : s_vIconColors[0];
		}
	}
}
