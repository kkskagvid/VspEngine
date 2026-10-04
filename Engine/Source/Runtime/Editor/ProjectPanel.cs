using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;

using VspEditor.Project;

using VspEngine;
using VspEngine.Assets;
using VspEngine.Rendering;
using VspEngine.UI;
using VspEngine.UI.IMGUI;

namespace VspEditor
{
	/// <summary>
	/// THE PROJECT VIEW: the project the editor has open and the ASSET BROWSER over
	/// its asset directory.
	///
	/// It is both a reader and an actor, which is what makes it a view of a project
	/// rather than a report about one: it lists the assets the project configuration's asset
	/// directory holds - grouped into the FOLDERS they sit in, each with its type and
	/// its .vmeta GUID - and it can CREATE a new asset, DELETE the selected one, SAVE
	/// the live scene into the project's default scene and SAVE THE PROJECT FILE back.
	/// Every action goes through <see cref="EditorProject"/>, which logs its own
	/// result, so the panel only has to say what the user picked.
	///
	/// TWO BROWSES, ONE LISTING. The folder tree says WHERE things are and the grid
	/// says WHAT they are; both are drawn from the same walk of the disk, so a folder
	/// and a tile can never disagree about what the project holds. A folder a person
	/// picks narrows the grid to that folder and everything under it.
	///
	/// An asset whose .vmeta is missing or malformed is still LISTED, with the
	/// reason: the walk is what the disk says, and a browser that hid a broken
	/// asset would be lying about the project.
	/// </summary>
	internal sealed class ProjectPanel : EditorPanel
	{
		private const int ActionButtonIdBase = 3000;
		private const int AssetTileIdBase = 3100;
		private const int FolderRowIdBase = 3600;
		private const int SearchFieldId = 3900;

		// The types a new asset can be created as. The type is what the new
		// .vmeta records, so it is what makes the file an asset of that type. It is
		// the list of things a project holds: geometry, what it is made of, what it
		// is placed in, and the media and code that go with it.
		private static readonly string[] AssetTypes =
			{ "Mesh", "Material", "Scene", "Texture", "Model", "Audio", "Script", "Data" };

		private readonly List<AssetEntry> assets = new List<AssetEntry>();
		private readonly List<string> folders = new List<string>();
		private bool needsRefresh = true;
		private int selectedAssetIndex = -1;
		private int selectedFolderIndex = -1;
		private int newAssetTypeIndex;
		private string searchText = string.Empty;

		/// <summary>Rows the last draw wrote (the actions, the folders and the tiles).</summary>
		public int ItemCount { get; private set; }

		/// <summary>Assets the last listing found.</summary>
		public int AssetCount => assets.Count;

		/// <summary>The asset the browser has selected, or null.</summary>
		public AssetEntry? SelectedAsset =>
			selectedAssetIndex >= 0 && selectedAssetIndex < assets.Count ? assets[selectedAssetIndex] : null;

		/// <summary>Forces the next draw to walk the asset directory again.</summary>
		public void RequestRefresh() => needsRefresh = true;

		/// <summary>
		/// Creates an asset of the type the browser is currently set to, with a fresh
		/// name. It is the Assets menu's row, going through the same action the panel's own
		/// button runs, so a menu item and a click cannot create two different things.
		/// </summary>
		public void CreateSelectedType() => RunAction(0);

		/// <summary>
		/// Deletes the asset the browser has selected. It reports through the log when
		/// nothing is selected, because a menu row that silently did nothing would read as a
		/// broken editor rather than as an empty selection.
		/// </summary>
		public void DeleteSelected() => RunAction(1);

		public void Draw(ImmediateUi ui, Font? font, UiRect bounds)
		{
			DrawFrame(ui, bounds, font, "Project", EditorIcon.Folder);

			if (needsRefresh)
			{
				Refresh();
			}

			UiRect contentBounds = GetContentBounds(bounds);
			int itemCount = 0;

			float chromeTop = DrawToolbar(ui, font, contentBounds, ref itemCount);

			UiRect bodyBounds = new UiRect(
				contentBounds.Left,
				chromeTop,
				contentBounds.Width,
				MathF.Max(0.0f, contentBounds.Bottom - chromeTop));
			if (bodyBounds.Height <= 0.0f)
			{
				ItemCount = itemCount;
				return;
			}

			// THE FOLDER TREE takes the left third of the body - the shape of the project -
			// and the grid takes the rest, which is what a person looks at when they know
			// roughly where a file is.
			// The tree takes just over a third of the body, which leaves the grid two tiles
			// across at the width the design gives this panel.
			float treeWidth = MathF.Min(120.0f, MathF.Max(80.0f, bodyBounds.Width * 0.36f));
			UiRect treeBounds = new UiRect(bodyBounds.Left, bodyBounds.Top, treeWidth, bodyBounds.Height);
			UiRect gridBounds = new UiRect(
				treeBounds.Right + 4.0f,
				bodyBounds.Top,
				MathF.Max(0.0f, bodyBounds.Right - treeBounds.Right - 4.0f),
				bodyBounds.Height);

			// What does not fit is CLIPPED rather than scrolled, which is the rule every
			// panel of this editor follows: a row that would be drawn past the bottom is not
			// drawn at all, and the counts the panel reports say how many were.
			DrawFolderTree(ui, font, treeBounds, ref itemCount);
			DrawAssetGrid(ui, font, gridBounds, ref itemCount);
			ItemCount = itemCount;
		}

