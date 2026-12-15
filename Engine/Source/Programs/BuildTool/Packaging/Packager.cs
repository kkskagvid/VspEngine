namespace BuildTool;

public static class Packager
{
	public const string ManifestFileName = "PackageManifest.yaml";

	public static PackResult Pack(string runDirectory, string projectConfigPath, string? outputDirectoryOverride,
		bool dryRun, Action<string>? log = null)
	{
		var result = new PackResult { DryRun = dryRun };
		try
		{
			string run = PathUtilities.Normalize(runDirectory);
			if (!Directory.Exists(run)) throw new DirectoryNotFoundException($"The run directory '{run}' does not exist.");
			string path = string.IsNullOrWhiteSpace(projectConfigPath)
				? Path.Combine(run, ProjectDescriptor.ProjectDirectoryName, ProjectDescriptor.ConfigFileName)
				: projectConfigPath;
			if (!ProjectDescriptor.TryLoad(path, out var project, out string error)) throw new InvalidDataException(error);

			string output = PackageLayout.Resolve(run, project, outputDirectoryOverride);
			result.OutputDirectory = output;
			result.ManifestPath = Path.Combine(output, ManifestFileName);
			var files = PackagePlanner.Collect(run, project, result, log);
			if (dryRun)
			{
				result.FileCount = files.Count;
				result.TotalBytes = files.Sum(file => new FileInfo(file.Source).Length);
				log?.Invoke($"Packager: would write {result.FileCount} file(s) ({result.TotalBytes} bytes) into '{output}' (dry run: nothing was written).");
			}
			else
			{
				using var scratch = new ScratchDirectory(Path.GetDirectoryName(output)!, Path.GetFileName(output) + ".packaging");
				PackageWriter.Copy(files, scratch.Location);
				ManifestWriter.Write(scratch.Location, project, result);
				PackagePublisher.Publish(scratch.Location, output, log);
				log?.Invoke($"Packager: wrote {result.FileCount} file(s) ({result.TotalBytes} bytes) into '{output}'.");
			}
			result.Success = true;
		}
		catch (Exception error)
		{
			result.ErrorText = error.Message;
		}
		return result;
	}
}
