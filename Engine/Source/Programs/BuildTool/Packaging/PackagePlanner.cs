namespace BuildTool;

internal static class PackagePlanner
{
	public static IReadOnlyList<PackageFile> Collect(string run, ProjectDescriptor project, PackResult result, Action<string>? log)
	{
		// Later explicit mappings override directory entries at the same destination.
		var files = new Dictionary<string, PackageFile>(StringComparer.OrdinalIgnoreCase);
		void Add(string source, string destination)
		{
			string relative = Path.GetRelativePath(result.OutputDirectory, Path.GetFullPath(destination, result.OutputDirectory));
			if (relative.Equals(Packager.ManifestFileName, StringComparison.OrdinalIgnoreCase))
				throw new InvalidDataException($"The package reserves '{relative}' for its manifest.");
			files[relative] = new PackageFile(source, relative);
		}

		foreach (var entry in project.PackagingDirectories)
		{
			string directory = PathUtilities.CombineNormalized(run, entry.Source);
			if (!Directory.Exists(directory))
			{
				result.Skipped++;
				log?.Invoke($"Packager: '{entry.Source}' is missing and will be skipped.");
				continue;
			}

			foreach (string path in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories)
				.Order(StringComparer.OrdinalIgnoreCase))
				Add(path, Path.Combine(entry.Destination, Path.GetRelativePath(directory, path)));
		}
		foreach (var entry in project.PackagingFiles)
		{
			string path = PathUtilities.CombineNormalized(run, entry.Source);
			if (File.Exists(path)) Add(path, entry.Destination);
			else
			{
				string message = $"The packaged file '{entry.Source}' is not in the run directory.";
				if (!result.DryRun) throw new FileNotFoundException(message);
				log?.Invoke($"Packager: error: {message}");
			}
		}
		return files.Values.ToArray();
	}
}