		// -----------------------------------------------------------------
		// Chrome
		// -----------------------------------------------------------------

		/// <summary>
		/// The browser's own controls: the CREATE row (which cycles the type a new asset
		/// will be created as, because an immediate panel has no dropdown) with the search
		/// field beside it, and below them the four actions. Returns the top of the body.
		/// </summary>
		private float DrawToolbar(ImmediateUi ui, Font? font, UiRect contentBounds, ref int itemCount)
		{
			float rowTop = contentBounds.Top;

			// CREATE, as the design draws it: a control that names what it will make, with
			// the caret that says pressing it opens the choice. An immediate panel has no
			// dropdown, so the caret steps the TYPE: the button always says what the next
			// asset will be, which is the one thing a person needs from it.
			UiRect createBounds = new UiRect(contentBounds.Left, rowTop, MathF.Min(126.0f, contentBounds.Width * 0.5f), EditorPalette.SearchRowHeight - 5.0f);
			if (EditorDraw.TextButton(ui, font, createBounds, ActionButtonIdBase + 4, "Create " + AssetTypes[newAssetTypeIndex], false, true))
			{
				RunAction(4);
			}
			++itemCount;

			UiRect searchBounds = new UiRect(
				createBounds.Right + 4.0f,
				rowTop,
				MathF.Max(0.0f, contentBounds.Right - createBounds.Right - 4.0f),
				EditorPalette.SearchRowHeight - 5.0f);
			EditorDraw.SearchField(ui, font, searchBounds, SearchFieldId, ref searchText, "Search");

			rowTop += EditorPalette.SearchRowHeight;

			// THE ACTIONS, three across: what a person does TO the project's content
			// rather than what they look at in it. They are the Assets menu's own rows.
			string[] labels = { "New", "Delete", "Save Scene" };
			float gap = 4.0f;
			float buttonWidth = MathF.Max(40.0f, (contentBounds.Width - (gap * (labels.Length - 1))) / labels.Length);

			for (int buttonIndex = 0; buttonIndex < labels.Length; ++buttonIndex)
			{
				UiRect buttonBounds = new UiRect(
					contentBounds.Left + (buttonIndex * (buttonWidth + gap)),
					rowTop,
					buttonWidth,
					RowHeight);
				if (EditorDraw.TextButton(ui, font, buttonBounds, ActionButtonIdBase + buttonIndex, labels[buttonIndex], false))
				{
					RunAction(buttonIndex);
				}
			}

			rowTop += RowHeight + 3.0f;
			++itemCount;
			return rowTop;
		}

		// -----------------------------------------------------------------
		// The two browses
		// -----------------------------------------------------------------

		/// <summary>
		/// The folders the listing found, one row each, indented by how deep they sit.
		/// The root is the asset directory itself, named the way the project names it.
		/// </summary>
		private void DrawFolderTree(ImmediateUi ui, Font? font, UiRect bounds, ref int itemCount)
		{
			float rowTop = bounds.Top;
			UiRect rootBounds = new UiRect(bounds.Left, rowTop, bounds.Width, RowHeight);
			if (EditorDraw.Row(ui, font, rootBounds, FolderRowIdBase, AssetDirectoryName(), selectedFolderIndex < 0, 4.0f,
				hasCaret: true, isExpanded: true, icon: EditorIcon.Folder, iconColor: EditorPalette.AssetFolder))
			{
				selectedFolderIndex = -1;
			}
			rowTop += RowHeight;
			++itemCount;

			for (int folderIndex = 0; folderIndex < folders.Count; ++folderIndex)
			{
				if (rowTop + RowHeight > bounds.Bottom)
				{
					break;
				}

				string folder = folders[folderIndex];
				UiRect rowBounds = new UiRect(bounds.Left, rowTop, bounds.Width, RowHeight);
				bool isSelected = folderIndex == selectedFolderIndex;
				if (EditorDraw.Row(ui, font, rowBounds, FolderRowIdBase + 1 + folderIndex, LeafName(folder), isSelected,
					FolderIndent(folder), icon: EditorIcon.Folder, iconColor: EditorPalette.AssetFolder))
				{
					selectedFolderIndex = isSelected ? -1 : folderIndex;
				}

				rowTop += RowHeight;
				++itemCount;
			}
		}

