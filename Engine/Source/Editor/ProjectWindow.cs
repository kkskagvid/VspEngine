using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;

using VspEngine;
using VspEngine.Assets;
using VspEngine.Rendering;
using VspEngine.Serialization;
using VspEngine.UI;
using VspEngine.UI.IMGUI;

namespace VspEditor
{
	/// <summary>
	/// THE PROJECT BROWSER, AS A WINDOW: the project's file hierarchy beside the
	/// assets in the selected folder, with a search that filters both and the
	/// create/delete actions a browser needs.
	///
	/// THE DRAWING IS <see cref="OnGUI"/>: the base class draws the window's chrome
	/// and then calls it. The listing is what the DISK says, read on demand: a file
	/// added outside the editor shows up when the browser is refreshed, and nothing
	/// is cached between refreshes.
	///
	/// Nothing throws: an unreadable asset directory is reported once and the window
	/// draws its chrome with no rows.
	/// </summary>
	public sealed class ProjectWindow : EditorDockWindow
	{
		private const int SearchFieldId = 3900;
		private const int ActionButtonIdBase = 3000;
		private const int ScrollbarId = 3950;

		private static readonly float ScrollbarWidth = 10f;
		private static readonly float FolderColumnWidth = 270f;

		private static readonly string[] AssetTypes = new[] { "Scene", "Material", "Text" };

		private readonly List<AssetEntry> assets = new List<AssetEntry>();
		private readonly List<int> visibleAssets = new List<int>();
		private readonly List<ProjectTreeEntry> visibleChildFolders = new();
		private sealed class ProjectTreeEntry
		{
			public string Name = string.Empty;
			public string RelativePath = string.Empty;
			public string FullPath = string.Empty;
			public bool IsDirectory;
			public int Depth;
			public int ParentIndex = -1;
			public bool HasChildren;
		}
		private readonly List<ProjectTreeEntry> treeEntries = new List<ProjectTreeEntry>();
		private readonly List<int> visibleTreeRows = new List<int>();
		private readonly List<bool> treeMatches = new List<bool>();
		private readonly HashSet<string> collapsedTreePaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		private string? appliedTreeSearch;
		private string? m_sAppliedSearch;
		private string? appliedFolder;

		private string searchText = string.Empty;
		private string errorText = string.Empty;
		private bool needsRefresh = true;
		private int selectedAssetIndex = -1;
		private string selectedFolder = ".";
		private int createTypeIndex;
		private float folderScroll;
		private float assetScroll;
		private bool m_bConfirmDelete;

		/// <summary>Opens the window at a rectangle. The application places it.</summary>
		public ProjectWindow(string title, UiRect initialBounds)
			: base(title, initialBounds)
		{
			Icon = EditorIcon.Project;
		}

		/// <summary>Rows the project view drew last frame.</summary>
		public int ItemCount { get; private set; }

		/// <summary>Assets the last walk found.</summary>
		public int AssetCount => assets.Count;

		/// <summary>The asset the browser has selected, or null.</summary>
		public AssetEntry? SelectedAsset =>
			selectedAssetIndex >= 0 && selectedAssetIndex < assets.Count ? assets[selectedAssetIndex] : null;

		/// <summary>The last reason the asset walk failed, or empty.</summary>
		public string LastError => errorText;

		/// <summary>Asks the browser to read the disk again on its next draw.</summary>
		public void RequestRefresh() => needsRefresh = true;

		/// <summary>The text the search field holds; empty means "no filtering".</summary>
		public string SearchText
		{
			get => searchText;
			set => searchText = value ?? string.Empty;
		}

		/// <summary>Creates an asset of the type the browser has chosen.</summary>
		public bool CreateSelectedType()
		{
			string type = AssetTypes[Math.Clamp(createTypeIndex, 0, AssetTypes.Length - 1)];
			string file = type + (type == "Text" ? ".txt" : AssetDocumentFile.FileExtension);
			bool bCreated = ProjectAssets.Create(type, Path.Combine(selectedFolder, file), out errorText);
			if (bCreated) RequestRefresh();
			return bCreated;
		}

