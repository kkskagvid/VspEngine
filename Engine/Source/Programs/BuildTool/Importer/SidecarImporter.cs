using VspEngine.Assets;

namespace BuildTool;

internal static class SidecarImporter
{
	public static void ImportOneFile(string root, string source, bool dryRun, ImportResult result,
		List<string> created, List<string> updated, Action<string>? log)
	{
		string path = source + MetaDocument.FileExtension;
		string relative = Path.GetRelativePath(root, path).Replace('\\', '/');
		try
		{
			bool exists = File.Exists(path);
			MetaDocument document = MetaDocument.CreateFor(source);
			UAsset? previous = null;
			if (exists)
			{
				previous = UAssets.Load(path);
				if (!MetaReader.TryParse(previous.Metadata, path, out document, out string error))
					throw new InvalidDataException(error);
				if (!document.HasIdentity || Guid.Parse(document.AssetGuid) != previous.AssetId)
					throw new InvalidDataException("Inconsistent asset identity.");
			}

			var asset = UAssetsWriter.Import(document, source);
			if (previous != null && previous.Type == asset.Type && previous.Metadata == asset.Metadata &&
				previous.Descriptor.GetRawText() == asset.Descriptor.GetRawText() &&
				previous.Data.Span.SequenceEqual(asset.Data.Span))
			{
				result.Unchanged++;
				return;
			}
			if (previous != null) asset = asset with { Dependencies = previous.Dependencies };
			if (!dryRun) UAssets.Save(path, asset);
			(exists ? updated : created).Add(relative);
			if (exists) result.Updated++;
			else result.Created++;
			log?.Invoke($"{(dryRun ? "Would import" : "Imported")} {relative}");
		}
		catch (Exception error)
		{
			result.Failed++;
			string message = $"{source}: {error.Message}";
			result.ErrorText += message + Environment.NewLine;
			log?.Invoke(message);
		}
	}
}
