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
	/// THE OPERATIONS THAT MAKE THE PROJECT BROWSER AN EDITOR TOOL: list the
	/// project's assets, create one and delete one.
	///
	/// Every operation reports through a bool and an <c>errorText</c>, and each
	/// failure is LOGGED where it is detected. Nothing throws.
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

		/// <summary>
		/// Creates a new asset: an .assets document of the given type plus the
		/// .uassets package that gives it an identity.
		/// </summary>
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
			string safeFileName = string.IsNullOrEmpty(fileName) ? safeType + (safeType == "Text" ? ".txt" : AssetDocumentFile.FileExtension) : fileName;

			try
			{
				string assetPath = Path.Combine(assetDirectory, safeFileName);
				if (File.Exists(assetPath) || File.Exists(AssetMetaDataFile.GetSidecarPath(assetPath)))
				{
					errorText = "the asset '" + assetPath + "' already exists";
					Debug.LogError("Editor: " + errorText + ".");
					return false;
				}

				// A SCENE IS CREATED AS A SCENE DOCUMENT. A Scene asset goes through the
				// engine's scene codec, so the file the editor creates is already the
				// versioned document a save writes and a game reads - not a generic empty
				// container that only LOOKS like a scene by its kind.
				if (string.Equals(safeType, SceneAssetCodec.SceneDocumentKind, StringComparison.OrdinalIgnoreCase))
				{
					SceneAssetCodec sceneCodec = new SceneAssetCodec();
					if (!sceneCodec.TryWrite(new SceneRecord(), out string sceneDocumentText, out errorText))
					{
						Debug.LogError("Editor: the new scene asset could not be written: " + errorText + ".");
						return false;
					}
					File.WriteAllText(assetPath, sceneDocumentText);
				}
				else if (safeType == "Text")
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

				string metadataPath = assetFilePath + AssetMetaDataFile.FileExtension;
				if (File.Exists(metadataPath))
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
