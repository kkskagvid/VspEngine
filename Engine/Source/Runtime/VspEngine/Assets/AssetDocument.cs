using System;
using System.Collections.Generic;
using System.IO;

using VspEditor.Serialization;

using VspEngine;

namespace VspEditor.Assets
{
	/// <summary>
	/// ONE TYPED RECORD of an .assets document: what kind of thing it is, what it
	/// is called, its optional GUID, and the fields it carries as a YAML mapping.
	/// </summary>
	public sealed class AssetRecord
	{
		/// <summary>The record's kind ("GameObject", "Material", ...).</summary>
		public string RecordType { get; set; } = string.Empty;

		/// <summary>The record's name, for a person reading the file.</summary>
		public string Name { get; set; } = string.Empty;

		/// <summary>The record's GUID when it has one; empty otherwise.</summary>
		public string AssetGuid { get; set; } = string.Empty;

		/// <summary>The record's fields.</summary>
		public YamlValue Data { get; set; } = YamlValue.NewMapping();
	}

	/// <summary>
	/// ONE NAMED SECTION of an .assets document: data that belongs to the document
	/// rather than to a single record (a scene's own settings, an import summary,
	/// a table of contents).
	/// </summary>
	public sealed class AssetSection
	{
		public string Name { get; set; } = string.Empty;
		public YamlValue Data { get; set; } = YamlValue.NewMapping();
	}

	/// <summary>
	/// AN .assets DOCUMENT: the serialization file for a project's resources and
	/// data, written as YAML.
	///
	/// It is deliberately generic: a VERSION, an optional KIND, a list of typed
	/// records and a list of named sections. What a record's fields MEAN is the
	/// reader's business - a scene reader looks for GameObject records, a material
	/// reader for Material ones - so one container serves every resource the editor
	/// serializes instead of one format per resource.
	/// </summary>
	public sealed class AssetDocument
	{
		/// <summary>Version this reader understands.</summary>
		public const int CurrentVersion = 1;

		public int Version { get; set; } = CurrentVersion;

		/// <summary>What the document holds ("Scene"), for a reader that cares.</summary>
		public string Kind { get; set; } = string.Empty;

		public List<AssetRecord> Records { get; } = new List<AssetRecord>();

		public List<AssetSection> Sections { get; } = new List<AssetSection>();
	}

	/// <summary>
	/// READS AND WRITES the .assets document.
	///
	/// The shape is
	///
	///     assets:
	///       version: 1
	///       kind: Scene
	///     records:
	///       - type: GameObject
	///         name: Cube
	///         data:
	///           layer: 0
	///     sections:
	///       - name: scene
	///         data:
	///           objectCount: 1
	///
	/// A document that is not YAML is REFUSED with the line number the reader
	/// found. A document whose VERSION is not this reader's is refused with the
	/// version, because a reader that guessed would rewrite a newer file as an
	/// older one. A record whose members are missing or of the wrong shape keeps
	/// its default and is counted.
	///
	/// Nothing throws.
	/// </summary>
	public static class AssetDocumentFile
	{
		/// <summary>Extension every serialized asset document carries.</summary>
		public const string FileExtension = ".assets";

		public static bool TryLoad(string filePath, out AssetDocument document, out string errorText)
		{
			document = new AssetDocument();
			errorText = string.Empty;

			if (string.IsNullOrEmpty(filePath))
			{
				errorText = "no asset document path was given";
				Debug.LogError("AssetDocumentFile: " + errorText + ".");
				return false;
			}

			string yaml;
			try
			{
				if (!File.Exists(filePath))
				{
					errorText = "the asset document '" + filePath + "' does not exist";
					Debug.LogError("AssetDocumentFile: " + errorText + ".");
					return false;
				}
				yaml = File.ReadAllText(filePath);
			}
			catch (Exception exception)
			{
				errorText = "cannot read the asset document '" + filePath + "': " + exception.Message;
				Debug.LogError("AssetDocumentFile: " + errorText + ".");
				return false;
			}

			return TryParse(yaml, out document, out errorText);
		}