		/// <summary>Deletes the asset the browser has selected.</summary>
		public bool DeleteSelected()
		{
			AssetEntry? selected = SelectedAsset;
			if (selected == null)
			{
				errorText = "no asset is selected";
				Debug.LogError("Editor: the project browser has no asset selected to delete.");
				return false;
			}

			bool didDelete = ProjectAssets.Delete(selected.FilePath, out errorText);
			if (didDelete)
			{
				selectedAssetIndex = -1;
				RequestRefresh();
			}
			return didDelete;
		}

		/// <summary>
		/// WHAT THE WINDOW SHOWS, drawn by the base class once the chrome is done.
		/// </summary>
		protected override void OnGUI()
		{
			ItemCount = 0;
			UiRect content = ContentBounds;
			if (content.Width <= 16.0f || content.Height <= 16.0f)
			{
				return;
			}

			if (needsRefresh)
			{
				Refresh();
			}

			UiRect actionRow = new UiRect(content.Left, content.Top, content.Width, EditorColors.RowHeight);
			DrawActionRow(actionRow);

			UiRect searchRow = new UiRect(content.Left, actionRow.Bottom + 2.0f, content.Width, EditorColors.RowHeight);
			EditorWidgets.SearchField(Ui, SearchFieldId, SearchFieldId + 1, searchRow, ref searchText, Font, "Search assets");

			UiRect pBreadcrumb = new UiRect(content.Left, searchRow.Bottom + 3, content.Width, 24);
			UiRect listArea = new UiRect(content.Left, pBreadcrumb.Bottom + 2, content.Width, MathF.Max(0, content.Bottom - pBreadcrumb.Bottom - 2));
			if (listArea.Height <= 1.0f)
			{
				return;
			}

			float folderWidth = MathF.Min(FolderColumnWidth, MathF.Max(60.0f, listArea.Width * 0.4f));
			UiRect folderArea = new UiRect(listArea.Left, listArea.Top, folderWidth, listArea.Height);
			UiRect assetArea = new UiRect(folderArea.Right + 2.0f, listArea.Top, MathF.Max(20.0f, listArea.Right - folderArea.Right - 2.0f), listArea.Height);

			Ui.Rectangle(folderArea, EditorColors.InputBackground);
			Ui.Border(folderArea, EditorColors.Border, 1.0f);
			Ui.Rectangle(assetArea, EditorColors.InputBackground);
			Ui.Border(assetArea, EditorColors.Border, 1.0f);

			DrawFolderList(folderArea);
			FilterRows();
			DrawBreadcrumb(pBreadcrumb);
			DrawAssetList(assetArea);
		}

		private void DrawBreadcrumb(UiRect pBreadcrumb)
		{
			Ui.Rectangle(pBreadcrumb, EditorColors.TitleBackground);
			Ui.Rectangle(new UiRect(pBreadcrumb.Left, pBreadcrumb.Bottom - 1.0f, pBreadcrumb.Width, 1.0f), EditorColors.Border);
			EditorIcons.Draw(Ui, EditorIcon.Folder, new UiRect(pBreadcrumb.Left + 6.0f, pBreadcrumb.Top + 6.0f, 12.0f, 12.0f),
				EditorColors.ForIcon(EditorIcon.Folder));
			if (Font == null || !Font.IsValid)
			{
				return;
			}

			string sPath = selectedFolder == "." ? "Assets" : "Assets  /  " + selectedFolder.Replace("/", "  /  ");
			string sCount = (visibleChildFolders.Count + visibleAssets.Count) + " items";
			float fCountWidth = IMGUIUtility.MeasureTextWidth(Font, sCount) + 12.0f;
			float fTextTop = pBreadcrumb.Top + MathF.Max(0.0f, (pBreadcrumb.Height - Font.LineHeight) * 0.5f);
			string sFittedPath = IMGUIUtility.Ellipsize(Font, sPath, MathF.Max(0.0f, pBreadcrumb.Width - fCountWidth - 30.0f));
			Ui.Label(Font, sFittedPath, new Vector2(pBreadcrumb.Left + 24.0f, fTextTop), EditorColors.Text);
			Ui.Label(Font, sCount, new Vector2(pBreadcrumb.Right - fCountWidth + 4.0f, fTextTop), EditorColors.TextFaint);
		}

