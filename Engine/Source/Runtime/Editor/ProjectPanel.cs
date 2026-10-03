using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;

using VspEditor.Assets;
using VspEditor.Project;

using VspEngine;
using VspEngine.UI;
using VspEngine.UI.IMGUI;

namespace VspEditor
{
	/// <summary>
	/// THE PROJECT VIEW: the project the editor has open and the ASSET BROWSER over
	/// its asset directory.
	///
	/// It is both a reader and an actor, which is what makes it a view of a project
	/// rather than a report about one: it lists the assets the .vproject's asset
	/// directory holds - grouped by folder, each with its type and its .vmeta GUID -
	/// and it can CREATE a new asset, DELETE the selected one, SAVE the live scene
	/// into the project's default scene and SAVE THE PROJECT FILE back. Every
	/// action goes through <see cref="EditorProject"/>, which logs its own result,
	/// so the panel only has to say what the user picked.
	///
	/// An asset whose .vmeta is missing or malformed is still LISTED, with the
	/// reason: the walk is what the disk says, and a browser that hid a broken
	/// asset would be lying about the project.
	/// </summary>
	internal sealed class ProjectPanel : EditorPanel
	{
		private const int ActionButtonIdBase = 3000;
		private const int AssetRowIdBase = 3100;

		// The types a new asset can be created as. The type is what the new
		// .vmeta records, so it is what makes the file an asset of that type. It is
		// the list of things a project holds: geometry, what it is made of, what it
		// is placed in, and the media and code that go with it.
		private static readonly string[] AssetTypes =
			{ "Mesh", "Material", "Scene", "Texture", "Model", "Audio", "Script", "Data" };

		private readonly List<AssetEntry> assets = new List<AssetEntry>();
		private bool needsRefresh = true;
		private int selectedAssetIndex = -1;
		private int newAssetTypeIndex;

		/// <summary>Rows the last draw wrote (the paths, the buttons and the assets).</summary>
		public int ItemCount { get; private set; }

		/// <summary>Assets the last listing found.</summary>
		public int AssetCount => assets.Count;

		/// <summary>The asset the browser has selected, or null.</summary>
		public AssetEntry? SelectedAsset =>
			selectedAssetIndex >= 0 && selectedAssetIndex < assets.Count ? assets[selectedAssetIndex] : null;

		/// <summary>Forces the next draw to walk the asset directory again.</summary>
		public void RequestRefresh() => needsRefresh = true;

