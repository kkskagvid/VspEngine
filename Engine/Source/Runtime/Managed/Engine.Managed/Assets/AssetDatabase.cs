using System;
using System.Collections.Generic;
using System.IO;

namespace VspEngine.Assets
{
	/// <summary>
	/// ONE ASSET THE BROWSER FOUND: the file, where it sits under the asset
	/// directory, what type it is and - when it has one - the GUID of its .meta.
	///
	/// <see cref="MetadataProblem"/> is the point: an asset whose .meta is missing
	/// or malformed is still LISTED, with the reason, instead of taking the whole
	/// listing down. A browser that hid a broken asset would be lying about what
	/// the project holds.
	/// </summary>
	public sealed class AssetEntry
	{
		/// <summary>Absolute path of the asset file.</summary>
		public string FilePath { get; set; } = string.Empty;

		/// <summary>Path relative to the asset directory (the way a person reads it).</summary>
		public string RelativePath { get; set; } = string.Empty;

		/// <summary>Folder the asset sits in, relative to the asset directory ("." at the root).</summary>
		public string Folder { get; set; } = ".";

		/// <summary>File name without any directory.</summary>
		public string FileName { get; set; } = string.Empty;

		/// <summary>Whether a .meta sidecar (or a legacy .vmeta) was found and read.</summary>
		public bool HasMetadata { get; set; }

		/// <summary>The type the metadata names, or one derived from the extension.</summary>
		public string AssetType { get; set; } = "Unknown";

		/// <summary>The asset's GUID when its metadata carries one.</summary>
		public string AssetGuid { get; set; } = string.Empty;

		/// <summary>Why the metadata could not be used; empty when there is none.</summary>
		public string MetadataProblem { get; set; } = string.Empty;

		/// <summary>
		/// Where the CANONICAL metadata sidecar lives (whether or not it exists);
		/// a project written before the rename may still carry a legacy one, which
		/// <see cref="AssetMetaDataFile.GetSidecarPath"/> finds.
		/// </summary>
		public string MetadataPath => Path.ChangeExtension(FilePath, AssetMetaDataFile.FileExtension);

		public override string ToString() =>
			HasMetadata ? FileName + " (" + AssetType + ")" : FileName + " (" + AssetType + ", no metadata)";
	}

	/// <summary>
	/// THE PROJECT'S ASSETS, AS A LIST.
	///
	/// It walks the asset directory the project configuration names, treats every file that is
	/// not itself a sidecar as an asset, and reads each asset's .meta SIDECAR
	/// (&lt;file&gt;.meta, falling back to the legacy &lt;file&gt;.vmeta) when there
	/// is one. A missing sidecar is reported as "no metadata"; a malformed one is
	/// reported with its reason; neither stops the listing. The walk is done on
	/// demand rather than cached, so a file that was just created shows up without
	/// a refresh.
	///
	/// Nothing throws: a directory failure comes back as an empty list with the
	/// reason logged and returned.
	/// </summary>
	public static class AssetDatabase
	{
		/// <summary>Walks an asset directory and reads every asset's metadata sidecar.</summary>
		public static List<AssetEntry> List(string assetDirectory, out string errorText)
		{
			List<AssetEntry> entries = new List<AssetEntry>();
			errorText = string.Empty;

			if (string.IsNullOrEmpty(assetDirectory))
			{
				errorText = "the project does not name an asset directory";
				Debug.LogWarning("AssetDatabase: " + errorText + ".");
				return entries;
			}

			try
			{
				if (!Directory.Exists(assetDirectory))
				{
					errorText = "the asset directory '" + assetDirectory + "' does not exist";
					Debug.LogWarning("AssetDatabase: " + errorText + ".");
					return entries;
				}

				string[] filePaths = Directory.GetFiles(assetDirectory, "*", SearchOption.AllDirectories);
				Array.Sort(filePaths, StringComparer.OrdinalIgnoreCase);

				foreach (string filePath in filePaths)
				{
					string relativePath = Path.GetRelativePath(assetDirectory, filePath);
					string extension = Path.GetExtension(filePath);
					if (string.Equals(extension, AssetMetaDataFile.FileExtension, StringComparison.OrdinalIgnoreCase))
					{
						continue;
					}
					if (string.Equals(extension, AssetMetaDataFile.FileExtension, StringComparison.OrdinalIgnoreCase) ||
						string.Equals(extension, AssetMetaDataFile.LegacyFileExtension, StringComparison.OrdinalIgnoreCase))
					{
						// A sidecar is metadata about an asset, not an asset - under
						// either name, or a project that predates the rename would list
						// its metadata as content.
						continue;
					}

					AssetEntry entry = new AssetEntry
					{
						FilePath = filePath,
						RelativePath = relativePath.Replace('\\', '/'),
						FileName = Path.GetFileName(filePath),
						Folder = DescribeFolder(Path.GetDirectoryName(relativePath)),
					};

					// The canonical .meta wins; a legacy .vmeta is read when there is
					// no canonical one, so an unmigrated project still browses.
					string metadataPath = AssetMetaDataFile.GetSidecarPath(filePath);
					if (File.Exists(metadataPath))
					{
						if (AssetMetaDataFile.TryLoad(metadataPath, out AssetMetaData metadata, out string metadataError))
						{
							entry.HasMetadata = true;
							entry.AssetType = metadata.AssetType;
							entry.AssetGuid = metadata.AssetGuid;
						}
						else
						{
							// The reason was already logged where it was found; the
							// listing carries it too so the browser can show it.
							entry.MetadataProblem = metadataError;
							entry.AssetType = TypeFromExtension(extension);
						}
					}
					else
					{
						entry.AssetType = TypeFromExtension(extension);
					}

					entries.Add(entry);
				}

				// The KINDS are reported with the count: what a Project panel can show is
				// the point of listing a directory, and a count alone cannot say whether a
				// library holds a model, a texture, a sound or a script.
				Debug.Log("AssetDatabase: the asset directory '" + assetDirectory + "' holds " + entries.Count
					+ " asset(s) (" + CountWithMetadata(entries) + " with metadata): " + DescribeKinds(entries) + ".");
				return entries;
			}
			catch (Exception exception)
			{
				errorText = "cannot list the asset directory '" + assetDirectory + "': " + exception.Message;
				Debug.LogError("AssetDatabase: " + errorText + ".");
				return entries;
			}
		}

