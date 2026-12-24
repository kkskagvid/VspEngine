using Vsp.Shared;

namespace BuildTool;

internal static class MetaReader
{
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

		if (!YamlParser.TryParse(text, out YamlNode root, out string yamlError))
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
}
