using VspEngine.UI;

namespace VspEditor
{
	/// <summary>
	/// THE EDITOR'S WIDGET THEME: the engine's own controls - an input field, a
	/// toggle, a slider - drawn in the editor's colours instead of the engine's.
	///
	/// WHY THIS EXISTS. The editor draws through the engine's immediate-mode layer,
	/// and that layer's widgets (<see cref="VspEngine.UI.IMGUI.ImmediateUi" />) draw
	/// themselves with the frame's <see cref="UiTheme" />. The engine's default theme
	/// belongs to a GAME's interface - a lighter, bluer surface with 34-pixel controls
	/// - so an editor field drawn with it stands out of the editor's own flat grey
	/// chrome as a lighter strip: which is exactly what the first screenshots of this
	/// editor showed.
	///
	/// HOW IT IS USED, AND WHY IT IS SAFE. <see cref="EditorWindow.Draw" /> swaps this
	/// theme into the frame for the duration of the editor's own drawing and puts the
	/// frame's theme back before it returns. The overlay is the LAST thing a frame
	/// draws (see VspEngine/UI/GUI/UiSystem), so:
	///
	///   * a game's interface, drawn earlier in the same frame, keeps the engine's
	///     theme, and so does the NEXT frame's - because this one put it back;
	///   * an editor control drawn here reads the editor's theme, so a field, a
	///     toggle and a slider are part of the editor's look rather than guests in it.
	///
	/// The colours are <see cref="EditorPalette" />'s, so there is still one place
	/// that says what the editor looks like.
	/// </summary>
	internal static class EditorTheme
	{
		private static UiTheme? current;

		/// <summary>The editor's theme, built once and shared by every frame.</summary>
		public static UiTheme Current => current ??= Create();

		private static UiTheme Create() => new UiTheme
		{
			// -------- Surfaces --------
			CanvasColor = EditorPalette.WindowBackground,
			PanelColor = EditorPalette.PanelBackground,
			SurfaceColor = EditorPalette.InputBackground,
			SurfaceHoverColor = EditorPalette.Hover,
			SurfacePressedColor = EditorPalette.Border,
			SurfaceDisabledColor = EditorPalette.TabBarBackground,

			// -------- Accent --------
			AccentColor = EditorPalette.SelectionHighlight,
			AccentMutedColor = EditorPalette.Selection,

			// -------- Lines --------
			BorderColor = EditorPalette.Border,
			DividerColor = EditorPalette.BorderSoft,

			// -------- Text --------
			TextColor = EditorPalette.Text,
			TextMutedColor = EditorPalette.TextDim,
			TextOnAccentColor = EditorPalette.TextBright,
			TextDisabledColor = EditorPalette.TextFaint,

			// -------- Measurements --------
			// A ROW OF THE EDITOR IS TWENTY PIXELS, so a control inside one is smaller
			// than the engine's default: a 34-pixel field would not fit a 20-pixel row,
			// and the engine's 14-pixel inner padding would leave a four-character field
			// no room for its value.
			ControlHeight = EditorPalette.RowHeight,
			ControlPaddingX = 6.0f,
			ControlPaddingY = 2.0f,
			Spacing = 3.0f,
			PanelPadding = 6.0f,
			LineThickness = 1.0f,
			ClickDragThreshold = 6.0f,
		};
	}
}
