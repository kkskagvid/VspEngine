using System;
using System.Collections.Generic;
using System.IO;

namespace VspEngine.Assets
{
	/// <summary>
	/// ONE ASSET THE BROWSER FOUND: the file, where it sits under the asset
	/// directory, what type it is and - when it has one - the GUID of its .uassets package.
	///
	/// <see cref="MetadataProblem"/> is the point: an asset whose .uassets is missing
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

		/// <summary>Whether a .uassets package was found and read.</summary>
		public bool HasMetadata { get; set; }

		/// <summary>The type the metadata names, or one derived from the extension.</summary>
		public string AssetType { get; set; } = "Unknown";

		/// <summary>The asset's GUID when its metadata carries one.</summary>
		public string AssetGuid { get; set; } = string.Empty;

		/// <summary>Why the metadata could not be used; empty when there is none.</summary>
		public string MetadataProblem { get; set; } = string.Empty;

		public string MetadataPath => AssetMetaDataFile.GetSidecarPath(FilePath);

		public override string ToString() =>
			HasMetadata ? FileName + " (" + AssetType + ")" : FileName + " (" + AssetType + ", no metadata)";
	}

	/// <summary>Lists source files together with metadata from their imported packages.</summary>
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
					AssetEntry entry = new AssetEntry
					{
						FilePath = filePath,
						RelativePath = relativePath.Replace('\\', '/'),
						FileName = Path.GetFileName(filePath),
						Folder = DescribeFolder(Path.GetDirectoryName(relativePath)),
					};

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
		private static string TypeFromExtension(string extension) => extension.ToLowerInvariant() switch
		{
			".assets" => "Assets",
			".yaml" or ".yml" => "Configuration",
			".json" => "Json",
			".png" or ".jpg" or ".jpeg" or ".bmp" or ".tga" or ".dds" or ".hdr" or ".psd" => "Texture",
			".vsf" or ".hlsl" or ".hlsli" or ".fx" => "Shader",
			".sceneasset" => "Scene",
			".wav" or ".mp3" or ".ogg" or ".flac" => "Audio",
			".mp4" or ".mov" or ".webm" or ".avi" => "Video",
			".txt" => "Text",
			".cs" => "Script",
			".obj" or ".fbx" or ".gltf" or ".glb" or ".dae" or ".blend" => "Mesh",
			_ => extension.Length > 1 ? extension.Substring(1) : "Unknown"
		};
	}
}
