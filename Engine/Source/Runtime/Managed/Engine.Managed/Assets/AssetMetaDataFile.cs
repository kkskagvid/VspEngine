using System;
using System.IO;
using System.Buffers.Binary;
using System.Text;

using VspEngine.Serialization;

namespace VspEngine.Assets
{
	/// <summary>
	/// READS AND WRITES the .meta file: a small YAML document that carries one
	/// asset's <see cref="AssetMetaData"/>.
	///
	/// THE .meta SIDECAR IS THE ENGINE-INTERNAL METADATA FORMAT and this class is
	/// its one codec. An older build wrote the same document as &lt;file&gt;.vmeta;
	/// that name is still READ - a project that predates the rename keeps its
	/// identities - but the canonical name is what is written, so the two
	/// extensions never drift into two formats.
	///
	/// The shape is
	///
	///     fileFormatVersion: 2
	///     guid: 6f9619ff-8b86-d011-b42d-00cf4fc964ff
	///     type: Mesh
	///     Importer:
	///       type: DefaultMeshImporter
	///       serializedVersion: 2
	///       settings:
	///         scale: 1.0
	///     references:
	///       - 3f2504e0-4f89-11d3-9a0c-0305e82c3301
	///
	/// so the document states WHICH SHAPE it is (fileFormatVersion), the asset's
	/// identity (guid) and the importer that produced its runtime form together
	/// with THAT importer's own settings shape (Importer.type and
	/// Importer.serializedVersion). The importer's members are nested rather than
	/// flattened because they belong to one thing - the importer - and a reader
	/// can therefore tell "there is no importer" from "the importer states
	/// nothing".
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
		/// <summary>Extension every asset metadata file carries (the engine-internal name).</summary>
		public const string FileExtension = ".uassets";

		/// <summary>
		/// The extension an OLDER build wrote. It is still READ - an asset that has
		/// one keeps its identity - but never written, so an asset has one sidecar.
		/// </summary>
		public const string LegacyFileExtension = ".vmeta";

		/// <summary>Top-level member that states the shape of the document.</summary>
		public const string FileFormatVersionMember = "fileFormatVersion";

		/// <summary>Top-level member that holds the importer and its settings.</summary>
		public const string ImporterMember = "Importer";

		/// <summary>
		/// The sidecar that belongs to an asset: its canonical &lt;file&gt;.meta when
		/// that exists, otherwise the legacy &lt;file&gt;.vmeta. When neither exists
		/// the CANONICAL path is returned, so a caller about to WRITE a sidecar
		/// writes the canonical name and a caller about to READ one has the path it
		/// should look at.
		/// </summary>
		public static string GetSidecarPath(string assetFilePath)
		{
			if (string.IsNullOrEmpty(assetFilePath))
			{
				return string.Empty;
			}

			string canonicalPath = Path.ChangeExtension(assetFilePath, FileExtension);
			if (File.Exists(canonicalPath))
			{
				return canonicalPath;
			}

			string legacyPath = assetFilePath + LegacyFileExtension;
			return File.Exists(legacyPath) ? legacyPath : canonicalPath;
		}

		/// <summary>
		/// Whether an asset has a readable sidecar, and where it is: the canonical
		/// name wins, the legacy name is the fallback.
		/// </summary>
		public static bool TryFindSidecar(string assetFilePath, out string metadataFilePath)
		{
			metadataFilePath = GetSidecarPath(assetFilePath);
			return metadataFilePath.Length > 0 && File.Exists(metadataFilePath);
		}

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
				byte[] bytes = File.ReadAllBytes(filePath);
				if (bytes.Length >= 32 && Encoding.ASCII.GetString(bytes, 0, 7) == "UASSETS")
				{
					uint headerSize = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(20, 4));
					ulong metadataSize = BinaryPrimitives.ReadUInt64LittleEndian(bytes.AsSpan(24, 8));
					if (headerSize != 32 || metadataSize > (ulong)(bytes.Length - headerSize))
					{
						errorText = "the asset metadata UAssets container is truncated";
						return false;
					}
					yaml = Encoding.UTF8.GetString(bytes, (int)headerSize, checked((int)metadataSize));
				}
				else
				{
					yaml = Encoding.UTF8.GetString(bytes);
				}
			}
			catch (Exception exception)
			{
				errorText = "cannot read the asset metadata '" + filePath + "': " + exception.Message;
				Debug.LogError("AssetMetaDataFile: " + errorText + ".");
				return false;
			}

			return TryParse(yaml, filePath, out meta, out errorText);
		}

		/// <summary>Parses a .meta document that is already in hand.</summary>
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

				byte[] payload = Encoding.UTF8.GetBytes(ToYaml(meta));
				byte[] bytes = new byte[32 + payload.Length];
				Encoding.ASCII.GetBytes("UASSETS\0").CopyTo(bytes, 0);
				Encoding.ASCII.GetBytes("1.00.00\0").CopyTo(bytes, 8);
				BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(16, 4), 6);
				BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(20, 4), 32);
				BinaryPrimitives.WriteUInt64LittleEndian(bytes.AsSpan(24, 8), (ulong)payload.Length);
				payload.CopyTo(bytes, 32);
				File.WriteAllBytes(filePath, bytes);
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
