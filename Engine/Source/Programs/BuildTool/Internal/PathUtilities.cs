namespace BuildTool;

internal static class PathUtilities
{
	/// <summary>An absolute, separator-normalized path without a trailing separator.</summary>
	public static string Normalize(string path)
	{
		if (string.IsNullOrWhiteSpace(path))
		{
			return string.Empty;
		}

		string fullPath = Path.GetFullPath(path);
		string root = Path.GetPathRoot(fullPath) ?? string.Empty;
		if (fullPath.Length > root.Length)
		{
			fullPath = fullPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
		}
		return fullPath;
	}

	/// <summary>Joins a possibly-relative path to a base directory and normalizes the result.</summary>
	public static string CombineNormalized(string baseDirectory, string path)
	{
		if (string.IsNullOrWhiteSpace(path))
		{
			return Normalize(baseDirectory);
		}

		if (Path.IsPathRooted(path))
		{
			return Normalize(path);
		}

		if (string.IsNullOrWhiteSpace(baseDirectory))
		{
			return Normalize(path);
		}

		return Normalize(Path.Combine(baseDirectory, path.Replace('\\', Path.DirectorySeparatorChar)));
	}

	/// <summary>Whether two paths name the same file or directory on this platform.</summary>
	public static bool IsSamePath(string leftPath, string rightPath)
	{
		StringComparison comparison = OperatingSystem.IsWindows()
			? StringComparison.OrdinalIgnoreCase
			: StringComparison.Ordinal;
		return string.Equals(Normalize(leftPath), Normalize(rightPath), comparison);
	}

	public static bool Within(string root, string path)
	{
		string relative = Path.GetRelativePath(root, path);
		return !Path.IsPathRooted(relative) && relative != ".." && !relative.StartsWith(".." + Path.DirectorySeparatorChar);
	}

	/// <summary>
	/// Whether a file is HIDDEN OR TEMPORARY and therefore never an asset: a
	/// leading dot or tilde (editor and shell scratch files), a .tmp/.bak/.swp
	/// suffix, or a Windows hidden attribute.
	/// </summary>
	public static bool IsHiddenOrTemporary(string filePath)
	{
		string fileName = Path.GetFileName(filePath);
		if (fileName.Length == 0 ||
			fileName[0] == '.' || fileName[0] == '~' ||
			fileName.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase) ||
			fileName.EndsWith(".bak", StringComparison.OrdinalIgnoreCase) ||
			fileName.EndsWith(".swp", StringComparison.OrdinalIgnoreCase))
		{
			return true;
		}

		try
		{
			return (File.GetAttributes(filePath) & FileAttributes.Hidden) != 0;
		}
		catch (Exception)
		{
			// A file whose attributes cannot be read is treated as visible: the
			// importer's job is to give it metadata, not to guess it away.
			return false;
		}
	}
}