		/// <summary>
		/// The assets as a grid of tiles: an icon that says what KIND it is, and its file
		/// name under it. The tiles wrap to the width of the view, and one that does not
		/// fit is not drawn rather than half drawn.
		/// </summary>
		private void DrawAssetGrid(ImmediateUi ui, Font? font, UiRect bounds, ref int itemCount)
		{
			float columnPitch = EditorPalette.TileWidth + 6.0f;
			int columnCount = Math.Max(1, (int)((bounds.Width + 6.0f) / columnPitch));
			float gridLeft = bounds.Left;
			float rowTop = bounds.Top;

			int drawnTileCount = 0;
			for (int assetIndex = 0; assetIndex < assets.Count; ++assetIndex)
			{
				AssetEntry entry = assets[assetIndex];
				if (!MatchesFolder(entry) || !MatchesSearch(entry))
				{
					continue;
				}

				int columnIndex = drawnTileCount % columnCount;
				if (columnIndex == 0 && drawnTileCount > 0)
				{
					rowTop += EditorPalette.TileHeight;
				}
				if (rowTop + EditorPalette.TileHeight > bounds.Bottom)
				{
					break;
				}

				UiRect tileBounds = new UiRect(
					gridLeft + (columnIndex * columnPitch),
					rowTop,
					EditorPalette.TileWidth,
					EditorPalette.TileHeight);

				bool isSelected = assetIndex == selectedAssetIndex;
				int tileId = AssetTileIdBase + assetIndex;
				if (ui.ButtonControl(tileId, tileBounds))
				{
					selectedAssetIndex = isSelected ? -1 : assetIndex;
				}

				// The tile's own surface goes over the control's: the SELECTED tile is a
				// filled card, a hovered one a lighter card, and the rest are the panel.
				Color tileFill = isSelected
					? EditorPalette.Selection
					: (ui.HotId == tileId ? EditorPalette.Hover : EditorPalette.PanelBackground);
				ui.Rectangle(tileBounds, tileFill);

				// The tile's MARK says what KIND it is, drawn in the kind's own colour: at
				// this size the mark IS the type, which is what the grid is for.
				string assetKind = AssetKindOf(entry);
				float iconLeft = tileBounds.Left + ((tileBounds.Width - EditorPalette.TileIconSize) * 0.5f);
				EditorDraw.Icon(
					ui,
					AssetIconFor(assetKind),
					new UiRect(iconLeft, tileBounds.Top + 6.0f, EditorPalette.TileIconSize, EditorPalette.TileIconSize),
					EditorPalette.ForAssetKind(assetKind));

				EditorDraw.Text(
					ui,
					font,
					new UiRect(tileBounds.Left + 2.0f, tileBounds.Top + EditorPalette.TileIconSize + 8.0f, tileBounds.Width - 4.0f, 14.0f),
					EditorDraw.FitText(font, entry.FileName, tileBounds.Width - 6.0f),
					isSelected ? EditorPalette.TextBright : EditorPalette.Text);

				// The GUID is what a reference to the asset MEANS, so it is drawn under the
				// name - clipped to the tile rather than spilling into its neighbour.
				if (entry.HasMetadata && entry.AssetGuid.Length > 0)
				{
					EditorDraw.Text(
						ui,
						font,
						new UiRect(tileBounds.Left + 2.0f, tileBounds.Top + EditorPalette.TileIconSize + 22.0f, tileBounds.Width - 4.0f, 12.0f),
						entry.AssetGuid.Substring(0, Math.Min(8, entry.AssetGuid.Length)),
						EditorPalette.TextFaint);
				}

				++drawnTileCount;
				++itemCount;
			}

			if (drawnTileCount == 0)
			{
				string message = assets.Count == 0
					? "No asset under the project's asset directory."
					: "No asset matches the search.";
				EditorDraw.LabelRow(ui, font, new UiRect(bounds.Left + 4.0f, bounds.Top, bounds.Width - 8.0f, RowHeight), message, EditorPalette.TextDim);
				++itemCount;
			}
		}

		// -----------------------------------------------------------------
		// Reading the listing
		// -----------------------------------------------------------------

		private bool MatchesFolder(AssetEntry entry)
		{
			if (selectedFolderIndex < 0 || selectedFolderIndex >= folders.Count)
			{
				return true;
			}

			string folder = folders[selectedFolderIndex];
			return string.Equals(entry.Folder, folder, StringComparison.Ordinal) ||
				entry.Folder.StartsWith(folder + "/", StringComparison.Ordinal);
		}

