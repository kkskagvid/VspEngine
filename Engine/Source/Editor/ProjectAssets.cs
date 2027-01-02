using System;
using System.Collections.Generic;
using System.IO;

using VspEngine;
using VspEngine.Assets;
using VspEngine.Rendering;

namespace VspEditor
{
	/// <summary>
	/// THE OPERATIONS THAT MAKE THE PROJECT BROWSER AN EDITOR TOOL: list the
	/// project's assets, create one and delete one.
	///
	/// THERE IS NO "SAVE PROJECT": the editor does not create or write the project
	/// file, so it has no operation that could generate one.
	/// </summary>
	public static class ProjectAssets
	{
		/// <summary>The absolute asset directory the project names, or empty.</summary>
		public static string AssetDirectoryPath => Project.Current.GetAssetDirectoryPath();

		/// <summary>Lists the project's assets, reading each one's metadata sidecar.</summary>
		public static List<AssetEntry> List(out string errorText) =>
			AssetDatabase.List(AssetDirectoryPath, out errorText);

		internal static string ScenePackagePath(string name)
		{
			string extension = Path.GetExtension(name);
			return SceneAssetCodec.IsSceneExtension(extension)
				? Path.ChangeExtension(name, SceneAssetCodec.FileExtension)
				: name + SceneAssetCodec.FileExtension;
		}

		internal static bool CreateScene(string path, SceneRecord record, out string errorText)
		{
			// An adjacent file without the suffix would claim this package as its sidecar.
			if (File.Exists(path[..^SceneAssetCodec.FileExtension.Length]))
			{
				errorText = "This name is reserved for another asset's metadata.";
				return false;
			}
			return SceneSerializer.CreateScenePackage(path, record, out errorText);
		}

		internal static void SaveMaterial(string path, MaterialAsset asset)
		{
			SceneSerializer.RefreshMaterialAsset(path, asset);
			try { AssetCompiler.SaveSource(path, asset.ToYaml(), create: false); }
			catch
			{
				SceneSerializer.RefreshMaterialAsset(path, MaterialAsset.Load(path));
				throw;
			}
		}

		internal const string PipelineKind = "Render Pipeline";

		internal static bool IsPipeline(AssetEntry entry) =>
			entry.Folder.Equals("Rendering", StringComparison.OrdinalIgnoreCase) &&
			entry.FileName.EndsWith(".yaml", StringComparison.OrdinalIgnoreCase);

		internal static bool IsMaterial(AssetEntry entry) =>
			entry.FileName.EndsWith(MaterialAsset.Extension, StringComparison.OrdinalIgnoreCase);

		/// <summary>Creates a standalone scene or a source asset with an imported package.</summary>
		public static bool Create(string assetType, string fileName, out string errorText)
		{
			errorText = string.Empty;
			string assetDirectory = AssetDirectoryPath;
			if (string.IsNullOrEmpty(assetDirectory))
			{
				errorText = "the project does not name an asset directory, so an asset cannot be created";
				Debug.LogError("Editor: " + errorText + ".");
				return false;
			}

			string safeType = string.IsNullOrEmpty(assetType) ? "Unknown" : assetType;
			if (safeType is "Mesh" or "Audio" or "Texture" or "Video")
			{
				errorText = "Import a source file with BuildTool to create a " + safeType + " asset.";
				return false;
			}
			string safeFileName = string.IsNullOrEmpty(fileName) ? safeType switch
			{
				"Material" => "Material.mat",
				PipelineKind => "Rendering/Pipeline.yaml",
				"Text" => "Text.txt",
				_ => safeType + AssetDocumentFile.FileExtension
			} : fileName;

			try
			{
				string assetPath = Path.Combine(assetDirectory, safeFileName);
				if (string.Equals(safeType, SceneAssetCodec.SceneDocumentKind, StringComparison.OrdinalIgnoreCase))
					return CreateScene(ScenePackagePath(assetPath), new SceneRecord(), out errorText);

				if (File.Exists(assetPath) || File.Exists(AssetMetaDataFile.GetSidecarPath(assetPath)))
				{
					errorText = "the asset '" + assetPath + "' already exists";
					Debug.LogError("Editor: " + errorText + ".");
					return false;
				}

				if (safeType is "Material" or PipelineKind)
				{
					if (safeType == "Material")
						assetPath = MaterialAsset.ResolvePath(assetDirectory, safeFileName);
					else
					{
						string expected = PipelineFiles.AssetPath(Path.GetFileNameWithoutExtension(assetPath));
						if (!Path.GetFullPath(assetPath).Equals(expected, StringComparison.OrdinalIgnoreCase))
							throw new InvalidDataException("Create pipeline assets in Rendering with a .yaml extension.");
					}
					string source = safeType == "Material" ? new MaterialAsset("Surface3D").ToYaml() : RenderPipelineAsset.Default.ToYaml();
					AssetCompiler.SaveSource(assetPath, source, create: true);
					return true;
				}

				if (safeType == "Text")
				{
					File.WriteAllText(assetPath, string.Empty);
				}
				else
				{
					AssetDocument document = new AssetDocument { Kind = safeType };
					if (!AssetDocumentFile.Save(assetPath, document, out errorText))
					{
						return false;
					}
				}

				AssetMetaData metadata = AssetMetaData.CreateDefault(safeType);
				metadata.ImporterType = "EditorCreated";
				if (!AssetMetaDataFile.Save(assetPath + AssetMetaDataFile.FileExtension, metadata, out errorText))
				{
					// Only this transaction's new source needs rolling back.
					File.Delete(assetPath);
					return false;
				}

				Debug.Log("Editor: created the asset '" + safeFileName + "' of type '" + safeType
					+ "' (guid " + metadata.AssetGuid + ").");
				return true;
			}
			catch (Exception exception)
			{
				errorText = "cannot create the asset '" + safeFileName + "': " + exception.Message;
				Debug.LogError("Editor: " + errorText + ".");
				return false;
			}
		}

		/// <summary>Deletes an asset and the metadata sidecar that belongs to it.</summary>
		public static bool Delete(string assetFilePath, out string errorText)
		{
			errorText = string.Empty;
			if (string.IsNullOrEmpty(assetFilePath))
			{
				errorText = "no asset path was given";
				Debug.LogError("Editor: " + errorText + ".");
				return false;
			}

			try
			{
				bool didDelete = false;
				if (File.Exists(assetFilePath))
				{
					File.Delete(assetFilePath);
					didDelete = true;
				}

				string metadataPath = AssetMetaDataFile.GetSidecarPath(assetFilePath);
				if (metadataPath != assetFilePath && File.Exists(metadataPath))
				{
					File.Delete(metadataPath);
					didDelete = true;
				}

				if (!didDelete)
				{
					errorText = "the asset '" + assetFilePath + "' does not exist";
					Debug.LogError("Editor: " + errorText + ".");
					return false;
				}

				Debug.Log("Editor: deleted the asset '" + assetFilePath + "'.");
				return true;
			}
			catch (Exception exception)
			{
				errorText = "cannot delete the asset '" + assetFilePath + "': " + exception.Message;
				Debug.LogError("Editor: " + errorText + ".");
				return false;
			}
		}
	}

}
