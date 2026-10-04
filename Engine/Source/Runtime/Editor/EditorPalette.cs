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
	/// THE VALUES ARE THE DESIGN'S. EditorUI.html is the editor's design document and
	/// this file is its style sheet: a neutral dark grey window, panels a shade
	/// lighter, a darker strip for a tab bar and for input, one blue for what is
	/// selected and one grey for what the pointer is over. A colour the design names
	/// is a named member here rather than a literal at a call site, so a panel never
	/// carries a private copy of \"selected blue\".
	/// </summary>
	internal static class EditorPalette
	{
		// -------- Surfaces --------
		/// <summary>The window behind every panel (--window-bg).</summary>
		public static readonly Color WindowBackground = FromRgb(0x282828);

		/// <summary>A panel: the surface a view's content sits on (--panel-bg).</summary>
		public static readonly Color PanelBackground = FromRgb(0x383838);

		/// <summary>The chrome above the workspace: the menu bar and the toolbar (--panel-header).</summary>
		public static readonly Color HeaderBackground = FromRgb(0x3c3c3c);

		/// <summary>The strip a panel's tabs sit in (--tab-bg).</summary>
		public static readonly Color TabBarBackground = FromRgb(0x2d2d2d);

		/// <summary>A field, a search box, an editable value (--input-bg).</summary>
		public static readonly Color InputBackground = FromRgb(0x2a2a2a);

		/// <summary>A component block of the inspector: a card on the panel (--comp-bg).</summary>
		public static readonly Color ComponentBackground = FromRgb(0x3c3c3c);

		/// <summary>The head of a component block (--comp-header).</summary>
		public static readonly Color ComponentHeader = FromRgb(0x454545);

		/// <summary>The scene view's picture area before anything is rendered into it.</summary>
		public static readonly Color ViewportBackground = FromRgb(0x404040);

		// -------- Lines --------
		/// <summary>The hairline that separates a strip from what is under it.</summary>
		public static readonly Color Border = FromRgb(0x191919);

		/// <summary>A softer separation, between two rows of one panel.</summary>
		public static readonly Color BorderSoft = FromRgb(0x2a2a2a);

		// -------- Text --------
		public static readonly Color Text = FromRgb(0xd2d2d2);
		public static readonly Color TextDim = FromRgb(0x969696);
		public static readonly Color TextBright = FromRgb(0xffffff);
		public static readonly Color TextFaint = FromRgb(0x7a7a7a);

		// -------- Interaction --------
		/// <summary>What the selection draws with: a row, a tab, a chosen tool.</summary>
		public static readonly Color Selection = FromRgb(0x2c5d87);

		/// <summary>The brighter blue a focused field's border draws with (--selection-hi).</summary>
		public static readonly Color SelectionHighlight = FromRgb(0x3d6e9e);

		/// <summary>What the pointer is over.</summary>
		public static readonly Color Hover = FromRgb(0x484848);

		/// <summary>The play control, which is the one control that starts something.</summary>
		public static readonly Color PlayGreen = FromRgb(0x7fc46b);

		/// <summary>The play control while a session runs (the design's amber).</summary>
		public static readonly Color PlayActive = FromRgb(0xffd86b);

		/// <summary>The status dot while the editor is ready.</summary>
		public static readonly Color StatusOk = FromRgb(0x7ac36b);

		/// <summary>The status dot while something is holding the run.</summary>
		public static readonly Color StatusWarn = FromRgb(0xd0a050);

		/// <summary>The outline drawn around what the scene view has selected.</summary>
		public static readonly Color SelectionOutline = FromRgb(0xff9840);

		// -------- Axes --------
		// One colour per axis, used by every vector field of the editor, so the same
		// letter is the same colour in the transform toolbar and the inspector.
		public static readonly Color AxisX = FromRgb(0xe06a6a);
		public static readonly Color AxisY = FromRgb(0x8ee06a);
		public static readonly Color AxisZ = FromRgb(0x6a9ce0);

		// -------- Hierarchy node kinds --------
		// The colour a mark draws with, one per kind of object the hierarchy can show.
		public static readonly Color NodeCamera = FromRgb(0x9baec4);
		public static readonly Color NodeLight = FromRgb(0xe8c860);
		public static readonly Color NodeEmpty = FromRgb(0x9a9a9a);
		public static readonly Color NodeMesh = FromRgb(0xb8b8b8);
		public static readonly Color NodeScript = FromRgb(0x7fa6d4);
		public static readonly Color NodeCanvas = FromRgb(0x8fcfc0);
		public static readonly Color NodeUi = FromRgb(0xc9a8d4);

		// -------- Asset kinds --------
		// One colour per kind the asset browser can show, so a grid of tiles reads
		// as kinds rather than as squares: the colour IS the type at tile size.
		public static readonly Color AssetFolder = FromRgb(0xd4b062);
		public static readonly Color AssetScript = FromRgb(0x6b9bd1);
		public static readonly Color AssetScene = FromRgb(0x8fa5c0);
		public static readonly Color AssetPrefab = FromRgb(0xa8c2e0);
		public static readonly Color AssetMaterial = FromRgb(0xb8d1a0);
		public static readonly Color AssetTexture = FromRgb(0xd6bebe);
		public static readonly Color AssetShader = FromRgb(0xc79fd9);
		public static readonly Color AssetAudio = FromRgb(0xc4b0d6);
		public static readonly Color AssetUnknown = FromRgb(0x9a9a9a);

		// -------- Measurements (pixels) --------
		// The heights the design uses: a 24-pixel menu bar and tab bar, a 34-pixel
		// toolbar, 20-pixel rows. They are constants because they are what the
		// layout reserves, and a value that moved would move every rectangle.
		public const float MenuBarHeight = 24.0f;
		public const float ToolbarHeight = 34.0f;
		public const float TabBarHeight = 24.0f;
		public const float RowHeight = 20.0f;
		public const float StatusBarHeight = 22.0f;

		/// <summary>The row a panel's search field sits in.</summary>
		public const float SearchRowHeight = 24.0f;

		/// <summary>The square an icon of the chrome is drawn in.</summary>
		public const float IconSize = 11.0f;

		/// <summary>The square a row's kind mark is drawn in (a hierarchy row, a tile).</summary>
		public const float NodeIconSize = 13.0f;

		/// <summary>The square a toolbar's tool mark is drawn in.</summary>
		public const float ToolIconSize = 15.0f;

		/// <summary>The square of a tile's thumbnail mark.</summary>
		public const float TileIconSize = 34.0f;
		public const float TileWidth = 76.0f;
		public const float TileHeight = 62.0f;

		/// <summary>The gap between two panels of the workspace.</summary>
		public const float PanelGap = 3.0f;

		/// <summary>The width of the strip between two columns a person drags.</summary>
		public const float ResizerWidth = 6.0f;

		/// <summary>How far a child row is indented under its parent.</summary>
		public const float IndentPerDepth = 14.0f;

		/// <summary>An eight-bit RGB triple as an opaque colour.</summary>
		private static Color FromRgb(int rgb) => new Color(
			((rgb >> 16) & 0xFF) / 255.0f,
			((rgb >> 8) & 0xFF) / 255.0f,
			(rgb & 0xFF) / 255.0f,
			1.0f);

		/// <summary>The colour the X, Y or Z axis draws with.</summary>
		public static Color ForAxis(int axisIndex) => axisIndex switch
		{
			0 => AxisX,
			1 => AxisY,
			_ => AxisZ,
		};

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
				case "Scene":
				case "Assets": return AssetScene;
				case "Prefab": return AssetPrefab;
				case "Material": return AssetMaterial;
				case "Texture": return AssetTexture;
				case "Shader": return AssetShader;
				case "Audio": return AssetAudio;
				case "Mesh":
				case "Model": return AssetMaterial;
				default: return AssetUnknown;
			}
		}
	}
}
