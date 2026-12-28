namespace BuildTool;

internal sealed class MetaDocument
{
	/// <summary>The sidecar extension every asset carries (the engine's canonical one).</summary>
	public const string FileExtension = ".uassets";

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
}
