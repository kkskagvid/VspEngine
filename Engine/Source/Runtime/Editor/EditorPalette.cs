using VspEngine.Rendering;

namespace VspEditor
{
	/// <summary>
	/// THE EDITOR'S LOOK, in one place: every colour and every measurement the
	/// editor draws itself with.
	///
	/// WHY NOT UiTheme. The engine's theme is what a GAME's interface is drawn with,
	/// and the editor is drawn into the SAME frame as that interface - so restyling
	/// the engine's default would restyle every game as well. The editor's palette is
	/// therefore its own, and the two only meet where the editor publishes a
	/// retained-mode canvas (see EditorWindow).
	///
	/// The values are the design's own: a neutral dark grey window, panels a shade
	/// lighter, a darker strip for a tab bar and for input, one blue for what is
	/// selected and one grey for what the pointer is over.
	/// </summary>
	internal static class EditorPalette
	{
		// -------- Surfaces --------
		/// <summary>The window behind every panel.</summary>
		public static readonly Color WindowBackground = FromRgb(0x232323);

		/// <summary>A panel: the surface a view's content sits on.</summary>
		public static readonly Color PanelBackground = FromRgb(0x383838);

		/// <summary>The chrome above the workspace: the menu bar and the toolbar.</summary>
		public static readonly Color HeaderBackground = FromRgb(0x3c3c3c);

		/// <summary>The strip a panel's tabs sit in.</summary>
		public static readonly Color TabBarBackground = FromRgb(0x2e2e2e);

		/// <summary>A field, a search box, an editable value.</summary>
		public static readonly Color InputBackground = FromRgb(0x2b2b2b);

		/// <summary>A component block of the inspector: a card on the panel.</summary>
		public static readonly Color ComponentBackground = FromRgb(0x3f3f3f);

		// -------- Lines --------
		/// <summary>The hairline that separates a strip from what is under it.</summary>
		public static readonly Color Border = FromRgb(0x1b1b1b);

		/// <summary>A softer separation, between two rows of one panel.</summary>
		public static readonly Color BorderSoft = FromRgb(0x2b2b2b);

		// -------- Text --------
		public static readonly Color Text = FromRgb(0xc8c8c8);
		public static readonly Color TextDim = FromRgb(0x9a9a9a);
		public static readonly Color TextBright = FromRgb(0xe8e8e8);
		public static readonly Color TextFaint = FromRgb(0x7a7a7a);

		// -------- Interaction --------
		/// <summary>What the selection draws with: a row, a tab, a chosen tool.</summary>
		public static readonly Color Selection = FromRgb(0x2c5d87);

		/// <summary>What the pointer is over.</summary>
		public static readonly Color Hover = FromRgb(0x454545);

		/// <summary>The play control, which is the one control that starts something.</summary>
		public static readonly Color PlayGreen = FromRgb(0x8fd67a);

		// -------- Asset kinds --------
		// One colour per kind the asset browser can show, so a grid of tiles reads
		// as kinds rather than as squares: the colour IS the type at tile size.
		public static readonly Color AssetFolder = FromRgb(0xd4b062);
		public static readonly Color AssetScript = FromRgb(0x6ba3d6);
		public static readonly Color AssetScene = FromRgb(0x8fb4d9);
		public static readonly Color AssetMaterial = FromRgb(0xd98f6b);
		public static readonly Color AssetTexture = FromRgb(0x8fd67a);
		public static readonly Color AssetShader = FromRgb(0xc79fd9);
		public static readonly Color AssetAudio = FromRgb(0xd9c46b);
		public static readonly Color AssetUnknown = FromRgb(0x9a9a9a);

		// -------- Measurements (pixels) --------
		// The heights the design uses: a 24-pixel menu bar and tab bar, a 32-pixel
		// toolbar, 20-pixel rows. They are constants because they are what the
		// layout reserves, and a value that moved would move every rectangle.
		public const float MenuBarHeight = 24.0f;
		public const float ToolbarHeight = 32.0f;
		public const float TabBarHeight = 24.0f;
		public const float RowHeight = 20.0f;
		public const float StatusBarHeight = 22.0f;

		/// <summary>The row a panel's search field sits in.</summary>
		public const float SearchRowHeight = 24.0f;
		public const float FieldHeight = 18.0f;
		public const float IconSize = 10.0f;
		public const float TileIconSize = 34.0f;
		public const float TileWidth = 76.0f;
		public const float TileHeight = 62.0f;

		/// <summary>The gap between two panels of the workspace.</summary>
		public const float PanelGap = 3.0f;

		/// <summary>How far a child row is indented under its parent.</summary>
		public const float IndentPerDepth = 14.0f;

		/// <summary>An eight-bit RGB triple as an opaque colour.</summary>
		private static Color FromRgb(int rgb) => new Color(
			((rgb >> 16) & 0xFF) / 255.0f,
			((rgb >> 8) & 0xFF) / 255.0f,
			(rgb & 0xFF) / 255.0f,
			1.0f);

		/// <summary>
		/// The colour a kind of asset draws its tile with. The KIND is what the
		/// project recorded in the asset's metadata, or what the browser derived from
		/// the extension, so this is a lookup over a name rather than over a path.
		/// </summary>
		public static Color ForAssetKind(string assetKind)
		{
			switch (assetKind)
			{
				case "Script": return AssetScript;
				case "Json":
				case "Data": return AssetAudio;
				case "Scene": return AssetScene;
				case "Material": return AssetMaterial;
				case "Texture": return AssetTexture;
				case "Shader": return AssetShader;
				case "Audio": return AssetAudio;
				case "Assets": return AssetScene;
				case "Mesh":
				case "Model": return AssetMaterial;
				default: return AssetUnknown;
			}
		}
	}
}
