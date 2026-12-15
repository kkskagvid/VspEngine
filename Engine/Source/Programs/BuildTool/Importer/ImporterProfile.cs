namespace BuildTool;

/// <summary>WHAT AN IMPORTER WOULD DO WITH ONE FILE: its asset type and its default settings.</summary>
internal sealed class ImporterProfile
{
	public string AssetType { get; init; } = "Unknown";

	public string ImporterType { get; init; } = string.Empty;

	public int SerializedVersion { get; init; } = MetaDocument.CurrentImporterSerializedVersion;

	public IReadOnlyList<KeyValuePair<string, string>> Settings { get; init; } = Array.Empty<KeyValuePair<string, string>>();
}
