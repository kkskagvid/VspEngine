namespace BuildTool;

internal static class DirectoryCopier
{
	public static void CopyTree(string source, string destination, TextWriter log)
	{
		if (PathUtilities.IsSamePath(source, destination)) return;
		if (PathUtilities.Within(source, destination)) throw new IOException($"Cannot stage '{source}' inside itself.");

		var files = Directory.GetFiles(source, "*", SearchOption.AllDirectories);
		Array.Sort(files, StringComparer.OrdinalIgnoreCase);
		foreach (string file in files)
		{
			string target = Path.Combine(destination, Path.GetRelativePath(source, file));
			var existing = new FileInfo(target);
			var input = new FileInfo(file);
			if (existing.Exists && input.Length == existing.Length && input.LastWriteTimeUtc == existing.LastWriteTimeUtc)
				continue;

			Directory.CreateDirectory(Path.GetDirectoryName(target)!);
			File.Copy(file, target, true);
			log.WriteLine($"  copied: {target}");
		}
	}
}
