namespace BuildTool;

public static class SourceImporter
{
	public static ImportResult Import(string assetsDirectory, bool dryRun, Action<string>? log = null)
	{
		var result = new ImportResult { DryRun = dryRun };
		string root = PathUtilities.Normalize(assetsDirectory);
		if (root.Length == 0 || !Directory.Exists(root))
		{
			result.ErrorText = root.Length == 0 ? "no asset directory was named" : $"the asset directory '{root}' does not exist";
			return result;
		}

		string[] paths;
		try
		{
			paths = Directory.GetFiles(root, "*", SearchOption.AllDirectories);
		}
		catch (Exception error)
		{
			result.ErrorText = $"cannot walk the asset directory '{root}': {error.Message}";
			return result;
		}

		var created = new List<string>();
		var updated = new List<string>();
		var orphaned = new List<string>();
		Array.Sort(paths, StringComparer.OrdinalIgnoreCase);
		foreach (string path in paths)
		{
			if (AssetFilter.IsUnderHiddenDirectory(root, path) || PathUtilities.IsHiddenOrTemporary(path)) continue;
			string extension = Path.GetExtension(path);
			if (extension.Equals(MetaDocument.FileExtension, StringComparison.OrdinalIgnoreCase)) continue;
			if (extension.Equals(MetaDocument.LegacyFileExtension, StringComparison.OrdinalIgnoreCase))
			{
				if (!File.Exists(path[..^extension.Length]))
				{
					string relative = Path.GetRelativePath(root, path).Replace('\\', '/');
					orphaned.Add(relative);
					log?.Invoke($"SourceImporter: orphaned sidecar '{relative}' (source missing, file retained).");
				}
				continue;
			}
			SidecarImporter.ImportOneFile(root, path, dryRun, result, created, updated, log);
		}

		result.CreatedPaths = created;
		result.UpdatedPaths = updated;
		result.RemovedPaths = orphaned;
		result.Removed = orphaned.Count;
		result.Success = result.Failed == 0;
		if (!result.Success) result.ErrorText = $"{result.Failed} source file(s) could not be given metadata. See the log.";
		log?.Invoke($"SourceImporter: {result.Created} created, {result.Updated} updated, {result.Unchanged} unchanged, " +
			$"{result.Removed} orphaned, {result.Failed} failed" + (dryRun ? " (dry run: nothing was written)." : "."));
		return result;
	}
}