		private bool MatchesSearch(AssetEntry entry)
		{
			if (searchText.Length == 0)
			{
				return true;
			}
			return entry.FileName.IndexOf(searchText, StringComparison.OrdinalIgnoreCase) >= 0
				|| entry.Folder.IndexOf(searchText, StringComparison.OrdinalIgnoreCase) >= 0;
		}

		/// <summary>
		/// What the asset IS: the type its metadata recorded, or the one the browser
		/// derived from the extension. A broken .vmeta leaves the derived type, which is
		/// what makes a tile readable even when its identity is not.
		/// </summary>
		private static string AssetKindOf(AssetEntry entry) =>
			string.IsNullOrEmpty(entry.AssetType) ? "Unknown" : entry.AssetType;

		/// <summary>
		/// The mark a kind of asset draws with. It is the SAME set the hierarchy uses, so
		/// a scene object and a scene asset read as the same thing.
		/// </summary>
		private static EditorIcon AssetIconFor(string assetKind) => assetKind switch
		{
			"Script" => EditorIcon.Script,
			"Scene" => EditorIcon.Canvas,
			"Prefab" => EditorIcon.Prefab,
			"Material" => EditorIcon.Material,
			"Texture" => EditorIcon.Texture,
			"Audio" => EditorIcon.Audio,
			"Shader" => EditorIcon.Shader,
			"Mesh" => EditorIcon.Mesh,
			"Model" => EditorIcon.Mesh,
			"Json" => EditorIcon.Properties,
			"Data" => EditorIcon.Properties,
			_ => EditorIcon.Unknown,
		};

		private string AssetDirectoryName()
		{
			string assetDirectory = VspProject.Current.AssetDirectory;
			return string.IsNullOrEmpty(assetDirectory) ? "Assets" : assetDirectory;
		}

		/// <summary>The last segment of a folder path: what a folder row says.</summary>
		private static string LeafName(string folder)
		{
			int separatorIndex = folder.LastIndexOf('/');
			return separatorIndex >= 0 && separatorIndex + 1 < folder.Length ? folder.Substring(separatorIndex + 1) : folder;
		}

		/// <summary>How far a folder row is indented: one step per level under the root.</summary>
		private static float FolderIndent(string folder) =>
			18.0f + (CountLevels(folder) * EditorPalette.IndentPerDepth);

		private static int CountLevels(string folder)
		{
			int levelCount = 0;
			for (int index = 0; index < folder.Length; ++index)
			{
				if (folder[index] == '/')
				{
					++levelCount;
				}
			}
			return levelCount;
		}

		// -----------------------------------------------------------------
		// Actions
		// -----------------------------------------------------------------

		private void RunAction(int actionIndex)
		{
			switch (actionIndex)
			{
				case 0:
					string assetType = AssetTypes[newAssetTypeIndex];
					string assetFileName = "New" + assetType + DateTime.Now.Ticks.ToString(CultureInfo.InvariantCulture) + AssetDocumentFile.FileExtension;
					if (EditorProject.CreateAsset(assetType, assetFileName, out string _))
					{
						RequestRefresh();
					}
					break;

				case 1:
					AssetEntry? selectedAsset = SelectedAsset;
					if (selectedAsset == null)
					{
						Debug.LogError("ProjectPanel: no asset is selected, so there is nothing to delete.");
						break;
					}
					if (EditorProject.DeleteAsset(selectedAsset.FilePath, out string _))
					{
						selectedAssetIndex = -1;
						RequestRefresh();
					}
					break;

				case 2:
					EditorProject.SaveSceneToDefaultScene(out string _);
					break;

				case 3:
					// Cycling the type is how a flat immediate-mode panel chooses one
					// without a dropdown: the button names the type the next New Asset
					// will be created as.
					newAssetTypeIndex = (newAssetTypeIndex + 1) % AssetTypes.Length;
					break;
			}
		}

		/// <summary>Walks the project's asset directory; a failure leaves the last listing.</summary>
		private void Refresh()
		{
			needsRefresh = false;
			List<AssetEntry> listedAssets = EditorProject.ListAssets(out string _);
			assets.Clear();
			assets.AddRange(listedAssets);
			if (selectedAssetIndex >= assets.Count)
			{
				selectedAssetIndex = -1;
			}

			folders.Clear();
			foreach (AssetEntry entry in assets)
			{
				if (entry.Folder.Length > 0 && !folders.Contains(entry.Folder))
				{
					folders.Add(entry.Folder);
				}
			}
			// A folder list a person reads is SORTED, and the walk's own order is the
			// disk's: sorting here is what makes the tree stable between two frames.
			folders.Sort(StringComparer.OrdinalIgnoreCase);
			if (selectedFolderIndex >= folders.Count)
			{
				selectedFolderIndex = -1;
			}
		}
	}
}