		/// <summary>The three actions a browser offers: create, delete and refresh.</summary>
		private void DrawActionRow(UiRect row)
		{
			bool bWide = row.Width >= 380.0f;
			float fCreateWidth = bWide ? 82.0f : 58.0f;
			float fDeleteWidth = bWide ? 82.0f : 58.0f;
			float fRefreshWidth = bWide ? 88.0f : 64.0f;
			float fButtonArea = fCreateWidth + fDeleteWidth + fRefreshWidth + 16.0f;
			float fDropdownWidth = MathF.Min(138.0f, MathF.Max(50.0f, row.Width - fButtonArea));

			UiRect dropdown = new UiRect(row.Left, row.Top, fDropdownWidth, row.Height);
			UiRect createButton = new UiRect(dropdown.Right + 4.0f, row.Top, fCreateWidth, row.Height);
			UiRect deleteButton = new UiRect(createButton.Right + 4.0f, row.Top, fDeleteWidth, row.Height);
			UiRect refreshButton = new UiRect(deleteButton.Right + 4.0f, row.Top, fRefreshWidth, row.Height);

			Ui.DropdownControl(ActionButtonIdBase, dropdown, AssetTypes, ref createTypeIndex, Font, "Type");
			FieldCountingButton(ActionButtonIdBase + 1, createButton, EditorIcon.Create, "Create", true, false, null, null, EditorColors.AccentPlay);
			bool bCanDelete = SelectedAsset != null || m_bConfirmDelete;
			FieldCountingButton(ActionButtonIdBase + 2, deleteButton, EditorIcon.Trash, m_bConfirmDelete ? "Sure?" : "Delete",
				bCanDelete, m_bConfirmDelete, EditorColors.AccentStopSurface, EditorColors.AccentStop, EditorColors.AccentStop);
			FieldCountingButton(ActionButtonIdBase + 3, refreshButton, EditorIcon.Refresh, "Refresh", true, false, null, null, EditorColors.ForIcon(EditorIcon.Refresh));
		}

		/// <summary>A button that also counts as a drawn item, so the report follows the rows.</summary>
		private void FieldCountingButton(int id, UiRect bounds, EditorIcon eIcon, string label,
			bool bEnabled, bool bActive, Color? pActiveFill, Color? pActiveBorder, Color? pIconColor)
		{
			ItemCount++;
			if (!EditorWidgets.IconButton(Ui, id, bounds, eIcon, label, Font, bEnabled, bActive, pActiveFill, pActiveBorder, pIconColor))
			{
				return;
			}

			switch (id - ActionButtonIdBase)
			{
				case 1:
					CreateSelectedType();
					break;
				case 2:
					if (m_bConfirmDelete) { DeleteSelected(); m_bConfirmDelete = false; }
					else m_bConfirmDelete = SelectedAsset != null;
					break;
				default:
					if (!AssetCompiler.Import(ProjectAssets.AssetDirectoryPath, out errorText)) break;
					RequestRefresh();
					break;
			}
		}

