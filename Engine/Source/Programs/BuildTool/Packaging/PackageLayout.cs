namespace BuildTool;

internal static class PackageLayout
{
	public static string Resolve(string run, ProjectDescriptor project, string? outputOverride)
	{
		string configured = string.IsNullOrWhiteSpace(outputOverride) ? project.PackagingOutputDirectory : outputOverride;
		if (string.IsNullOrWhiteSpace(configured))
			throw new InvalidDataException("The project descriptor names no packaging output directory and no override was given.");

		string output = PathUtilities.CombineNormalized(run, configured);
		if (Path.GetDirectoryName(output) == null || PathUtilities.Within(output, run))
			throw new InvalidDataException("The packaging output directory must not contain the run directory.");
		CheckReplaceable(output);

		foreach (var entry in project.PackagingDirectories.Concat(project.PackagingFiles))
		{
			string source = PathUtilities.CombineNormalized(run, entry.Source);
			string destination = PathUtilities.CombineNormalized(output, entry.Destination);
			if (!PathUtilities.Within(run, source) || PathUtilities.Within(source, output) ||
				!PathUtilities.Within(output, destination) || Path.IsPathRooted(entry.Destination))
				throw new InvalidDataException($"Invalid package mapping {entry.Source} -> {entry.Destination}");
		}
		return output;
	}

	public static void CheckReplaceable(string output)
	{
		if (Directory.Exists(output) && Directory.EnumerateFileSystemEntries(output).Any() &&
			!File.Exists(Path.Combine(output, Packager.ManifestFileName)))
			throw new InvalidDataException("Choose an empty output folder or an existing BuildTool package.");
	}
}
