using Vsp.Shared;
namespace BuildTool;

internal static class MetaWriter
{
	/// <summary>Renders the document the engine's metadata reader expects.</summary>
	public static string ToYaml(MetaDocument document)
	{
		YamlNode importer = YamlNode.NewMapping();
		importer.Set("type", YamlNode.NewScalar(document.ImporterType));
		importer.Set("serializedVersion", YamlNode.NewScalar(document.ImporterSerializedVersion.ToString(System.Globalization.CultureInfo.InvariantCulture)));

		YamlNode settings = YamlNode.NewMapping();
		foreach (KeyValuePair<string, string> setting in document.ImportSettings)
		{
			settings.Set(setting.Key, YamlNode.NewScalar(setting.Value));
		}
		importer.Set("settings", settings);

		YamlNode references = YamlNode.NewSequence();
		foreach (string reference in document.References)
		{
			references.Add(YamlNode.NewScalar(reference));
		}

		YamlNode root = YamlNode.NewMapping();
		root.Set("fileFormatVersion", YamlNode.NewScalar(document.FileFormatVersion.ToString(System.Globalization.CultureInfo.InvariantCulture)));
		root.Set("guid", YamlNode.NewScalar(document.AssetGuid));
		root.Set("type", YamlNode.NewScalar(document.AssetType));
		root.Set("Importer", importer);
		root.Set("references", references);
		return YamlWriter.ToYaml(root);
	}
}