		/// <summary>The project's folders and files, as an expandable tree.</summary>
		private void DrawFolderList(UiRect area)
		{
			BuildTreeRows();
			float contentHeight = visibleTreeRows.Count * EditorColors.RowHeight;
			float maximumScroll = MathF.Max(0.0f, contentHeight - area.Height);
			if (area.Contains(Ui.FrameInput.MousePosition))
			{
				folderScroll -= Ui.FrameInput.ScrollDelta.Y * EditorColors.RowHeight * 3.0f;
			}
			folderScroll = Math.Clamp(folderScroll, 0.0f, maximumScroll);

			Ui.DrawList?.PushClip(area);
			int iFirst = Math.Max(0, (int)(folderScroll / EditorColors.RowHeight));
			int iLast = Math.Min(visibleTreeRows.Count, (int)((folderScroll + area.Height) / EditorColors.RowHeight) + 1);
			for (int rowIndex = iFirst; rowIndex < iLast; ++rowIndex)
			{
				ProjectTreeEntry entry = treeEntries[visibleTreeRows[rowIndex]];
				float rowTop = area.Top - folderScroll + (rowIndex * EditorColors.RowHeight);
				if (rowTop + EditorColors.RowHeight <= area.Top || rowTop >= area.Bottom)
				{
					continue;
				}

				UiRect rowBounds = new UiRect(area.Left, MathF.Max(rowTop, area.Top), area.Width, MathF.Min(rowTop + EditorColors.RowHeight, area.Bottom) - MathF.Max(rowTop, area.Top));
				bool isSelected = !entry.IsDirectory ? SelectedAsset?.RelativePath == entry.RelativePath : entry.RelativePath == selectedFolder;
				if (isSelected)
				{
					Ui.Rectangle(rowBounds, EditorColors.Selection);
					Ui.Rectangle(new UiRect(rowBounds.Left, rowBounds.Top, 2.0f, rowBounds.Height), EditorColors.Accent);
				}
				else if (rowBounds.Contains(Ui.FrameInput.MousePosition))
				{
					Ui.Rectangle(rowBounds, EditorColors.Hover);
				}

				float fIndent = 6.0f + entry.Depth * 16.0f;
				float iconLeft = rowBounds.Left + fIndent + 14;
				if (entry.HasChildren)
				{
					bool bExpanded = searchText.Length > 0 || !collapsedTreePaths.Contains(entry.RelativePath);
					UiRect pChevronBounds = new UiRect(rowBounds.Left + fIndent, rowTop + ((EditorColors.RowHeight - 11.0f) * 0.5f), 11.0f, 11.0f);
					Ui.Chevron(pChevronBounds, bExpanded, EditorColors.TextDim);
				}
				EditorIcon eEntryIcon = ResolveTreeEntryIcon(entry);
				EditorIcons.Draw(Ui, eEntryIcon, new UiRect(iconLeft, rowTop + ((EditorColors.RowHeight - 12.0f) * 0.5f), 12.0f, 12.0f));
				if (Font != null && Font.IsValid)
				{
					float fTextLeft = iconLeft + 17.0f;
					float fMaxWidth = MathF.Max(0.0f, area.Right - ScrollbarWidth - fTextLeft - 4.0f);
					float fTextTop = rowTop + MathF.Max(0.0f, (EditorColors.RowHeight - Font.LineHeight) * 0.5f);
					Ui.Label(Font, IMGUIUtility.Ellipsize(Font, entry.Name, fMaxWidth), new Vector2(fTextLeft, fTextTop),
						isSelected ? EditorColors.TextBright : EditorColors.Text);
				}
				ItemCount++;

				if (Ui.FrameInput.WasMouseButtonPressed && rowBounds.Contains(Ui.FrameInput.MousePosition) && Ui.FrameInput.MousePosition.X < area.Right - ScrollbarWidth)
				{
					if (searchText.Length == 0 && entry.HasChildren && Ui.FrameInput.MousePosition.X >= rowBounds.Left + fIndent && Ui.FrameInput.MousePosition.X < iconLeft)
					{
						if (!collapsedTreePaths.Remove(entry.RelativePath)) collapsedTreePaths.Add(entry.RelativePath);
						appliedTreeSearch = null;
						continue;
					}
					OpenFolder(entry.IsDirectory ? entry.RelativePath : ParentPath(entry.RelativePath));
					if (!entry.IsDirectory)
						selectedAssetIndex = assets.FindIndex(asset => asset.RelativePath == entry.RelativePath);
				}
			}
			Ui.DrawList?.PopClip();

			if (contentHeight > area.Height + 0.5f)
			{
				UiRect barBounds = new UiRect(area.Right - ScrollbarWidth, area.Top, ScrollbarWidth, area.Height);
				float scrollFraction = maximumScroll > 0.0f ? folderScroll / maximumScroll : 0.0f;
				if (Ui.ScrollbarControl(ScrollbarId, barBounds, ref scrollFraction, area.Height / MathF.Max(1.0f, contentHeight)))
				{
					folderScroll = scrollFraction * maximumScroll;
				}
			}
		}

		private void OpenFolder(string path)
		{
			selectedFolder = path;
			selectedAssetIndex = -1;
			m_bConfirmDelete = false;
			assetScroll = 0;
			searchText = string.Empty;
			while (path != ".")
			{
				path = ParentPath(path);
				if (collapsedTreePaths.Remove(path)) appliedTreeSearch = null;
			}
		}

