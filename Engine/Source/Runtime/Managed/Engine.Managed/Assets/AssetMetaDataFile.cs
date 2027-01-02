using System;
using System.IO;

using VspEngine.Serialization;

namespace VspEngine.Assets
{
	/// <summary>Import settings embedded in the asset table.</summary>
	public static class AssetMetaDataFile
	{
		/// <summary>Extension every asset metadata file carries (the engine-internal name).</summary>
		public const string FileExtension = ".uassets";

		/// <summary>Top-level member that states the shape of the document.</summary>
		public const string FileFormatVersionMember = "fileFormatVersion";

		/// <summary>Top-level member that holds the importer and its settings.</summary>
		public const string ImporterMember = "Importer";

		/// <summary>Standalone packages carry their own metadata.</summary>
		public static string GetSidecarPath(string assetFilePath) =>
			string.IsNullOrEmpty(assetFilePath) ? string.Empty :
			assetFilePath.EndsWith(FileExtension, StringComparison.OrdinalIgnoreCase) ? assetFilePath : assetFilePath + FileExtension;

		public static bool TryFindSidecar(string assetFilePath, out string metadataFilePath)
		{
			metadataFilePath = GetSidecarPath(assetFilePath);
			return metadataFilePath.Length > 0 && File.Exists(metadataFilePath);
		}

		/// <summary>Assign an identity without decoding the source or replacing a concurrent import.</summary>
		internal static void CreateReference(string source, string type)
		{
			var meta = AssetMetaData.CreateDefault(type);
			meta.ImporterType = "EditorReference";
			var reference = UAsset.Create(Guid.Parse(meta.AssetGuid), ResourceType.Reference, ToYaml(meta),
				UAsset.ReferenceDescriptor(type), [], meta.References);
			string path = GetSidecarPath(source);
			try { UAssets.WriteAtomic(path, UAssets.Encode(reference), overwrite: false); }
			catch (IOException) when (File.Exists(path)) { } // Another writer won. Read its ID.
		}

		public static bool TryLoad(string filePath, out AssetMetaData meta, out string errorText) =>
			TryLoad(filePath, out meta, out _, out errorText);

		internal static bool TryLoad(string filePath, out AssetMetaData meta, out ResourceType type, out string errorText)
		{
			type = default;
			meta = new AssetMetaData();
			errorText = string.Empty;

			if (string.IsNullOrEmpty(filePath) || !filePath.EndsWith(FileExtension, StringComparison.OrdinalIgnoreCase))
			{
				errorText = "expected a .uassets path";
				Debug.LogError("AssetMetaDataFile: " + errorText + ".");
				return false;
			}

			try
			{
				if (!File.Exists(filePath))
				{
					errorText = "the asset metadata '" + filePath + "' does not exist";
					Debug.LogError("AssetMetaDataFile: " + errorText + ".");
					return false;
				}
				var asset = UAssets.Load(filePath);
				if (!TryParse(asset.Metadata, filePath, out meta, out errorText)) return false;
				if (Guid.Parse(meta.AssetGuid) != asset.AssetId) throw new InvalidDataException("Asset ID mismatch.");
				if (asset.Type == ResourceType.Reference && asset.ReadReference().AssetType != meta.AssetType)
					throw new InvalidDataException("Reference type mismatch.");
				type = asset.Type;
				return true;
			}
			catch (Exception exception)
			{
				errorText = "cannot read the asset metadata '" + filePath + "': " + exception.Message;
				Debug.LogError("AssetMetaDataFile: " + errorText + ".");
				return false;
			}

		}

		/// <summary>Parses the YAML metadata of an asset table entry.</summary>
		public static bool TryParse(string yaml, out AssetMetaData meta, out string errorText) =>
			TryParse(yaml, string.Empty, out meta, out errorText);

