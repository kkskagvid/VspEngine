namespace BuildTool;

internal static class PackageWriter
{
	public static void Copy(IEnumerable<PackageFile> files, string destination)
	{
		foreach (var file in files)
		{
			string target = Path.Combine(destination, file.Destination);
			Directory.CreateDirectory(Path.GetDirectoryName(target)!);
			File.Copy(file.Source, target);
		}
	}
}
