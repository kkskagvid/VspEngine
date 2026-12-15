namespace BuildTool;

internal static class AssetFilter
{
	/// <summary>
	/// Whether the file sits in a directory the walk must not descend into: a
	/// folder whose name starts with a dot or a tilde is version-control or
	/// editor metadata, not project content.
	/// </summary>
	public static bool IsUnderHiddenDirectory(string root, string filePath)
	{
		string relativePath = Path.GetRelativePath(root, filePath);
		string[] segments = relativePath.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
		for (int segmentIndex = 0; segmentIndex < segments.Length - 1; ++segmentIndex)
		{
			string segment = segments[segmentIndex];
			if (segment.Length > 0 && (segment[0] == '.' || segment[0] == '~'))
			{
				return true;
			}
		}
		return false;
	}
}
