using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;

namespace BuildTool;

internal sealed record NativeProject(string Name, string Folder, string Type, SourceSelection Selection,
	string[] Includes, string[] Definitions, string[] Dependencies, string[] Libraries, string[] DebugLibraries,
	string[] ReleaseLibraries, string[] WholeArchive, string[] Copy)
{
	public string Extension => Type switch { "static" => ".lib", "dll" => ".dll", _ => ".exe" };
	public Guid Id => new(SHA256.HashData(Encoding.UTF8.GetBytes("VspEngine/" + Name)).AsSpan(0, 16));

	public bool Matches(string path)
	{
		if (PathUtilities.IsSamePath(path, Path.Combine(Selection.Directory, Name + ".vcxproj"))) return true;
		var guid = XDocument.Load(path).Descendants().FirstOrDefault(e => e.Name.LocalName == "ProjectGuid");
		return Guid.TryParse(guid?.Value, out var id) && id == Id;
	}

	public NativeFiles Scan()
	{
		var files = Selection.Scan(Name, ".cpp", ".cxx", ".cc", ".c", ".h", ".hpp", ".inl", ".hxx", ".rc", ".ico");
		string[] Group(params string[] extensions) =>
			files.Where(path => extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase)).ToArray();
		var sources = Group(".cpp", ".cc", ".cxx", ".c");
		if (sources.Length == 0) throw new InvalidDataException($"Project.yaml: no C or C++ sources selected for '{Name}'.");
		return new NativeFiles(sources, Group(".h", ".hpp", ".inl", ".hxx"), Group(".rc"), Group(".ico"));
	}
}

internal sealed record NativeFiles(string[] Sources, string[] Headers, string[] Resources, string[] Icons);
