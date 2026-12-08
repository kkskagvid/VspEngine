using System;
using System.Collections.Generic;
using System.IO;

namespace VspEngine.BuildTool
{
	/// <summary>
	/// THE ENGINE-INTERNAL METADATA SIDECAR (&lt;file&gt;.meta), as a document this
	/// library can read and write.
	///
	/// THE SCHEMA IS THE ENGINE'S, NOT THIS TOOL'S: fileFormatVersion, guid, type,
	/// Importer { type, serializedVersion, settings } and references - the same
	/// YAML document Engine.Managed's AssetMetaDataFile reads and writes. Two
	/// writers of one sidecar would be a broken format, so this class states the
	/// SAME member names and the same shapes (the version numbers are mirrored
	/// here because a standalone library cannot reference the engine, and a
	/// comment on each says where it comes from).
	///
	/// WHY THE GUID IS THE WHOLE POINT: it is the asset's identity. A reference
	/// somewhere else in the project is this GUID, so it must be generated ONCE
	/// and then never touched - a reimport that minted a new GUID would silently
	/// detach every reference to the asset. <see cref="TryLoad"/> therefore exists
	/// as much to PRESERVE an existing GUID as to read the settings.
	///
	/// Writes are atomic (a temporary file in the same directory and a move), so
	/// an interrupted import cannot leave a half-written sidecar that a later run
	/// would read as a broken document.
	/// </summary>
	internal sealed class MetaDocument
	{
		/// <summary>The sidecar extension every asset carries (the engine's canonical one).</summary>
		public const string FileExtension = ".meta";

		/// <summary>The sidecar extension an older build wrote; still read, never written.</summary>
		public const string LegacyFileExtension = ".vmeta";

		/// <summary>Document shape this build writes; mirrors the engine's AssetMetaData.CurrentFileFormatVersion.</summary>
		public const int CurrentFileFormatVersion = 2;

		/// <summary>Importer-settings shape this build writes; mirrors the engine's CurrentImporterSerializedVersion.</summary>
		public const int CurrentImporterSerializedVersion = 2;

		/// <summary>Shape of the document (fileFormatVersion).</summary>
		public int FileFormatVersion { get; set; } = CurrentFileFormatVersion;

		/// <summary>Stable identity of the asset (guid).</summary>
		public string AssetGuid { get; set; } = string.Empty;

		/// <summary>The asset's own type ("Texture", "Model", ...).</summary>
		public string AssetType { get; set; } = "Unknown";

		/// <summary>The importer's type (the Importer.type member).</summary>
		public string ImporterType { get; set; } = string.Empty;

		/// <summary>The version of the importer's own settings shape (Importer.serializedVersion).</summary>
		public int ImporterSerializedVersion { get; set; } = CurrentImporterSerializedVersion;

		/// <summary>The importer's settings, in written order.</summary>
		public List<KeyValuePair<string, string>> ImportSettings { get; } = new List<KeyValuePair<string, string>>();

		/// <summary>GUIDs of the assets this one references.</summary>
		public List<string> References { get; } = new List<string>();

		/// <summary>Whether the document carries an identity at all.</summary>
		public bool HasIdentity => Guid.TryParse(AssetGuid, out _);

		/// <summary>Fresh metadata for a file: a new identity and the importer's defaults.</summary>
		public static MetaDocument CreateFor(string filePath)
		{
			ImporterProfile profile = ImporterCatalog.ForFile(filePath);
			MetaDocument document = new MetaDocument
			{
				FileFormatVersion = CurrentFileFormatVersion,
				AssetGuid = Guid.NewGuid().ToString("D"),
				AssetType = profile.AssetType,
				ImporterType = profile.ImporterType,
				ImporterSerializedVersion = profile.SerializedVersion,
			};

			foreach (KeyValuePair<string, string> setting in profile.Settings)
			{
				document.ImportSettings.Add(setting);
			}
			return document;
		}

