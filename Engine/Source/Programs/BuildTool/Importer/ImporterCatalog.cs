namespace BuildTool;

internal static class ImporterCatalog
{
	public static ImporterProfile ForFile(string filePath)
	{
		string extension = Path.GetExtension(filePath).ToLowerInvariant();

		switch (extension)
		{
			case ".png":
			case ".jpg":
			case ".jpeg":
			case ".bmp":
			case ".tga":
			case ".dds":
			case ".hdr":
			case ".psd":
				return new ImporterProfile
				{
					AssetType = "Texture",
					ImporterType = "TextureImporter",
					Settings = new[]
					{
						Pair("filterMode", "Bilinear"),
						Pair("wrapMode", "Repeat"),
						Pair("sRGB", "true"),
						Pair("generateMipmaps", "false"),
					},
				};

			case ".obj":
			case ".fbx":
			case ".gltf":
			case ".glb":
			case ".dae":
			case ".blend":
				return new ImporterProfile
				{
					AssetType = "Mesh",
					ImporterType = "MeshImporter",
					Settings = new[]
					{
						Pair("scale", "1.0"),
						Pair("importMaterials", "true"),
						Pair("importAnimations", "false"),
					},
				};

			case ".wav":
			case ".mp3":
			case ".ogg":
			case ".flac":
				return new ImporterProfile
				{
					AssetType = "Audio",
					ImporterType = "AudioImporter",
					Settings = new[]
					{
						Pair("loop", "false"),
						Pair("sampleFormat", "s16le"),
					},
				};

			case ".mp4":
			case ".mov":
			case ".webm":
			case ".avi":
				return new ImporterProfile
				{
					AssetType = "Video",
					ImporterType = "VideoImporter",
					Settings = Array.Empty<KeyValuePair<string, string>>(),
				};

			case ".txt":
				return new ImporterProfile
				{
					AssetType = "Text",
					ImporterType = "TextImporter",
					Settings = Array.Empty<KeyValuePair<string, string>>(),
				};

			case ".cs":
				return new ImporterProfile
				{
					AssetType = "Script",
					ImporterType = "ScriptImporter",
					Settings = new[]
					{
						Pair("autoReference", "true"),
					},
				};

			case ".hlsl":
			case ".hlsli":
			case ".vsf":
			case ".fx":
				return new ImporterProfile
				{
					AssetType = "Shader",
					ImporterType = "ShaderImporter",
					Settings = new[]
					{
						Pair("compile", "true"),
						Pair("target", "SPIR-V"),
					},
				};

			case ".sceneasset":
			case ".assets":
				return new ImporterProfile
				{
					AssetType = "Scene",
					ImporterType = "SceneImporter",
					Settings = new[]
					{
						Pair("unitsPerMeter", "1.0"),
					},
				};

			case ".yaml":
			case ".yml":
				// The repository's own configuration documents are YAML now
				// (docs/Yaml-Configuration.md); a project's .yaml asset is a
				// configuration document like any other.
				return new ImporterProfile
				{
					AssetType = "Configuration",
					ImporterType = "ConfigurationImporter",
					Settings = new[]
					{
						Pair("validate", "true"),
					},
				};

			case ".json":
				// JSON is no longer authored configuration, but a project may still
				// ship JSON DATA (a downloaded table, a tool's input); it stays an
				// imported data asset.
				return new ImporterProfile
				{
					AssetType = "Json",
					ImporterType = "JsonImporter",
					Settings = new[]
					{
						Pair("prettyPrint", "false"),
					},
				};

			case ".mat":
			case ".material":
				return new ImporterProfile
				{
					AssetType = "Material",
					ImporterType = "MaterialImporter",
					Settings = new[]
					{
						Pair("defaultShader", "Standard"),
					},
				};

			default:
				return new ImporterProfile
				{
					AssetType = extension.Length > 1 ? extension.Substring(1) : "Unknown",
					ImporterType = "DefaultImporter",
					Settings = Array.Empty<KeyValuePair<string, string>>(),
				};
		}
	}

	private static KeyValuePair<string, string> Pair(string name, string value) =>
		new KeyValuePair<string, string>(name, value);
}
