using System;
using System.IO;

using VspEditor.Serialization;

using VspEngine;

namespace VspEditor.Assets
{
	/// <summary>
	/// READS AND WRITES the .vmeta file: a small YAML document that carries one
	/// asset's <see cref="AssetMetaData"/>.
	///
	/// The shape is
	///
	///     guid: 6f9619ff-8b86-d011-b42d-00cf4fc964ff
	///     type: Mesh
	///     importer:
	///       name: DefaultMeshImporter
	///       settings:
	///         scale: 1.0
	///     references:
	///       - 3f2504e0-4f89-11d3-9a0c-0305e82c3301
	///
	/// A member that is missing or of the wrong shape KEEPS its default and is
	/// counted, then reported in one summary warning; only a document the YAML
	/// reader cannot parse at all - which it reports with the LINE NUMBER - is
	/// refused. So a hand-edited file degrades into defaults with a log line
	/// rather than disappearing.
	///
	/// Nothing throws: file failures are caught where they happen and reported.
	/// </summary>
	public static class AssetMetaDataFile
	{
		/// <summary>Extension every asset metadata file carries.</summary>
		public const string FileExtension = ".vmeta";

		public static bool TryLoad(string filePath, out AssetMetaData meta, out string errorText)
		{
			meta = new AssetMetaData();
			errorText = string.Empty;

			if (string.IsNullOrEmpty(filePath))
			{
				errorText = "no asset metadata path was given";
				Debug.LogError("AssetMetaDataFile: " + errorText + ".");
				return false;
			}

			string yaml;
			try
			{
				if (!File.Exists(filePath))
				{
					errorText = "the asset metadata '" + filePath + "' does not exist";
					Debug.LogError("AssetMetaDataFile: " + errorText + ".");
					return false;
				}
				yaml = File.ReadAllText(filePath);
			}
			catch (Exception exception)
			{
				errorText = "cannot read the asset metadata '" + filePath + "': " + exception.Message;
				Debug.LogError("AssetMetaDataFile: " + errorText + ".");
				return false;
			}

			return TryParse(yaml, filePath, out meta, out errorText);
		}

		/// <summary>Parses a .vmeta document that is already in hand.</summary>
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

			YamlValue? importer = root.GetMember("importer");
			if (importer != null && importer.IsMapping)
			{
				YamlValue? importerName = importer.GetMember("name");
				if (importerName != null && importerName.IsScalar)
				{
					meta.ImporterName = importerName.GetString();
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
			YamlValue importer = YamlValue.NewMapping();
			importer.Set("name", YamlValue.NewString(meta.ImporterName ?? string.Empty));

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
			root.Set("guid", YamlValue.NewString(meta.AssetGuid ?? string.Empty));
			root.Set("type", YamlValue.NewString(meta.AssetType ?? string.Empty));
			root.Set("importer", importer);
			root.Set("references", references);
			return YamlWriter.ToYaml(root);
		}

		/// <summary>Writes metadata to a file (creating its directory when needed).</summary>
		public static bool Save(string filePath, AssetMetaData meta, out string errorText)
		{
			errorText = string.Empty;
			if (string.IsNullOrEmpty(filePath))
			{
				errorText = "no asset metadata path was given";
				Debug.LogError("AssetMetaDataFile: " + errorText + ".");
				return false;
			}
			if (meta == null)
			{
				errorText = "there is no asset metadata to write";
				Debug.LogError("AssetMetaDataFile: " + errorText + ".");
				return false;
			}

			try
			{
				string? directory = Path.GetDirectoryName(filePath);
				if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
				{
					Directory.CreateDirectory(directory);
				}

				File.WriteAllText(filePath, ToYaml(meta));
				return true;
			}
			catch (Exception exception)
			{
				errorText = "cannot write the asset metadata '" + filePath + "': " + exception.Message;
				Debug.LogError("AssetMetaDataFile: " + errorText + ".");
				return false;
			}
		}

		private static string DescribeSource(string sourceName) =>
			string.IsNullOrEmpty(sourceName) ? string.Empty : " '" + sourceName + "'";
	}
}
