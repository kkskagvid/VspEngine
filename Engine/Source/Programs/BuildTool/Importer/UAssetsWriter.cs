using Vsp.Shared;
using VspEngine.Assets;

namespace BuildTool;

internal static class UAssetsWriter
{
	public static UAsset Import(MetaDocument document, string source)
	{
		Guid id = Guid.Parse(document.AssetGuid);
		var profile = ImporterCatalog.ForFile(source);
		if (profile.ImporterType == "DefaultImporter")
		{
			if (!File.Exists(source)) throw new FileNotFoundException("Missing reference source.", source);
			return UAsset.Create(id, ResourceType.Reference, MetaWriter.ToYaml(document),
				UAsset.ReferenceDescriptor(document.AssetType), [], document.References);
		}

		// A scan can assign an identity before the first full import.
		if (document.ImporterType is "EditorReference" or "DefaultImporter")
		{
			document.ImporterType = profile.ImporterType;
			document.ImporterSerializedVersion = profile.SerializedVersion;
			if (!Path.GetExtension(source).Equals(".assets", StringComparison.OrdinalIgnoreCase))
				document.AssetType = profile.AssetType;
			foreach (var setting in profile.Settings)
				if (!document.ImportSettings.Exists(s => s.Key == setting.Key)) document.ImportSettings.Add(setting);
		}
		var settings = document.ImportSettings.ToDictionary(x => x.Key, x => x.Value);
		(ResourceType type, object descriptor, byte[] data) = profile.AssetType switch
		{
			"Mesh" => MeshImporter.Decode(source, settings),
			"Texture" or "Audio" or "Video" => MediaImporter.Decode(source, profile.AssetType, settings),
			_ => ReadDocument(source, document.AssetType, settings)
		};
		return UAsset.Create(id, type, MetaWriter.ToYaml(document), descriptor, data, document.References);
	}

	public static UAsset Scene(MetaDocument meta, string text)
	{
		var (type, descriptor, bytes) = EncodeDocument(text, "Scene", new());
		return UAsset.Create(Guid.Parse(meta.AssetGuid), type, MetaWriter.ToYaml(meta), descriptor, bytes, meta.References);
	}

	private static (ResourceType, object, byte[]) ReadDocument(string source, string kind, Dictionary<string, string> settings)
		=> EncodeDocument(File.ReadAllText(source, UAssets.Utf8), kind, settings);

	private static (ResourceType, object, byte[]) EncodeDocument(string text, string kind, Dictionary<string, string> settings)
	{
		if (kind == "Scene")
		{
			if (!YamlParser.TryParse(text, out var root, out string error) ||
				root.GetMember("assets")?.GetMember("kind")?.Scalar != "Scene" ||
				root.GetMember("assets")?.GetMember("version")?.Scalar != "1" ||
				root.GetMember("records")?.IsSequence != true)
				throw new InvalidDataException("Expected a scene document. " + error);
			var scene = root.GetMember("sections")?.Items.Find(item => item.GetMember("name")?.Scalar == "scene");
			if (scene?.GetMember("data")?.GetMember("version")?.Scalar is string version && version is not ("1" or "2"))
				throw new InvalidDataException("Unsupported scene version " + version);
			return (ResourceType.Scene, UAsset.SceneDescriptor, UAssets.Utf8.GetBytes(text));
		}

		return (ResourceType.Text, UAsset.TextDescriptor(text, settings), UAssets.Utf8.GetBytes(text));
	}
}
