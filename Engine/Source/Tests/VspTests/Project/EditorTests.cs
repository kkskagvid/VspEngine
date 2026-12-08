using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

using VspEditor;

using VspEngine;
using VspEngine.Assets;

namespace VspTests
{
	/// <summary>
	/// ASKS THE EDITOR'S PROJECT OPERATIONS TO ANSWER FOR THEMSELVES, headlessly.
	///
	/// It builds a throwaway project in a scratch directory - the Project/Config.yaml
	/// the editor reads, two assets each with a .meta and an .assets - then
	/// RE-READS them and LISTS them exactly the way the asset browser does, and
	/// finally deletes one. That is the whole edit loop a person drives from the UI,
	/// minus the UI, which is what makes it a check of the operations rather than of
	/// the buttons.
	/// </summary>
	public static class EditorSelfTest
	{
		public static int Run(out string reportText)
		{
			StringBuilder report = new StringBuilder();
			int checkCount = 0;
			int failedCheckCount = 0;

			void Check(bool hasPassed, string description)
			{
				++checkCount;
				if (!hasPassed)
				{
					++failedCheckCount;
				}
				report.Append(hasPassed ? "  [PASS] " : "  [FAIL] ").Append(description).Append('\n');
			}

			string? scratchDirectory = EditorApplication.TemporaryDirectory.Create("editor");
			if (scratchDirectory == null)
			{
				report.Append("  [FAIL] a scratch directory could not be created, so the editor operations were not exercised\n");
				report.Append("SUMMARY: 0 of 1 check(s) passed\n");
				reportText = report.ToString();
				return 1;
			}

			try
			{
				string assetDirectory = Path.Combine(scratchDirectory, "Assets");
				Directory.CreateDirectory(assetDirectory);

				// (a) and (b): the project configuration the editor READS, with the paths
				// the assets use. The editor has no writer for it - the file belongs to
				// the project - so it is written here the way a person would.
				string projectPath = Path.Combine(scratchDirectory, "Config.yaml");
				File.WriteAllText(projectPath,
					"project:\n" +
					"  name: SelfTestProject\n" +
					"  defaultScene: Scenes/Demo.assets\n" +
					"paths:\n" +
					"  assetDirectory: Assets\n" +
					"build:\n" +
					"  targetPlatform: x64\n" +
					"  targetConfiguration: Debug\n" +
					"  compileShadersAtBuild: true\n" +
					"resources:\n" +
					"  saveFormat: Yaml\n");
				Check(ProjectFile.TryLoad(projectPath, out Project reloadedProject, out string _) &&
					reloadedProject.ProjectName == "SelfTestProject" &&
					reloadedProject.Resources.SaveFormat == "Yaml",
					"a project configuration is read back by the editor's own operation");

				// (c): two assets, each an .assets document and a .meta.
				Check(CreateAsset(assetDirectory, "Cube.assets", "Mesh", "11111111-1111-1111-1111-111111111111") &&
					CreateAsset(Path.Combine(assetDirectory, "Scenes"), "Demo.assets", "Scene", "22222222-2222-2222-2222-222222222222"),
					"two assets are created, each with an .assets document and a .meta");

				// (d): re-read the metadata and the document.
				string cubeMetadataPath = Path.Combine(assetDirectory, "Cube.assets.meta");
				Check(AssetMetaDataFile.TryLoad(cubeMetadataPath, out AssetMetaData cubeMetadata, out string _) &&
					cubeMetadata.AssetType == "Mesh" &&
					cubeMetadata.AssetGuid == "11111111-1111-1111-1111-111111111111",
					"an asset's .meta is read back with its type and GUID");

				Check(AssetDocumentFile.TryLoad(Path.Combine(assetDirectory, "Cube.assets"), out AssetDocument cubeDocument, out string _) &&
					cubeDocument.Kind == "Mesh" && cubeDocument.Version == AssetDocument.CurrentVersion,
					"an asset's .assets document is read back with its kind and version");

				// (e): list the assets the way the browser does.
				List<AssetEntry> entries = AssetDatabase.List(assetDirectory, out string _);

				AssetEntry? cubeEntry = null;
				foreach (AssetEntry entry in entries)
				{
					if (entry.FileName == "Cube.assets")
					{
						cubeEntry = entry;
					}
				}
				Check(cubeEntry != null && cubeEntry.HasMetadata && cubeEntry.AssetType == "Mesh" &&
					cubeEntry.AssetGuid == "11111111-1111-1111-1111-111111111111" &&
					cubeEntry.MetadataProblem.Length == 0,
					"the browser reports an asset's type and GUID from its .meta");

				Check(entries.Count == 2 && EntriesCarryFolder(entries, "Scenes"),
					"the browser finds both assets (not the .meta sidecars) and groups them by folder");

				// (e2): a project that predates the .meta rename still browses - the
				// legacy sidecar is READ when there is no canonical one.
				string legacyAssetPath = Path.Combine(assetDirectory, "Legacy.assets");
				string legacyMetadataPath = string.Empty;
				bool didWriteLegacy = AssetDocumentFile.Save(legacyAssetPath, new AssetDocument { Kind = "Unknown" }, out string _) &&
					AssetMetaDataFile.Save(legacyAssetPath + AssetMetaDataFile.LegacyFileExtension,
						new AssetMetaData { AssetGuid = "33333333-3333-3333-3333-333333333333", AssetType = "Unknown" },
						out string _);
				bool didFindLegacySidecar = AssetMetaDataFile.TryFindSidecar(legacyAssetPath, out legacyMetadataPath);
				Check(didWriteLegacy && didFindLegacySidecar &&
					legacyMetadataPath.EndsWith(AssetMetaDataFile.LegacyFileExtension, StringComparison.OrdinalIgnoreCase) &&
					AssetDatabase.List(assetDirectory, out string _).Count == 3,
					"a legacy .vmeta sidecar is read when there is no canonical .meta");
				if (didFindLegacySidecar && File.Exists(legacyMetadataPath))
				{
					File.Delete(legacyMetadataPath);
				}
				if (File.Exists(legacyAssetPath))
				{
					File.Delete(legacyAssetPath);
				}

				// (f): delete one asset, file and sidecar.
				string sceneAssetPath = Path.Combine(assetDirectory, "Scenes", "Demo.assets");
				bool didDelete = File.Exists(sceneAssetPath) &&
					File.Exists(sceneAssetPath + AssetMetaDataFile.FileExtension) &&
					DeleteAsset(sceneAssetPath) &&
					!File.Exists(sceneAssetPath) &&
					!File.Exists(sceneAssetPath + AssetMetaDataFile.FileExtension);
				Check(didDelete, "an asset and its .meta sidecar are deleted together");

				Check(AssetDatabase.List(assetDirectory, out string _).Count == 1,
					"the listing holds one asset after the deletion");
			}
			finally
			{
				EditorApplication.TemporaryDirectory.Delete(scratchDirectory);
			}

			report.Append("SUMMARY: ").Append(checkCount - failedCheckCount).Append(" of ").Append(checkCount).Append(" check(s) passed\n");
			reportText = report.ToString();
			return failedCheckCount;
		}