		/// <summary>
		/// The kinds a library holds, as one line ("Audio 1, Mesh 1, Scene 1, ..."), in
		/// alphabetical order so the same library always reads the same way.
		/// </summary>
		private static string DescribeKinds(List<AssetEntry> entries)
		{
			Dictionary<string, int> countByKind = new Dictionary<string, int>(StringComparer.Ordinal);
			foreach (AssetEntry entry in entries)
			{
				string kind = string.IsNullOrEmpty(entry.AssetType) ? "Unknown" : entry.AssetType;
				countByKind[kind] = countByKind.TryGetValue(kind, out int count) ? count + 1 : 1;
			}

			List<string> kinds = new List<string>(countByKind.Keys);
			kinds.Sort(StringComparer.Ordinal);

			string summary = string.Empty;
			foreach (string kind in kinds)
			{
				summary += (summary.Length == 0 ? string.Empty : ", ") + kind + " " + countByKind[kind];
			}

			return summary.Length == 0 ? "no asset" : summary;
		}

		private static int CountWithMetadata(List<AssetEntry> entries)
		{
			int count = 0;
			foreach (AssetEntry entry in entries)
			{
				if (entry.HasMetadata)
				{
					++count;
				}
			}
			return count;
		}

		private static string DescribeFolder(string? folder)
		{
			if (string.IsNullOrEmpty(folder))
			{
				return ".";
			}
			return folder.Replace('\\', '/');
		}

		/// <summary>The type an asset without metadata is treated as, from its extension.</summary>
		private static string TypeFromExtension(string extension)
		{
			if (string.Equals(extension, ".uassets", StringComparison.OrdinalIgnoreCase))
			{
				return "UAssets";
			}
			if (string.Equals(extension, AssetDocumentFile.FileExtension, StringComparison.OrdinalIgnoreCase))
			{
				return "Assets";
			}
			// The project's authored configuration is YAML now; a configuration document is
			// an asset of the "Configuration" kind, not a bare "yaml" extension. The JSON
			// kind stays for documents that are genuinely data in the JSON format.
			if (string.Equals(extension, ".yaml", StringComparison.OrdinalIgnoreCase) ||
				string.Equals(extension, ".yml", StringComparison.OrdinalIgnoreCase))
			{
				return "Configuration";
			}
			if (string.Equals(extension, ".json", StringComparison.OrdinalIgnoreCase))
			{
				return "Json";
			}
			if (string.Equals(extension, ".png", StringComparison.OrdinalIgnoreCase) ||
				string.Equals(extension, ".jpg", StringComparison.OrdinalIgnoreCase) ||
				string.Equals(extension, ".dds", StringComparison.OrdinalIgnoreCase))
			{
				return "Texture";
			}
			if (string.Equals(extension, ".vsf", StringComparison.OrdinalIgnoreCase) ||
				string.Equals(extension, ".hlsl", StringComparison.OrdinalIgnoreCase))
			{
				return "Shader";
			}
			if (string.Equals(extension, SceneAssetCodec.FileExtension, StringComparison.OrdinalIgnoreCase))
			{
				// A scene may be named .sceneasset (what a person calls a scene) or
				// .assets (the container it is written as); both ARE scenes.
				return "Scene";
			}
			if (string.Equals(extension, ".wav", StringComparison.OrdinalIgnoreCase) ||
				string.Equals(extension, ".mp3", StringComparison.OrdinalIgnoreCase) ||
				string.Equals(extension, ".ogg", StringComparison.OrdinalIgnoreCase))
			{
				return "Audio";
			}
			if (string.Equals(extension, ".cs", StringComparison.OrdinalIgnoreCase))
			{
				return "Script";
			}
			if (string.Equals(extension, ".obj", StringComparison.OrdinalIgnoreCase) ||
				string.Equals(extension, ".fbx", StringComparison.OrdinalIgnoreCase) ||
				string.Equals(extension, ".gltf", StringComparison.OrdinalIgnoreCase) ||
				string.Equals(extension, ".glb", StringComparison.OrdinalIgnoreCase))
			{
				return "Model";
			}
			return extension.Length > 1 ? extension.Substring(1) : "Unknown";
		}
	}
}