		/// <summary>Show the folder's direct children first, then its files.</summary>
		private void DrawAssetList(UiRect area)
		{
			int childFolderCount = visibleChildFolders.Count;
			int totalRows = childFolderCount + visibleAssets.Count;
			float contentHeight = totalRows * EditorColors.RowHeight;
			float maximumScroll = MathF.Max(0.0f, contentHeight - area.Height);
			if (area.Contains(Ui.FrameInput.MousePosition))
			{
				assetScroll -= Ui.FrameInput.ScrollDelta.Y * EditorColors.RowHeight * 3.0f;
			}
			assetScroll = Math.Clamp(assetScroll, 0.0f, maximumScroll);

			Ui.DrawList?.PushClip(area);
			int iFirst = Math.Max(0, (int)(assetScroll / EditorColors.RowHeight));
			int iLast = Math.Min(totalRows, (int)((assetScroll + area.Height) / EditorColors.RowHeight) + 1);
			for (int assetRowIndex = iFirst; assetRowIndex < iLast; ++assetRowIndex)
			{
				bool isFolder = assetRowIndex < childFolderCount;
				int assetIndex = isFolder ? -1 : visibleAssets[assetRowIndex - childFolderCount];
				AssetEntry? entry = isFolder ? null : assets[assetIndex];
				float rowTop = area.Top - assetScroll + (assetRowIndex * EditorColors.RowHeight);
				if (rowTop + EditorColors.RowHeight <= area.Top || rowTop >= area.Bottom)
				{
					continue;
				}

				float visibleTop = MathF.Max(rowTop, area.Top);
				float visibleBottom = MathF.Min(rowTop + EditorColors.RowHeight, area.Bottom);
				UiRect rowBounds = new UiRect(area.Left, visibleTop, area.Width, MathF.Max(0.0f, visibleBottom - visibleTop));

				bool isSelected = !isFolder && assetIndex == selectedAssetIndex;
				if (isSelected)
				{
					Ui.Rectangle(rowBounds, EditorColors.Selection);
					Ui.Rectangle(new UiRect(rowBounds.Left, rowBounds.Top, 2.0f, rowBounds.Height), EditorColors.Accent);
				}
				else if (rowBounds.Contains(Ui.FrameInput.MousePosition))
				{
					Ui.Rectangle(rowBounds, EditorColors.Hover);
				}

				float left = rowBounds.Left + 8;
				EditorIcon eIcon = isFolder ? EditorIcon.Folder : ResolveAssetIcon(entry!);
				EditorIcons.Draw(Ui, eIcon, new UiRect(left, rowTop + ((EditorColors.RowHeight - 12.0f) * 0.5f), 12.0f, 12.0f));
				string name = isFolder ? visibleChildFolders[assetRowIndex].Name : entry!.FileName;
				float typeLeft = rowBounds.Left + MathF.Max(90, rowBounds.Width * 0.55f);
				if (Font != null && Font.IsValid)
				{
					float fTextTop = rowTop + MathF.Max(0.0f, (EditorColors.RowHeight - Font.LineHeight) * 0.5f);
					Ui.Label(Font, IMGUIUtility.Ellipsize(Font, name, MathF.Max(0, typeLeft - left - 24)),
						new Vector2(left + 18, fTextTop), isSelected ? EditorColors.TextBright : EditorColors.Text);
					string sType = isFolder ? "Folder" : entry!.AssetType;
					Ui.Label(Font, sType, new Vector2(typeLeft, fTextTop), isSelected ? EditorColors.Text : EditorColors.TextDim);
				}
				ItemCount++;

				if (Ui.FrameInput.WasMouseButtonPressed && rowBounds.Contains(Ui.FrameInput.MousePosition) && Ui.FrameInput.MousePosition.X < area.Right - ScrollbarWidth)
				{
					if (isFolder)
					{
						OpenFolder(visibleChildFolders[assetRowIndex].RelativePath);
						break;
					}
					selectedAssetIndex = assetIndex;
					m_bConfirmDelete = false;
				}
			}
			Ui.DrawList?.PopClip();

			if (totalRows == 0)
			{
				Ui.Label(Font, errorText.Length > 0 ? errorText : "No assets", new Vector2(area.Left + 8.0f, area.Top + 6.0f), EditorColors.TextFaint);
			}

			if (contentHeight > area.Height + 0.5f)
			{
				UiRect barBounds = new UiRect(area.Right - ScrollbarWidth, area.Top, ScrollbarWidth, area.Height);
				float scrollFraction = maximumScroll > 0.0f ? assetScroll / maximumScroll : 0.0f;
				if (Ui.ScrollbarControl(ScrollbarId + 1, barBounds, ref scrollFraction, area.Height / MathF.Max(1.0f, contentHeight)))
				{
					assetScroll = scrollFraction * maximumScroll;
				}
			}
		}

