using System;
using System.Collections.Generic;

namespace VspEngine.Assets
{
	/// <summary>
	/// ONE ASSET'S METADATA, as the .vmeta file describes it.
	///
	/// An asset is a FILE; its metadata is what makes the file an ASSET. The
	/// document has four parts, and each answers a different question:
	///
	///   FILE FORMAT VERSION  which shape of .vmeta document this is, so a reader
	///                        can tell a file written by an older engine from one
	///                        it understands completely;
	///   GUID                 the asset's IDENTITY, which survives a rename or a
	///                        move - a reference elsewhere is a GUID and keeps
	///                        pointing at this asset wherever it goes;
	///   IMPORTER             the importer that produced the runtime form: its
	///                        TYPE and its own SERIALIZED VERSION (so an importer
	///                        can change its settings and still read the ones an
	///                        older build wrote), plus the settings themselves;
	///   TYPE / REFERENCES    the kind the engine treats the asset as, and the
	///                        GUIDs of the assets this one references.
	///
	/// The engine only CARRIES the importer's settings: what a reimport would do
	/// with them belongs to the importer, not to the engine.
	/// </summary>
	public sealed class AssetMetaData
	{
		/// <summary>
		/// The document shape this build writes. A reader accepts any version (a
		/// member it cannot place keeps its default and is reported), and a WRITER
		/// always states this one, so a file an older engine wrote is readable and
		/// a file this build wrote says what it is.
		/// </summary>
		public const int CurrentFileFormatVersion = 2;

		/// <summary>
		/// The importer-settings shape this build writes. It is the IMPORTER's
		/// version, not the engine's: an importer bumps it when the meaning of its
		/// own settings changes.
		/// </summary>
		public const int CurrentImporterSerializedVersion = 2;

		// Text one import setting's name and value are kept in; a setting is a
		// scalar, so a name or a value is far shorter than this.
		public const int MaximumSettingNameLength = 128;
		public const int MaximumSettingValueLength = 1024;

		/// <summary>Shape of the .vmeta document: <c>fileFormatVersion</c>.</summary>
		public int FileFormatVersion { get; set; } = CurrentFileFormatVersion;

		/// <summary>Stable unique identity of the asset (<c>guid</c>).</summary>
		public string AssetGuid { get; set; } = string.Empty;

		/// <summary>The asset's own type ("Mesh", "Material", "Scene", ...).</summary>
		public string AssetType { get; set; } = "Unknown";

		/// <summary>
		/// TYPE of the importer that produced the asset's runtime form, i.e. the
		/// <c>type</c> member INSIDE the document's <c>Importer</c> block.
		/// </summary>
		public string ImporterType { get; set; } = string.Empty;

		/// <summary>
		/// Version of the importer's own settings shape, i.e. the
		/// <c>serializedVersion</c> member inside the <c>Importer</c> block.
		/// </summary>
		public int ImporterSerializedVersion { get; set; } = CurrentImporterSerializedVersion;

		/// <summary>Settings the importer reads, in written order.</summary>
		public List<KeyValuePair<string, string>> ImportSettings { get; } = new List<KeyValuePair<string, string>>();

		/// <summary>GUIDs of the assets this one references.</summary>
		public List<string> References { get; } = new List<string>();

		/// <summary>Whether the metadata carries an identity at all.</summary>
		public bool HasGuid => !string.IsNullOrEmpty(AssetGuid);

		/// <summary>Sets an import setting, replacing one of the same name in place.</summary>
		public AssetMetaData SetImportSetting(string name, string value)
		{
			if (string.IsNullOrEmpty(name))
			{
				return this;
			}

			string trimmedName = name.Length > MaximumSettingNameLength ? name.Substring(0, MaximumSettingNameLength) : name;
			string trimmedValue = value ?? string.Empty;
			if (trimmedValue.Length > MaximumSettingValueLength)
			{
				trimmedValue = trimmedValue.Substring(0, MaximumSettingValueLength);
			}

			for (int settingIndex = 0; settingIndex < ImportSettings.Count; ++settingIndex)
			{
				if (string.Equals(ImportSettings[settingIndex].Key, trimmedName, StringComparison.Ordinal))
				{
					ImportSettings[settingIndex] = new KeyValuePair<string, string>(trimmedName, trimmedValue);
					return this;
				}
			}

			ImportSettings.Add(new KeyValuePair<string, string>(trimmedName, trimmedValue));
			return this;
		}

		/// <summary>The value of an import setting, or the fallback.</summary>
		public string GetImportSetting(string name, string fallback = "")
		{
			foreach (KeyValuePair<string, string> setting in ImportSettings)
			{
				if (string.Equals(setting.Key, name, StringComparison.Ordinal))
				{
					return setting.Value;
				}
			}
			return fallback;
		}

		/// <summary>Fresh metadata for a new asset of the given type, with a new GUID.</summary>
		public static AssetMetaData CreateDefault(string assetType)
		{
			return new AssetMetaData
			{
				FileFormatVersion = CurrentFileFormatVersion,
				AssetGuid = System.Guid.NewGuid().ToString("D"),
				AssetType = string.IsNullOrEmpty(assetType) ? "Unknown" : assetType,
				ImporterType = string.Empty,
				ImporterSerializedVersion = CurrentImporterSerializedVersion,
			};
		}

		/// <summary>A deep copy.</summary>
		public AssetMetaData Clone()
		{
			AssetMetaData clone = new AssetMetaData
			{
				FileFormatVersion = FileFormatVersion,
				AssetGuid = AssetGuid,
				AssetType = AssetType,
				ImporterType = ImporterType,
				ImporterSerializedVersion = ImporterSerializedVersion,
			};
			clone.ImportSettings.AddRange(ImportSettings);
			clone.References.AddRange(References);
			return clone;
		}
	}
}
