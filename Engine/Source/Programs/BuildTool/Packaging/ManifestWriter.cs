using System.Globalization;
using Vsp.Shared;

namespace BuildTool;

internal static class ManifestWriter
{
	public static void Write(string directory, ProjectDescriptor descriptor, PackResult result)
	{
		var hashedEntries = Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories)
			.Select(path => ManifestFileEntry.Read(directory, path))
			.OrderBy(entry => entry.Path, StringComparer.Ordinal).ToList();
		result.FileCount = hashedEntries.Count;
		result.TotalBytes = hashedEntries.Sum(entry => entry.Bytes);

		YamlNode project = YamlNode.NewMapping()
			.Set("name", YamlNode.NewString(descriptor.ProjectName))
			.Set("version", YamlNode.NewString(descriptor.ProjectVersion));

		YamlNode files = YamlNode.NewSequence();
		foreach (ManifestFileEntry entry in hashedEntries)
		{
			files.Add(YamlNode.NewMapping()
				.Set("path", YamlNode.NewString(entry.Path))
				.Set("bytes", YamlNode.NewInteger(entry.Bytes))
				.Set("sha256", YamlNode.NewString(entry.Sha256)));
		}

		YamlNode manifest = YamlNode.NewMapping()
			.Set("project", project)
			.Set("generator", YamlNode.NewString("BuildTool"))
			.Set("generatedAtUtc", YamlNode.NewString(DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture)))
			.Set("fileCount", YamlNode.NewInteger(hashedEntries.Count))
			.Set("totalBytes", YamlNode.NewInteger(result.TotalBytes))
			.Set("files", files);


		File.WriteAllText(Path.Combine(directory, Packager.ManifestFileName), YamlWriter.ToYaml(manifest));
	}
}