		public static bool TryParse(string yaml, out AssetDocument document, out string errorText)
		{
			document = new AssetDocument();
			errorText = string.Empty;

			if (!YamlReader.TryParse(yaml, out YamlValue root, out string yamlError))
			{
				errorText = "the asset document is not valid YAML: " + yamlError;
				Debug.LogError("AssetDocumentFile: " + errorText + ".");
				return false;
			}

			if (!root.IsMapping)
			{
				errorText = "the asset document is not a YAML mapping";
				Debug.LogError("AssetDocumentFile: " + errorText + ".");
				return false;
			}

			int mismatchedMemberCount = 0;

			YamlValue? assets = root.GetMember("assets");
			if (assets != null && assets.IsMapping)
			{
				YamlValue? version = assets.GetMember("version");
				if (version != null && version.TryGetInteger(out int versionValue))
				{
					document.Version = versionValue;
				}
				else
				{
					++mismatchedMemberCount;
				}

				YamlValue? kind = assets.GetMember("kind");
				if (kind != null && kind.IsScalar)
				{
					document.Kind = kind.GetString();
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

			if (document.Version != AssetDocument.CurrentVersion)
			{
				errorText = "the asset document has version " + document.Version
					+ ", but this reader understands version " + AssetDocument.CurrentVersion;
				Debug.LogError("AssetDocumentFile: " + errorText + ".");
				return false;
			}

			YamlValue? records = root.GetMember("records");
			if (records != null && records.IsSequence)
			{
				for (int recordIndex = 0; recordIndex < records.ItemCount; ++recordIndex)
				{
					YamlValue? record = records.GetItem(recordIndex);
					if (record == null || !record.IsMapping)
					{
						++mismatchedMemberCount;
						continue;
					}

					AssetRecord assetRecord = new AssetRecord();
					YamlValue? recordType = record.GetMember("type");
					assetRecord.RecordType = recordType != null && recordType.IsScalar ? recordType.GetString() : string.Empty;
					YamlValue? name = record.GetMember("name");
					assetRecord.Name = name != null && name.IsScalar ? name.GetString() : string.Empty;
					YamlValue? guid = record.GetMember("guid");
					assetRecord.AssetGuid = guid != null && guid.IsScalar ? guid.GetString() : string.Empty;
					YamlValue? data = record.GetMember("data");
					assetRecord.Data = data != null && data.IsMapping ? data : YamlValue.NewMapping();
					document.Records.Add(assetRecord);
				}
			}
			else
			{
				++mismatchedMemberCount;
			}

			YamlValue? sections = root.GetMember("sections");
			if (sections != null && sections.IsSequence)
			{
				for (int sectionIndex = 0; sectionIndex < sections.ItemCount; ++sectionIndex)
				{
					YamlValue? section = sections.GetItem(sectionIndex);
					if (section == null || !section.IsMapping)
					{
						++mismatchedMemberCount;
						continue;
					}

					AssetSection assetSection = new AssetSection();
					YamlValue? name = section.GetMember("name");
					assetSection.Name = name != null && name.IsScalar ? name.GetString() : string.Empty;
					YamlValue? data = section.GetMember("data");
					assetSection.Data = data != null && data.IsMapping ? data : YamlValue.NewMapping();
					document.Sections.Add(assetSection);
				}
			}
			else
			{
				++mismatchedMemberCount;
			}

			if (mismatchedMemberCount > 0)
			{
				Debug.LogWarning("AssetDocumentFile: " + mismatchedMemberCount
					+ " member(s) of the asset document are missing or are not of the shape they should be; those keep their default.");
			}
			return true;
		}

		/// <summary>Renders a document as YAML.</summary>
		public static string ToYaml(AssetDocument document)
		{
			YamlValue assets = YamlValue.NewMapping();
			assets.Set("version", YamlValue.NewInteger(document.Version));
			assets.Set("kind", YamlValue.NewString(document.Kind ?? string.Empty));

			YamlValue records = YamlValue.NewSequence();
			foreach (AssetRecord record in document.Records)
			{
				YamlValue recordValue = YamlValue.NewMapping();
				recordValue.Set("type", YamlValue.NewString(record.RecordType ?? string.Empty));
				recordValue.Set("name", YamlValue.NewString(record.Name ?? string.Empty));
				if (!string.IsNullOrEmpty(record.AssetGuid))
				{
					recordValue.Set("guid", YamlValue.NewString(record.AssetGuid));
				}
				recordValue.Set("data", record.Data ?? YamlValue.NewMapping());
				records.Add(recordValue);
			}

			YamlValue sections = YamlValue.NewSequence();
			foreach (AssetSection section in document.Sections)
			{
				YamlValue sectionValue = YamlValue.NewMapping();
				sectionValue.Set("name", YamlValue.NewString(section.Name ?? string.Empty));
				sectionValue.Set("data", section.Data ?? YamlValue.NewMapping());
				sections.Add(sectionValue);
			}

			YamlValue root = YamlValue.NewMapping();
			root.Set("assets", assets);
			root.Set("records", records);
			root.Set("sections", sections);
			return YamlWriter.ToYaml(root);
		}

		/// <summary>Writes a document to a file (creating its directory when needed).</summary>
		public static bool Save(string filePath, AssetDocument document, out string errorText)
		{
			errorText = string.Empty;
			if (string.IsNullOrEmpty(filePath))
			{
				errorText = "no asset document path was given";
				Debug.LogError("AssetDocumentFile: " + errorText + ".");
				return false;
			}
			if (document == null)
			{
				errorText = "there is no asset document to write";
				Debug.LogError("AssetDocumentFile: " + errorText + ".");
				return false;
			}

			try
			{
				string? directory = Path.GetDirectoryName(filePath);
				if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
				{
					Directory.CreateDirectory(directory);
				}

				File.WriteAllText(filePath, ToYaml(document));
				return true;
			}
			catch (Exception exception)
			{
				errorText = "cannot write the asset document '" + filePath + "': " + exception.Message;
				Debug.LogError("AssetDocumentFile: " + errorText + ".");
				return false;
			}
		}
	}
}
