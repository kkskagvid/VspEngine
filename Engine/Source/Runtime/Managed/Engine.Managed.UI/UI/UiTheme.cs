using System.Numerics;

using VspEngine.Rendering;

namespace VspEngine.UI
{
	/// <summary>
	/// The look of the interface: one place that names every colour and every
	/// measurement a widget draws itself with.
	///
	/// THE VALUES ARE CONFIGURATION, NOT CODE. Every colour and measurement below
	/// is read from <c>Resource/ui.yaml</c> (its "theme" block) through the engine's
	/// configuration facade, so a deployment changes its interface look by editing
	/// a document - exactly like every other business value of the engine. The
	/// document is shipped with the runtime and staged next to the executable; a
	/// key that is missing is reported once by the native loader and reads as zero,
	/// which is why the shipped file is what makes a run well-defined.
	///
	/// The style is FLAT and MINIMAL - solid fills, no gradients, no shadows, no
	/// rounded corners, one restrained accent colour, a single hairline border
	/// and generous spacing. Widgets read the theme instead of carrying literals,
	/// so a different look is a different <see cref="UiTheme"/>, not a rewrite.
	/// </summary>
	public sealed class UiTheme
	{
		// -------- Surfaces --------
		/// <summary>Backdrop of a full-screen canvas.</summary>
		public Color CanvasColor;

		/// <summary>A panel or card: the container a control sits on.</summary>
		public Color PanelColor;

		/// <summary>A control at rest.</summary>
		public Color SurfaceColor;

		/// <summary>A control the pointer is over.</summary>
		public Color SurfaceHoverColor;

		/// <summary>A control being pressed.</summary>
		public Color SurfacePressedColor;

		/// <summary>A control that cannot be used.</summary>
		public Color SurfaceDisabledColor;

		/// <summary>A recessed text or numeric input well at rest.</summary>
		public Color InputColor;

		/// <summary>A recessed input well when the pointer hovers over it.</summary>
		public Color InputHoverColor;

		/// <summary>Soft drop shadow behind floating menus and popups.</summary>
		public Color ShadowColor;

		// -------- Accent --------
		/// <summary>The one accent colour: what the interface wants the eye on.</summary>
		public Color AccentColor;

		/// <summary>A 1-pixel accent line under a pressed control.</summary>
		public Color AccentMutedColor;

		// -------- Lines --------
		/// <summary>Hairline border of a panel or a control.</summary>
		public Color BorderColor;

		/// <summary>Divider between two rows.</summary>
		public Color DividerColor;

		// -------- Text --------
		public Color TextColor;
		public Color TextMutedColor;
		public Color TextOnAccentColor;
		public Color TextDisabledColor;

		// -------- Measurements (pixels) --------
		/// <summary>Height of a standard control.</summary>
		public float ControlHeight;

		/// <summary>Inner horizontal padding of a control - the flat style's air.</summary>
		public float ControlPaddingX;

		/// <summary>Inner vertical padding of a control.</summary>
		public float ControlPaddingY;

		/// <summary>Gap between two stacked elements.</summary>
		public float Spacing;

		/// <summary>Padding between a panel's edge and its content.</summary>
		public float PanelPadding;

		/// <summary>Thickness of a border or a divider, in pixels.</summary>
		public float LineThickness;

		/// <summary>
		/// How much the pointer must move before a press turns into a drag
		/// instead of a click.
		/// </summary>
		public float ClickDragThreshold;

		/// <summary>
		/// The theme the configuration describes (Resource/ui.yaml, "theme").
		/// The engine's one way to get a theme; there is no compiled-in look.
		/// </summary>
		public static UiTheme CreateFromConfiguration()
		{
			UiTheme theme = new UiTheme();

			theme.CanvasColor = ReadColor("theme.canvasColor");
			theme.PanelColor = ReadColor("theme.panelColor");
			theme.SurfaceColor = ReadColor("theme.surfaceColor");
			theme.SurfaceHoverColor = ReadColor("theme.surfaceHoverColor");
			theme.SurfacePressedColor = ReadColor("theme.surfacePressedColor");
			theme.SurfaceDisabledColor = ReadColor("theme.surfaceDisabledColor");
			theme.InputColor = theme.SurfacePressedColor;
			theme.InputHoverColor = theme.SurfaceColor;
			theme.ShadowColor = new Color(0.0f, 0.0f, 0.0f, 0.45f);

			theme.AccentColor = ReadColor("theme.accentColor");
			theme.AccentMutedColor = ReadColor("theme.accentMutedColor");

			theme.BorderColor = ReadColor("theme.borderColor");
			theme.DividerColor = ReadColor("theme.dividerColor");

			theme.TextColor = ReadColor("theme.textColor");
			theme.TextMutedColor = ReadColor("theme.textMutedColor");
			theme.TextOnAccentColor = ReadColor("theme.textOnAccentColor");
			theme.TextDisabledColor = ReadColor("theme.textDisabledColor");

			theme.ControlHeight = ReadFloat("theme.controlHeight");
			theme.ControlPaddingX = ReadFloat("theme.controlPaddingX");
			theme.ControlPaddingY = ReadFloat("theme.controlPaddingY");
			theme.Spacing = ReadFloat("theme.spacing");
			theme.PanelPadding = ReadFloat("theme.panelPadding");
			theme.LineThickness = ReadFloat("theme.lineThickness");
			theme.ClickDragThreshold = ReadFloat("theme.clickDragThreshold");

			return theme;
		}

		/// <summary>Converts a theme colour into the vector a vertex carries.</summary>
		public static Vector4 ToVector(Color color) => new Vector4(color.R, color.G, color.B, color.A);

		private static Color ReadColor(string key) =>
			EngineConfiguration.GetColor(EngineConfiguration.UiFileName, key);

		private static float ReadFloat(string key) =>
			EngineConfiguration.GetFloat(EngineConfiguration.UiFileName, key);
	}
}