		private static bool TryParse(string yaml, string sourceName, out AssetMetaData meta, out string errorText)
		{
			meta = new AssetMetaData();
			errorText = string.Empty;

			if (!YamlReader.TryParse(yaml, out YamlValue root, out string yamlError))
			{
				errorText = "the asset metadata" + DescribeSource(sourceName) + " is not valid YAML: " + yamlError;
				Debug.LogError("AssetMetaDataFile: " + errorText + ".");
				return false;
			}

			if (!root.IsMapping)
			{
				errorText = "the asset metadata" + DescribeSource(sourceName) + " is not a YAML mapping";
				Debug.LogError("AssetMetaDataFile: " + errorText + ".");
				return false;
			}

			int mismatchedMemberCount = 0;

			// ---- the shape of the document ----
			YamlValue? fileFormatVersion = root.GetMember(FileFormatVersionMember);
			if (fileFormatVersion != null && fileFormatVersion.IsScalar &&
				int.TryParse(fileFormatVersion.GetString(), out int parsedFileFormatVersion))
			{
				meta.FileFormatVersion = parsedFileFormatVersion;
			}
			else
			{
				++mismatchedMemberCount;
			}

			// ---- the asset's identity ----
			YamlValue? guid = root.GetMember("guid");
			if (guid != null && guid.IsScalar)
			{
				meta.AssetGuid = guid.GetString();
			}
			else
			{
				++mismatchedMemberCount;
			}

			YamlValue? type = root.GetMember("type");
			if (type != null && type.IsScalar)
			{
				meta.AssetType = type.GetString();
			}
			else
			{
				++mismatchedMemberCount;
			}

			// ---- the IMPORTER: its type, its own settings version, its settings ----
			YamlValue? importer = root.GetMember(ImporterMember);
			if (importer != null && importer.IsMapping)
			{
				YamlValue? importerType = importer.GetMember("type");
				if (importerType != null && importerType.IsScalar)
				{
					meta.ImporterType = importerType.GetString();
				}
				else
				{
					++mismatchedMemberCount;
				}

				YamlValue? importerSerializedVersion = importer.GetMember("serializedVersion");
				if (importerSerializedVersion != null && importerSerializedVersion.IsScalar &&
					int.TryParse(importerSerializedVersion.GetString(), out int parsedImporterVersion))
				{
					meta.ImporterSerializedVersion = parsedImporterVersion;
				}
				else
				{
					++mismatchedMemberCount;
				}

				YamlValue? settings = importer.GetMember("settings");
				if (settings != null && settings.IsMapping)
				{
					foreach (System.Collections.Generic.KeyValuePair<string, YamlValue> setting in settings.Members)
					{
						if (setting.Value.IsScalar)
						{
							meta.SetImportSetting(setting.Key, setting.Value.GetString());
						}
						else
						{
							++mismatchedMemberCount;
						}
					}
				}
				else
				{
					++mismatchedMemberCount;
				}
			}
			else
			{
				++mismatchedMemberCount;
			}

			YamlValue? references = root.GetMember("references");
			if (references != null && references.IsSequence)
			{
				for (int referenceIndex = 0; referenceIndex < references.ItemCount; ++referenceIndex)
				{
					YamlValue? reference = references.GetItem(referenceIndex);
					if (reference != null && reference.IsScalar && reference.GetString().Length > 0)
					{
						meta.References.Add(reference.GetString());
					}
					else
					{
						++mismatchedMemberCount;
					}
				}
			}
			else
			{
				++mismatchedMemberCount;
			}

			if (mismatchedMemberCount > 0)
			{
				Debug.LogWarning("AssetMetaDataFile: " + mismatchedMemberCount + " member(s) of the asset metadata"
					+ DescribeSource(sourceName) + " are missing or are not of the shape they should be; those keep their default.");
			}

			return true;
		}

		/// <summary>Renders metadata as the YAML document this class reads.</summary>
		public static string ToYaml(AssetMetaData meta)
		{
			// The importer's members are NESTED: the type of the importer, the
			// version of ITS settings shape and the settings themselves are one
			// block, so "which importer" and "which shape of its settings" travel
			// together and a reader can tell them from the asset's own type.
			YamlValue importer = YamlValue.NewMapping();
			importer.Set("type", YamlValue.NewString(meta.ImporterType ?? string.Empty));
			importer.Set("serializedVersion", YamlValue.NewString(
				meta.ImporterSerializedVersion.ToString(System.Globalization.CultureInfo.InvariantCulture)));

			YamlValue settings = YamlValue.NewMapping();
			foreach (System.Collections.Generic.KeyValuePair<string, string> setting in meta.ImportSettings)
			{
				settings.Set(setting.Key, YamlValue.NewString(setting.Value));
			}
			importer.Set("settings", settings);

			YamlValue references = YamlValue.NewSequence();
			foreach (string reference in meta.References)
			{
				references.Add(YamlValue.NewString(reference));
			}

			YamlValue root = YamlValue.NewMapping();
			root.Set(FileFormatVersionMember, YamlValue.NewString(
				meta.FileFormatVersion.ToString(System.Globalization.CultureInfo.InvariantCulture)));
			root.Set("guid", YamlValue.NewString(meta.AssetGuid ?? string.Empty));
			root.Set("type", YamlValue.NewString(meta.AssetType ?? string.Empty));
			root.Set(ImporterMember, importer);
			root.Set("references", references);
			return YamlWriter.ToYaml(root);
		}

		/// <summary>Writes metadata to a file (creating its directory when needed).</summary>
		public static bool Save(string filePath, AssetMetaData meta, out string errorText)
		{
			errorText = string.Empty;
			if (string.IsNullOrEmpty(filePath) || !filePath.EndsWith(FileExtension, StringComparison.OrdinalIgnoreCase))
			{
				errorText = "expected a .uassets path";
				Debug.LogError("AssetMetaDataFile: " + errorText + ".");
				return false;
			}
			if (meta == null)
			{
				errorText = "there is no asset metadata to write";
				Debug.LogError("AssetMetaDataFile: " + errorText + ".");
				return false;
			}

			return AssetCompiler.Import(filePath[..^FileExtension.Length], out errorText, "--metadata-stdin", ToYaml(meta));
		}

		private static string DescribeSource(string sourceName) =>
			string.IsNullOrEmpty(sourceName) ? string.Empty : " '" + sourceName + "'";
	}
}
