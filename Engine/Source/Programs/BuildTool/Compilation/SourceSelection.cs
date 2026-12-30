using System.Text.RegularExpressions;

namespace BuildTool;

// Paths are based at the target directory. A directory selects its entire subtree.
internal sealed record SourceSelection(string Root, string Directory, string[] Include, string[] Exclude)
{
	public string[] Scan(string target, params string[] extensions)
	{
		var selected = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		var excluded = Exclude.Select(entry => Pattern(entry, true)).ToArray();
		var outputs = new[] { "Engine/Intermediate", "Engine/Binaries", ".git", ".vs" }
			.Select(path => Path.GetFullPath(path, Root)).ToArray();

		bool Skip(string path) => outputs.Contains(path, StringComparer.OrdinalIgnoreCase)
			|| excluded.Any(pattern => pattern.IsMatch(Normalize(path)));

		void Visit(string path, Regex? include)
		{
			if (Skip(path)) return;
			var attributes = File.GetAttributes(path);
			if (attributes.HasFlag(FileAttributes.ReparsePoint)) return;
			if (attributes.HasFlag(FileAttributes.Directory))
			{
				foreach (string child in System.IO.Directory.EnumerateFileSystemEntries(path))
					Visit(child, include);
			}
			else if (extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase)
				&& (include == null || include.IsMatch(Normalize(path))))
				selected.Add(path);
		}

		foreach (string entry in Include)
		{
			int wildcard = entry.IndexOfAny(['*', '?']);
			int slash = wildcard < 0 ? -1 : entry.LastIndexOfAny(['/', '\\'], wildcard);
			string start = Resolve(wildcard < 0 ? entry : slash < 0 ? "." : entry[..slash]);
			if (!File.Exists(start) && !System.IO.Directory.Exists(start))
				throw new InvalidDataException($"Project.yaml: '{target}' includes missing path '{entry}' in '{Directory}'.");
			Visit(start, wildcard < 0 ? null : Pattern(entry));
		}
		return selected.Order(StringComparer.OrdinalIgnoreCase).ToArray();
	}

	private string Resolve(string path)
	{
		string absolute = PathUtilities.Normalize(Path.GetFullPath(path, Directory));
		if (Path.IsPathRooted(path) || !PathUtilities.Within(Root, absolute))
			throw new InvalidDataException($"Project.yaml: '{path}' must be relative and inside '{Root}'.");
		return absolute;
	}

	private static string Normalize(string path) => path.Replace('\\', '/');

	private Regex Pattern(string entry, bool subtree = false)
	{
		string escaped = Regex.Escape(Normalize(Resolve(entry)));
		string pattern = escaped.Replace(@"\*\*/", "(?:.*/)?").Replace(@"\*\*", ".*")
			.Replace(@"\*", "[^/]*").Replace(@"\?", "[^/]");
		return new Regex("^" + pattern + (subtree ? "(?:/.*)?$" : "$"),
			RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
	}
}
