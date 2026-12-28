using System.Buffers.Binary;
using System.Text;
using Vsp.Shared;

namespace BuildTool;

internal static class UAssetsWriter
{
	private static readonly byte[] Magic = Encoding.ASCII.GetBytes("UASSETS\0");
	private static readonly byte[] Version = Encoding.ASCII.GetBytes("1.00.00\0");

	public static bool TrySave(MetaDocument document, string filePath, string sourceFilePath, out string errorText)
	{
		errorText = string.Empty;
		string temporary = filePath + ".tmp-" + Guid.NewGuid().ToString("N");
		try
		{
			YamlNode root = YamlNode.NewMapping();
			root.Set("fileFormatVersion", YamlNode.NewScalar(document.FileFormatVersion.ToString()));
			root.Set("guid", YamlNode.NewScalar(document.AssetGuid));
			root.Set("type", YamlNode.NewScalar(document.AssetType));
			root.Set("source", YamlNode.NewScalar(Path.GetFileName(sourceFilePath)));
			YamlNode importer = YamlNode.NewMapping();
			importer.Set("type", YamlNode.NewScalar(document.ImporterType));
			importer.Set("serializedVersion", YamlNode.NewScalar(document.ImporterSerializedVersion.ToString()));
			YamlNode settings = YamlNode.NewMapping();
			foreach (KeyValuePair<string, string> setting in document.ImportSettings)
				settings.Set(setting.Key, YamlNode.NewScalar(setting.Value));
			importer.Set("settings", settings);
			root.Set("Importer", importer);
			YamlNode references = YamlNode.NewSequence();
			foreach (string reference in document.References)
				references.Add(YamlNode.NewScalar(reference));
			root.Set("references", references);
			byte[] payload = Encoding.UTF8.GetBytes(YamlWriter.ToYaml(root));
			uint type = FileType(document.AssetType);
			byte[] bytes = new byte[32 + payload.Length];
			Magic.CopyTo(bytes, 0);
			Version.CopyTo(bytes, 8);
			BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(16, 4), type);
			BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(20, 4), 32);
			BinaryPrimitives.WriteUInt64LittleEndian(bytes.AsSpan(24, 8), (ulong)payload.Length);
			payload.CopyTo(bytes, 32);
			string? directory = Path.GetDirectoryName(filePath);
			if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
			File.WriteAllBytes(temporary, bytes);
			File.Move(temporary, filePath, true);
			return true;
		}
		catch (Exception exception)
		{
			errorText = "cannot write the UAssets file '" + filePath + "': " + exception.Message;
			try { if (File.Exists(temporary)) File.Delete(temporary); } catch { }
			return false;
		}
	}

	private static uint FileType(string assetType) => assetType.ToLowerInvariant() switch
	{
		"model" => 1,
		"texture" or "image" => 2,
		"audio" => 3,
		"video" => 4,
		"scene" => 5,
		_ => 6,
	};
}