		public void Draw(ImmediateUi ui, Font? font, UiRect bounds)
		{
			DrawFrame(ui, bounds, font, "Project");

			if (needsRefresh)
			{
				Refresh();
			}

			UiRect contentBounds = GetContentBounds(bounds);
			float rowTop = contentBounds.Top;
			int itemCount = 0;

			void Row(string name, string value)
			{
				if (rowTop + RowHeight > contentBounds.Bottom)
				{
					return;
				}
				DrawFieldRow(ui, new UiRect(contentBounds.Left, rowTop, contentBounds.Width, RowHeight - 2.0f), font, name, value);
				rowTop += RowHeight;
				++itemCount;
			}

			Row("Project", VspProject.Current.ProjectName);
			Row("Assets at", OrDash(VspProject.Current.AssetDirectory));
			Row("Scene", OrDash(VspProject.Current.DefaultSceneAssetPath));
			Row("Found", assets.Count.ToString(CultureInfo.InvariantCulture) + " asset(s)");

			DrawActionButtons(ui, font, contentBounds, ref rowTop, ref itemCount);

			// The asset list: grouped by folder, each row naming the type and the
			// GUID its .vmeta carries.
			string? lastFolder = null;
			for (int assetIndex = 0; assetIndex < assets.Count; ++assetIndex)
			{
				if (rowTop + RowHeight > contentBounds.Bottom)
				{
					break;
				}

				AssetEntry entry = assets[assetIndex];
				if (!string.Equals(entry.Folder, lastFolder, StringComparison.Ordinal))
				{
					lastFolder = entry.Folder;
					ui.Label(font, entry.Folder, new Vector2(contentBounds.Left + 4.0f, rowTop + 3.0f), ui.Theme.TextMutedColor);
					rowTop += RowHeight;
					++itemCount;
					if (rowTop + RowHeight > contentBounds.Bottom)
					{
						break;
					}
				}

				bool isSelected = assetIndex == selectedAssetIndex;
				string rowText = entry.FileName + "   [" + entry.AssetType + "]";
				if (!entry.HasMetadata)
				{
					rowText += entry.MetadataProblem.Length > 0 ? "   (bad .vmeta)" : "   (no .vmeta)";
				}

				UiRect rowBounds = new UiRect(contentBounds.Left, rowTop, contentBounds.Width, RowHeight - 2.0f);
				if (DrawRow(ui, rowBounds, font, rowText, isSelected, AssetRowIdBase + assetIndex))
				{
					selectedAssetIndex = isSelected ? -1 : assetIndex;
				}

				// The GUID goes on its own line, muted: it is what a reference means,
				// and it is too long to share a row with the name.
				rowTop += RowHeight;
				++itemCount;
				if (rowTop + RowHeight <= contentBounds.Bottom)
				{
					string guidText = entry.HasMetadata && entry.AssetGuid.Length > 0 ? entry.AssetGuid : entry.MetadataProblem;
					ui.Label(font, OrDash(guidText), new Vector2(contentBounds.Left + 18.0f, rowTop + 1.0f), ui.Theme.TextDisabledColor);
					rowTop += RowHeight;
					++itemCount;
				}
			}

			if (assets.Count == 0)
			{
				if (rowTop + RowHeight <= contentBounds.Bottom)
				{
					ui.Label(font, "No asset under the project's asset directory.", new Vector2(contentBounds.Left + 6.0f, rowTop + 3.0f), ui.Theme.TextMutedColor);
					++itemCount;
				}
			}

			ItemCount = itemCount;
		}

		private void DrawActionButtons(ImmediateUi ui, Font? font, UiRect contentBounds, ref float rowTop, ref int itemCount)
		{
			// One full-width row names the type a new asset is created as; pressing
			// it cycles the type, which is how a flat immediate-mode panel chooses
			// one without a dropdown control.
			if (rowTop + RowHeight > contentBounds.Bottom)
			{
				return;
			}
			UiRect typeBounds = new UiRect(contentBounds.Left, rowTop, contentBounds.Width, RowHeight - 2.0f);
			if (DrawRow(ui, typeBounds, font, "New asset type: " + AssetTypes[newAssetTypeIndex], false, ActionButtonIdBase + 4))
			{
				RunAction(4);
			}
			rowTop += RowHeight;
			++itemCount;

			// The actions themselves, four across.
			string[] labels = { "New Asset", "Delete", "Save Scene", "Save Project" };
			float gap = 4.0f;
			float buttonWidth = MathF.Max(40.0f, (contentBounds.Width - (gap * (labels.Length - 1))) / labels.Length);

			for (int buttonIndex = 0; buttonIndex < labels.Length; ++buttonIndex)
			{
				if (rowTop + RowHeight > contentBounds.Bottom)
				{
					return;
				}

				UiRect buttonBounds = new UiRect(
					contentBounds.Left + (buttonIndex * (buttonWidth + gap)),
					rowTop,
					buttonWidth,
					RowHeight - 2.0f);

				if (DrawRow(ui, buttonBounds, font, labels[buttonIndex], false, ActionButtonIdBase + buttonIndex))
				{
					RunAction(buttonIndex);
				}
			}

			rowTop += RowHeight;
			++itemCount;
		}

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
					EditorProject.SaveProject(out string _);
					break;

				case 4:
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
		}

		private static string OrDash(string value) => string.IsNullOrEmpty(value) ? "-" : value;
	}
}
