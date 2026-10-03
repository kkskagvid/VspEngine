using System;
using System.Collections.Generic;

namespace VspEngine.Assets
{
	/// <summary>
	/// ONE ASSET'S METADATA, as the .vmeta file describes it.
	///
	/// An asset is a FILE; its metadata is what makes the file an ASSET: a stable
	/// GUID that survives a rename or a move, the type the engine treats it as, the
	/// importer and its settings, and the GUIDs of the other assets it references.
	///
	/// The GUID is the identity, so the file name is not: a reference elsewhere is
	/// a GUID and keeps pointing at this asset wherever it goes. The type and the
	/// importer settings are what a reimport would read; the engine only carries
	/// them.
	/// </summary>
	public sealed class AssetMetaData
	{
		// Text one import setting's name and value are kept in; a setting is a
		// scalar, so a name or a value is far shorter than this.
		public const int MaximumSettingNameLength = 128;
		public const int MaximumSettingValueLength = 1024;

		/// <summary>Stable unique identity of the asset.</summary>
		public string AssetGuid { get; set; } = string.Empty;

		/// <summary>The asset's type ("Mesh", "Material", "Scene", ...).</summary>
		public string AssetType { get; set; } = "Unknown";

		/// <summary>Name of the importer that produced the asset's runtime form.</summary>
		public string ImporterName { get; set; } = string.Empty;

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
				AssetGuid = System.Guid.NewGuid().ToString("D"),
				AssetType = string.IsNullOrEmpty(assetType) ? "Unknown" : assetType,
				ImporterName = string.Empty,
			};
		}

		/// <summary>A deep copy.</summary>
		public AssetMetaData Clone()
		{
			AssetMetaData clone = new AssetMetaData
			{
				AssetGuid = AssetGuid,
				AssetType = AssetType,
				ImporterName = ImporterName,
			};
			clone.ImportSettings.AddRange(ImportSettings);
			clone.References.AddRange(References);
			return clone;
		}
	}
}