		private static EditorIcon ResolveTreeEntryIcon(ProjectTreeEntry pEntry)
		{
			if (pEntry.IsDirectory) return EditorIcon.Folder;
			return ResolveIconByExtension(pEntry.Name, null);
		}

		private static EditorIcon ResolveAssetIcon(AssetEntry pEntry) =>
			ResolveIconByExtension(pEntry.FileName, pEntry.AssetType);

		private static EditorIcon ResolveIconByExtension(string sFileName, string? sAssetType)
		{
			string sExt = Path.GetExtension(sFileName).ToLowerInvariant();
			return sExt switch
			{
				".vsf" or ".hlsl" => EditorIcon.FileShader,
				".cs" => EditorIcon.Script,
				".yaml" => EditorIcon.FileConfig,
				".assets" => string.Equals(sAssetType, "Material", StringComparison.OrdinalIgnoreCase) ? EditorIcon.Material : EditorIcon.FileScene,
				".fbx" or ".obj" or ".usdc" or ".gltf" or ".glb" => EditorIcon.Mesh,
				_ => EditorIcon.FileText,
			};
		}

		/// <summary>Reads the asset directory through the project's own walk.</summary>
		private void Refresh()
		{
			needsRefresh = false;
			EditorApplication.RefreshInspectorResources();
			m_sAppliedSearch = null;
			string? sSelectedPath = SelectedAsset?.RelativePath;
			assets.Clear();

			List<AssetEntry> found = ProjectAssets.List(out errorText);
			assets.AddRange(found);
			if (errorText.Length > 0)
			{
				Debug.LogError("Editor: the project's assets could not be listed: " + errorText + ".");
			}

			BuildFileTree(ProjectAssets.AssetDirectoryPath);
			if (!treeEntries.Exists(entry => entry.IsDirectory && entry.RelativePath == selectedFolder))
				OpenFolder(".");
			selectedAssetIndex = sSelectedPath == null ? -1 : assets.FindIndex(pEntry =>
				string.Equals(pEntry.RelativePath, sSelectedPath, StringComparison.OrdinalIgnoreCase) ||
				string.Equals(pEntry.FilePath, sSelectedPath, StringComparison.OrdinalIgnoreCase));
		}

		private void BuildFileTree(string sAssetDirectory)
		{
			treeEntries.Clear();
			visibleTreeRows.Clear();
			appliedTreeSearch = null;
			if (!Directory.Exists(sAssetDirectory)) return;

			Stack<ProjectTreeEntry> pending = new Stack<ProjectTreeEntry>();
			pending.Push(new ProjectTreeEntry
			{
				Name = Path.GetFileName(Path.TrimEndingDirectorySeparator(sAssetDirectory)),
				RelativePath = ".",
				FullPath = sAssetDirectory,
				IsDirectory = true,
			});
			while (pending.Count > 0)
			{
				ProjectTreeEntry entry = pending.Pop();
				int iParent = treeEntries.Count;
				treeEntries.Add(entry);
				if (!entry.IsDirectory) continue;
				try
				{
					string[] directories = Directory.GetDirectories(entry.FullPath);
					string[] files = Directory.GetFiles(entry.FullPath);
					Array.Sort(directories, StringComparer.OrdinalIgnoreCase);
					Array.Sort(files, StringComparer.OrdinalIgnoreCase);
					for (int iFile = files.Length - 1; iFile >= 0; --iFile)
					{
						string extension = Path.GetExtension(files[iFile]);
						if (string.Equals(extension, AssetMetaDataFile.FileExtension, StringComparison.OrdinalIgnoreCase) ||
							string.Equals(extension, ".meta", StringComparison.OrdinalIgnoreCase)) continue;
						pending.Push(CreateTreeChild(files[iFile], entry, iParent, false));
						entry.HasChildren = true;
					}
					for (int iDirectory = directories.Length - 1; iDirectory >= 0; --iDirectory)
					{
						if ((File.GetAttributes(directories[iDirectory]) & FileAttributes.ReparsePoint) != 0) continue;
						pending.Push(CreateTreeChild(directories[iDirectory], entry, iParent, true));
						entry.HasChildren = true;
					}
				}
				catch (Exception error) when (error is IOException or UnauthorizedAccessException)
				{
					errorText = error.Message;
				}
			}
		}

