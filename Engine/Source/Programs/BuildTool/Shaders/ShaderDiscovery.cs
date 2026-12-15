namespace BuildTool;

internal static class ShaderDiscovery
{
	public static string[] FindSources(string source)
	{
		if (!Directory.Exists(source))
			throw new DirectoryNotFoundException($"The shader source directory '{source}' does not exist.");

		string[] files = Directory.GetFiles(source, "*.vsf", SearchOption.AllDirectories);
		Array.Sort(files, StringComparer.OrdinalIgnoreCase);
		if (files.Length == 0)
			throw new InvalidDataException($"No .vsf shaders found in '{source}'.");
		// HLSLCC names every container by the source stem in one flat output directory.
		var collision = files.GroupBy(Path.GetFileNameWithoutExtension, StringComparer.OrdinalIgnoreCase)
			.FirstOrDefault(group => group.Count() > 1);
		if (collision != null)
			throw new InvalidDataException($"Duplicate shader name '{collision.Key}' in {string.Join(", ", collision)}.");

		return files;
	}
}
