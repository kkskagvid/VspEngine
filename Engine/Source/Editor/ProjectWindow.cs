using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;

using VspEngine;
using VspEngine.Assets;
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
		private const int FolderRowIdBase = 3600;
		private const int AssetRowIdBase = 3100;
		private const int ActionButtonIdBase = 3000;
		private const int ScrollbarId = 3950;

		private static readonly float ScrollbarWidth = 10f;
		private static readonly float FolderColumnWidth = 150f;

		private static readonly string[] AssetTypes = new[] { "Scene", "Material", "Texture", "Audio", "Unknown" };

		private readonly List<AssetEntry> assets = new List<AssetEntry>();
		private readonly List<string> folders = new List<string>();
		private readonly List<int> visibleAssets = new List<int>();
		private readonly List<string> visibleFolders = new List<string>();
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
		private int m_iAppliedFolder = -2;

		private string searchText = string.Empty;
		private string errorText = string.Empty;
		private bool needsRefresh = true;
		private int selectedAssetIndex = -1;
		private int selectedFolderIndex = -1;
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
			bool bCreated = ProjectAssets.Create(AssetTypes[Math.Clamp(createTypeIndex, 0, AssetTypes.Length - 1)], string.Empty, out errorText);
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
			Ui.InputFieldControl(SearchFieldId, searchRow, ref searchText, Font, "Search assets");
			FilterRows();

			UiRect pBreadcrumb = new UiRect(content.Left, searchRow.Bottom + 3, content.Width, 24);
			string sFolder = selectedFolderIndex > 0 && selectedFolderIndex < visibleFolders.Count ? visibleFolders[selectedFolderIndex] : "All assets";
			Ui.Label(Font, "Assets / " + sFolder + "   (" + visibleAssets.Count + ")", pBreadcrumb.Min + new Vector2(6, 4), EditorColors.TextDim);
			UiRect listArea = new UiRect(content.Left, pBreadcrumb.Bottom + 2, content.Width, MathF.Max(0, content.Bottom - pBreadcrumb.Bottom - 2));
			if (listArea.Height <= 1.0f)
			{
				return;
			}

			float folderWidth = MathF.Min(FolderColumnWidth, MathF.Max(60.0f, listArea.Width * 0.4f));
			UiRect folderArea = new UiRect(listArea.Left, listArea.Top, folderWidth, listArea.Height);
			UiRect assetArea = new UiRect(folderArea.Right + 2.0f, listArea.Top, MathF.Max(20.0f, listArea.Right - folderArea.Right - 2.0f), listArea.Height);

			Ui.Rectangle(folderArea, EditorColors.InputBackground);
			Ui.Rectangle(assetArea, EditorColors.InputBackground);

			DrawFolderList(folderArea);
			FilterRows();
			DrawAssetList(assetArea);
		}

		/// <summary>The three actions a browser offers: create, delete and refresh.</summary>
		private void DrawActionRow(UiRect row)
		{
			UiRect dropdown = new UiRect(row.Left, row.Top, MathF.Min(130.0f, Math.Max(50, row.Width - 190)), row.Height);
			UiRect createButton = new UiRect(dropdown.Right + 3.0f, row.Top, 54.0f, row.Height);
			UiRect deleteButton = new UiRect(createButton.Right + 3.0f, row.Top, 54.0f, row.Height);
			UiRect refreshButton = new UiRect(deleteButton.Right + 3.0f, row.Top, 62.0f, row.Height);

			Ui.DropdownControl(ActionButtonIdBase, dropdown, AssetTypes, ref createTypeIndex, Font, "Type");
			FieldCountingButton(ActionButtonIdBase + 1, createButton, "Create");
			FieldCountingButton(ActionButtonIdBase + 2, deleteButton, m_bConfirmDelete ? "Sure?" : "Delete");
			FieldCountingButton(ActionButtonIdBase + 3, refreshButton, "Refresh");
		}

		/// <summary>A button that also counts as a drawn item, so the report follows the rows.</summary>
		private void FieldCountingButton(int id, UiRect bounds, string label)
		{
			ItemCount++;
			if (!Ui.ButtonControl(id, bounds, label, Font))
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
				bool isSelected = entry.IsDirectory && entry.RelativePath == (selectedFolderIndex >= 0 && selectedFolderIndex < visibleFolders.Count ? visibleFolders[selectedFolderIndex] : ".");
				if (isSelected)
				{
					Ui.Rectangle(rowBounds, EditorColors.Selection);
				}
				else if (rowBounds.Contains(Ui.FrameInput.MousePosition))
				{
					Ui.Rectangle(rowBounds, EditorColors.Hover);
				}

				float fIndent = 6.0f + entry.Depth * 14.0f;
				if (entry.HasChildren)
				{
					Ui.Label(Font, collapsedTreePaths.Contains(entry.RelativePath) ? ">" : "v", new Vector2(rowBounds.Left + fIndent, rowTop + 3.0f), EditorColors.TextDim);
				}
				Ui.Label(Font, entry.Name, new Vector2(rowBounds.Left + fIndent + 14.0f, rowTop + 3.0f),
					isSelected ? EditorColors.TextBright : EditorColors.Text);
				ItemCount++;

				if (Ui.FrameInput.WasMouseButtonPressed && rowBounds.Contains(Ui.FrameInput.MousePosition) && Ui.FrameInput.MousePosition.X < area.Right - ScrollbarWidth)
				{
					if (entry.HasChildren && Ui.FrameInput.MousePosition.X < rowBounds.Left + fIndent + 14.0f)
					{
						if (!collapsedTreePaths.Remove(entry.RelativePath)) collapsedTreePaths.Add(entry.RelativePath);
						appliedTreeSearch = null;
						continue;
					}
					string sFolder = entry.IsDirectory ? entry.RelativePath : ParentPath(entry.RelativePath);
					selectedFolderIndex = Math.Max(0, folders.IndexOf(sFolder));
					if (!entry.IsDirectory)
						selectedAssetIndex = assets.FindIndex(pEntry => string.Equals(pEntry.RelativePath, entry.RelativePath, StringComparison.OrdinalIgnoreCase));
					assetScroll = 0;
					m_bConfirmDelete = false;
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

		/// <summary>The assets of the selected folder, as a list a person clicks.</summary>
		private void DrawAssetList(UiRect area)
		{
			float contentHeight = visibleAssets.Count * EditorColors.RowHeight;
			float maximumScroll = MathF.Max(0.0f, contentHeight - area.Height);
			if (area.Contains(Ui.FrameInput.MousePosition))
			{
				assetScroll -= Ui.FrameInput.ScrollDelta.Y * EditorColors.RowHeight * 3.0f;
			}
			assetScroll = Math.Clamp(assetScroll, 0.0f, maximumScroll);

			Ui.DrawList?.PushClip(area);
			int iFirst = Math.Max(0, (int)(assetScroll / EditorColors.RowHeight));
			int iLast = Math.Min(visibleAssets.Count, (int)((assetScroll + area.Height) / EditorColors.RowHeight) + 1);
			for (int assetRowIndex = iFirst; assetRowIndex < iLast; ++assetRowIndex)
			{
				int assetIndex = visibleAssets[assetRowIndex];
				AssetEntry entry = assets[assetIndex];
				float rowTop = area.Top - assetScroll + (assetRowIndex * EditorColors.RowHeight);
				if (rowTop + EditorColors.RowHeight <= area.Top || rowTop >= area.Bottom)
				{
					continue;
				}

				float visibleTop = MathF.Max(rowTop, area.Top);
				float visibleBottom = MathF.Min(rowTop + EditorColors.RowHeight, area.Bottom);
				UiRect rowBounds = new UiRect(area.Left, visibleTop, area.Width, MathF.Max(0.0f, visibleBottom - visibleTop));

				bool isSelected = assetIndex == selectedAssetIndex;
				if (isSelected)
				{
					Ui.Rectangle(rowBounds, EditorColors.Selection);
				}
				else if (rowBounds.Contains(Ui.FrameInput.MousePosition))
				{
					Ui.Rectangle(rowBounds, EditorColors.Hover);
				}

				Ui.Label(Font, entry.FileName, new Vector2(rowBounds.Left + 6.0f, rowTop + 3.0f),
					isSelected ? EditorColors.TextBright : EditorColors.Text);
				Ui.Label(Font, entry.AssetType, new Vector2(rowBounds.Left + MathF.Max(90.0f, rowBounds.Width * 0.55f), rowTop + 3.0f), EditorColors.TextDim);
				ItemCount++;

				if (Ui.FrameInput.WasMouseButtonPressed && rowBounds.Contains(Ui.FrameInput.MousePosition) && Ui.FrameInput.MousePosition.X < area.Right - ScrollbarWidth)
				{
					selectedAssetIndex = assetIndex;
					m_bConfirmDelete = false;
				}
			}
			Ui.DrawList?.PopClip();

			if (visibleAssets.Count == 0)
			{
				Ui.Label(Font, errorText.Length > 0 ? errorText : "No assets", new Vector2(area.Left + 6.0f, area.Top + 3.0f), EditorColors.TextFaint);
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

		/// <summary>Reads the asset directory through the project's own walk.</summary>
		private void Refresh()
		{
			needsRefresh = false;
			m_sAppliedSearch = null;
			string? sSelectedPath = SelectedAsset?.RelativePath;
			string? sSelectedFolder = selectedFolderIndex >= 0 && selectedFolderIndex < visibleFolders.Count ? visibleFolders[selectedFolderIndex] : null;
			assets.Clear();
			folders.Clear();

			List<AssetEntry> found = ProjectAssets.List(out errorText);
			assets.AddRange(found);
			if (errorText.Length > 0)
			{
				Debug.LogError("Editor: the project's assets could not be listed: " + errorText + ".");
			}

			folders.Add(".");
			string sAssetDirectory = Project.Current.GetAssetDirectoryPath();
			if (Directory.Exists(sAssetDirectory))
			{
				try
				{
					foreach (string sDirectory in Directory.EnumerateDirectories(sAssetDirectory, "*", SearchOption.AllDirectories))
					{
						string sRelative = Path.GetRelativePath(sAssetDirectory, sDirectory).Replace('\\', '/');
						if (!string.IsNullOrEmpty(sRelative) && !sRelative.StartsWith(".", StringComparison.Ordinal) && !folders.Contains(sRelative))
						{
							folders.Add(sRelative);
						}
					}
				}
				catch (Exception pError) when (pError is IOException or UnauthorizedAccessException)
				{
					errorText = pError.Message;
				}
			}
			for (int assetIndex = 0; assetIndex < assets.Count; ++assetIndex)
			{
				string folder = assets[assetIndex].Folder;
				if (!folders.Contains(folder))
				{
					folders.Add(folder);
				}
			}
			BuildFileTree(sAssetDirectory);

			selectedFolderIndex = Math.Max(0, folders.IndexOf(sSelectedFolder ?? "."));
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
							string.Equals(extension, AssetMetaDataFile.LegacyFileExtension, StringComparison.OrdinalIgnoreCase) ||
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
			if (m_sAppliedSearch == searchText && m_iAppliedFolder == selectedFolderIndex) return;
			m_sAppliedSearch = searchText;
			m_iAppliedFolder = selectedFolderIndex;
			visibleFolders.Clear();
			visibleFolders.AddRange(folders);

			visibleAssets.Clear();
			for (int assetIndex = 0; assetIndex < assets.Count; ++assetIndex)
			{
				AssetEntry entry = assets[assetIndex];
				bool matchesFolder = selectedFolderIndex <= 0 ||
					(selectedFolderIndex < visibleFolders.Count && entry.Folder == visibleFolders[selectedFolderIndex]);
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