		private void BuildTreeRows()
		{
			if (appliedTreeSearch == searchText) return;
			appliedTreeSearch = searchText;
			visibleTreeRows.Clear();
			treeMatches.Clear();
			bool searching = searchText.Length > 0;
			for (int iEntry = 0; iEntry < treeEntries.Count; ++iEntry)
			{
				ProjectTreeEntry entry = treeEntries[iEntry];
				treeMatches.Add(!searching || Contains(entry.Name, searchText) || Contains(entry.RelativePath, searchText));
			}
			for (int iEntry = treeEntries.Count - 1; iEntry >= 0; --iEntry)
				if (treeMatches[iEntry] && treeEntries[iEntry].ParentIndex >= 0) treeMatches[treeEntries[iEntry].ParentIndex] = true;

			int hiddenDepth = -1;
			for (int iEntry = 0; iEntry < treeEntries.Count; ++iEntry)
			{
				ProjectTreeEntry entry = treeEntries[iEntry];
				if (hiddenDepth >= 0 && entry.Depth > hiddenDepth && searchText.Length == 0) continue;
				hiddenDepth = -1;
				if (!treeMatches[iEntry]) continue;
				visibleTreeRows.Add(iEntry);
				if (searchText.Length == 0 && entry.IsDirectory && collapsedTreePaths.Contains(entry.RelativePath)) hiddenDepth = entry.Depth;
			}
		}

		private static ProjectTreeEntry CreateTreeChild(string sPath, ProjectTreeEntry parent, int iParent, bool bDirectory)
		{
			string name = Path.GetFileName(sPath);
			return new ProjectTreeEntry
			{
				Name = name,
				FullPath = sPath,
				RelativePath = parent.RelativePath == "." ? name : parent.RelativePath + "/" + name,
				IsDirectory = bDirectory,
				Depth = parent.Depth + 1,
				ParentIndex = iParent,
			};
		}

		private static string ParentPath(string sPath)
		{
			int slash = sPath.LastIndexOf('/');
			return slash < 0 ? "." : sPath.Substring(0, slash);
		}

		/// <summary>Applies the folder and the search to the two lists the window draws.</summary>
		private void FilterRows()
		{
			if (m_sAppliedSearch == searchText && appliedFolder == selectedFolder) return;
			m_sAppliedSearch = searchText;
			appliedFolder = selectedFolder;
			assetScroll = 0;
			visibleChildFolders.Clear();
			foreach (ProjectTreeEntry folder in treeEntries)
			{
				if (folder.IsDirectory && folder.ParentIndex >= 0 && treeEntries[folder.ParentIndex].RelativePath == selectedFolder
					&& Contains(folder.Name, searchText)) visibleChildFolders.Add(folder);
			}

			visibleAssets.Clear();
			string prefix = selectedFolder + "/";
			for (int assetIndex = 0; assetIndex < assets.Count; ++assetIndex)
			{
				AssetEntry entry = assets[assetIndex];
				if (entry.FileName.EndsWith(".meta", StringComparison.OrdinalIgnoreCase)) continue;
				bool matchesFolder = entry.Folder == selectedFolder || (searchText.Length > 0 &&
					(selectedFolder == "." || entry.Folder.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)));
				bool matchesSearch = searchText.Length == 0 ||
					Contains(entry.FileName, searchText) || Contains(entry.AssetType, searchText) || Contains(entry.Folder, searchText);

				if (matchesFolder && matchesSearch)
				{
					visibleAssets.Add(assetIndex);
				}
			}
		}

		private static bool Contains(string text, string fragment) =>
			text.IndexOf(fragment, StringComparison.OrdinalIgnoreCase) >= 0;
	}
}