		/// <summary>
		/// Reads a sidecar. Returns false only when the file cannot be read or is not
		/// a YAML mapping: a member that is missing or mistyped keeps its default,
		/// exactly like the engine's reader, so a hand-edited file degrades instead
		/// of being lost.
		/// </summary>
		public static bool TryLoad(string filePath, out MetaDocument document, out string errorText)
		{
			document = new MetaDocument();
			errorText = string.Empty;

			string text;
			try
			{
				if (!File.Exists(filePath))
				{
					errorText = "the metadata '" + filePath + "' does not exist";
					return false;
				}
				text = File.ReadAllText(filePath);
			}
			catch (Exception exception)
			{
				errorText = "cannot read the metadata '" + filePath + "': " + exception.Message;
				return false;
			}

			if (!YamlSubset.TryParse(text, out YamlNode root, out string yamlError))
			{
				errorText = "the metadata '" + filePath + "' is not valid YAML: " + yamlError;
				return false;
			}

			if (root.Kind != YamlKind.Mapping)
			{
				errorText = "the metadata '" + filePath + "' is not a YAML mapping";
				return false;
			}

			if (root.GetMember("fileFormatVersion") is YamlNode fileFormatVersion &&
				int.TryParse(fileFormatVersion.Scalar, out int parsedFileFormatVersion))
			{
				document.FileFormatVersion = parsedFileFormatVersion;
			}

			if (root.GetMember("guid") is YamlNode guid)
			{
				document.AssetGuid = guid.Scalar;
			}

			if (root.GetMember("type") is YamlNode assetType)
			{
				document.AssetType = assetType.Scalar;
			}

			if (root.GetMember("Importer") is YamlNode importer && importer.Kind == YamlKind.Mapping)
			{
				if (importer.GetMember("type") is YamlNode importerType)
				{
					document.ImporterType = importerType.Scalar;
				}

				if (importer.GetMember("serializedVersion") is YamlNode importerVersion &&
					int.TryParse(importerVersion.Scalar, out int parsedImporterVersion))
				{
					document.ImporterSerializedVersion = parsedImporterVersion;
				}

				if (importer.GetMember("settings") is YamlNode settings && settings.Kind == YamlKind.Mapping)
				{
					foreach (KeyValuePair<string, YamlNode> setting in settings.Members)
					{
						if (setting.Value.Kind == YamlKind.Scalar)
						{
							document.ImportSettings.Add(new KeyValuePair<string, string>(setting.Key, setting.Value.Scalar));
						}
					}
				}
			}

			if (root.GetMember("references") is YamlNode references && references.Kind == YamlKind.Sequence)
			{
				foreach (YamlNode reference in references.Items)
				{
					if (reference.Kind == YamlKind.Scalar && reference.Scalar.Length > 0)
					{
						document.References.Add(reference.Scalar);
					}
				}
			}

			return true;
		}

		/// <summary>Fills in what a document must state before it is written.</summary>
		public void EnsureComplete(string filePath)
		{
			ImporterProfile profile = ImporterCatalog.ForFile(filePath);
			if (!Guid.TryParse(AssetGuid, out _))
			{
				AssetGuid = Guid.NewGuid().ToString("D");
			}
			if (FileFormatVersion <= 0)
			{
				FileFormatVersion = CurrentFileFormatVersion;
			}
			if (string.IsNullOrEmpty(AssetType))
			{
				AssetType = profile.AssetType;
			}
			if (string.IsNullOrEmpty(ImporterType))
			{
				ImporterType = profile.ImporterType;
			}
			if (ImporterSerializedVersion <= 0)
			{
				ImporterSerializedVersion = CurrentImporterSerializedVersion;
			}
			if (ImportSettings.Count == 0 && profile.Settings.Count > 0)
			{
				foreach (KeyValuePair<string, string> setting in profile.Settings)
				{
					ImportSettings.Add(setting);
				}
			}
		}

		/// <summary>Renders the document the engine's metadata reader expects.</summary>
		public string ToYaml()
		{
			YamlNode importer = YamlNode.NewMapping();
			importer.Set("type", YamlNode.NewScalar(ImporterType));
			importer.Set("serializedVersion", YamlNode.NewScalar(ImporterSerializedVersion.ToString(System.Globalization.CultureInfo.InvariantCulture)));

			YamlNode settings = YamlNode.NewMapping();
			foreach (KeyValuePair<string, string> setting in ImportSettings)
			{
				settings.Set(setting.Key, YamlNode.NewScalar(setting.Value));
			}
			importer.Set("settings", settings);

			YamlNode references = YamlNode.NewSequence();
			foreach (string reference in References)
			{
				references.Add(YamlNode.NewScalar(reference));
			}

			YamlNode root = YamlNode.NewMapping();
			root.Set("fileFormatVersion", YamlNode.NewScalar(FileFormatVersion.ToString(System.Globalization.CultureInfo.InvariantCulture)));
			root.Set("guid", YamlNode.NewScalar(AssetGuid));
			root.Set("type", YamlNode.NewScalar(AssetType));
			root.Set("Importer", importer);
			root.Set("references", references);
			return YamlSubset.ToYaml(root);
		}

		/// <summary>Writes the document atomically (temporary file, then move).</summary>
		public bool TrySave(string filePath, out string errorText)
		{
			errorText = string.Empty;
			string temporaryPath = filePath + ".tmp-" + Guid.NewGuid().ToString("N");
			try
			{
				string? directory = Path.GetDirectoryName(filePath);
				if (!string.IsNullOrEmpty(directory))
				{
					Directory.CreateDirectory(directory);
				}

				File.WriteAllText(temporaryPath, ToYaml());
				File.Move(temporaryPath, filePath, true);
				return true;
			}
			catch (Exception exception)
			{
				errorText = "cannot write the metadata '" + filePath + "': " + exception.Message;
				try
				{
					if (File.Exists(temporaryPath))
					{
						File.Delete(temporaryPath);
					}
				}
				catch (Exception)
				{
					// The temporary file is clutter, not a failure of the operation
					// being reported: the caller already has the real reason.
				}
				return false;
			}
		}
	}
}