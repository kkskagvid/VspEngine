using Vsp.Shared;
namespace BuildTool;

internal static class MetaWriter
{
	/// <summary>Renders the document the engine's metadata reader expects.</summary>
	private static string ToYaml(MetaDocument document)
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

	/// <summary>Writes the document atomically (temporary file, then move).</summary>
	public static bool TrySave(MetaDocument document, string filePath, out string errorText)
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

			File.WriteAllText(temporaryPath, ToYaml(document));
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