		/// <summary>Writes an asset the way the editor's Create operation does.</summary>
		private static bool CreateAsset(string directory, string fileName, string assetType, string guid)
		{
			string assetPath = Path.Combine(directory, fileName);
			if (!AssetDocumentFile.Save(assetPath, new AssetDocument { Kind = assetType }, out string _))
			{
				return false;
			}

			AssetMetaData metadata = new AssetMetaData { AssetGuid = guid, AssetType = assetType, ImporterType = "EditorCreated" };
			return AssetMetaDataFile.Save(assetPath + AssetMetaDataFile.FileExtension, metadata, out string _);
		}

		/// <summary>Deletes an asset the way the editor's Delete operation does.</summary>
		private static bool DeleteAsset(string assetFilePath)
		{
			try
			{
				File.Delete(assetFilePath);
				string metadataPath = assetFilePath + AssetMetaDataFile.FileExtension;
				if (File.Exists(metadataPath))
				{
					File.Delete(metadataPath);
				}
				return true;
			}
			catch (Exception exception)
			{
				Debug.LogError("EditorSelfTest: cannot delete '" + assetFilePath + "': " + exception.Message);
				return false;
			}
		}

		private static bool EntriesCarryFolder(List<AssetEntry> entries, string folder)
		{
			foreach (AssetEntry entry in entries)
			{
				if (entry.Folder == folder)
				{
					return true;
				}
			}
			return false;
		}
	}
}