using Vsp.Shared;

namespace BuildTool;

internal sealed record BuildManifest(string Root, string Name, string Platform, string Configuration,
	string Compiler, string MemoryBackend, string Standard, int WarningLevel, bool WarningsAsErrors,
	string DebugOptimization, string ReleaseOptimization, bool EngineRuntime, string? Startup,
	Dictionary<string, NativeProject> Native, Dictionary<string, ManagedSelection> Managed)
{
	public const string FileName = "Project.yaml";

	public string Optimization(string configuration) => configuration == "Debug" ? DebugOptimization : ReleaseOptimization;
	public string[] CompilerFlags(string configuration) =>
		["/utf-8", "/permissive-", "/W" + WarningLevel, WarningsAsErrors ? "/WX" : "/WX-",
			Optimization(configuration), configuration == "Debug" ? "/D_DEBUG" : "/DNDEBUG"];

	public static string ObjectDirectory(string root, string configuration, BuildOptions options) =>
		Path.Combine(root, "Engine", "Intermediate", "Object", configuration + "_" + options.Platform, options.Compiler, options.MemoryBackend);

	public NativeFiles Scan(NativeProject project, string backend)
	{
		if (!EngineRuntime || project.Name != "Core") return project.Scan();
		string unused = backend == "Portable" ? "TbbMalloc" : "Portable";
		var selection = project.Selection;
		return (project with { Selection = selection with
		{
			Exclude = [.. selection.Exclude, $"Src/Memory/{unused}MemoryBackend.cpp"]
		} }).Scan();
	}

	public IEnumerable<ManagedProject> ManagedProjects() =>
		Managed.Values.SelectMany(group => group.Scan()).DistinctBy(project => project.FilePath, StringComparer.OrdinalIgnoreCase);

	public static BuildManifest Load(string root)
	{
		string path = Path.Combine(root, FileName);
		if (!YamlParser.TryParse(File.ReadAllText(path), out var yaml, out string error))
			throw new InvalidDataException($"{path}: {error}");
		try { return Read(root, yaml); }
		catch (InvalidDataException ex) { throw new InvalidDataException($"{path}: {ex.Message}", ex); }
	}

	private static BuildManifest Read(string root, YamlNode yaml)
	{
		CheckKeys(yaml, "root", "name", "platform", "configuration", "compiler", "memoryBackend", "optimization",
			"standard", "warningLevel", "warningsAsErrors", "defines", "includeDirectories", "startup", "engineRuntime", "native", "managed");
		string name = ValidName(Text(yaml, "name", new DirectoryInfo(root).Name));
		string platform = Choice(yaml, "platform", "x64", "x86");
		string configuration = Choice(yaml, "configuration", "Debug", "Release");
		string compiler = Choice(yaml, "compiler", "cl", "clang-cl");
		string backend = Choice(yaml, "memoryBackend", "TbbMalloc", "Portable");
		string standard = Choice(yaml, "standard", "c++20", "c++17", "c++latest");
		int warnings = int.Parse(Choice(yaml, "warningLevel", "3", "0", "1", "2", "4"));
		var optimization = yaml.GetMember("optimization");
		if (optimization?.IsMapping == true) CheckKeys(optimization, "optimization", "Debug", "Release");
		string Optimize(string config)
		{
			var value = optimization?.IsMapping == true ? optimization.GetMember(config) : optimization;
			string setting = value == null ? config == "Debug" ? "disabled" : "speed" : Scalar(value, "optimization");
			return setting switch
			{
				"disabled" => "/Od", "size" => "/O1", "speed" => "/O2",
				_ => throw new InvalidDataException("optimization must be disabled, size or speed.")
			};
		}

		string Resolve(string value) => PathUtilities.Normalize(Path.GetFullPath(value, root));
		string Library(string value) => value.IndexOfAny(['/', '\\']) >= 0 ? Resolve(value) : value;
		SourceSelection Selection(YamlNode node)
		{
			string directory = Resolve(Text(node, "directory", "."));
			if (!PathUtilities.Within(root, directory)) throw new InvalidDataException($"Directory outside the project: {directory}");
			string[] include = node.GetMember("include") == null ? ["."] : Strings(node, "include");
			if (include.Length == 0) throw new InvalidDataException("include must select at least one file or directory.");
			return new SourceSelection(root, directory, include, Strings(node, "exclude"));
		}

		string[] includes = Strings(yaml, "includeDirectories").Select(Resolve).ToArray();
		string[] defines = Strings(yaml, "defines");
		var native = new Dictionary<string, NativeProject>(StringComparer.OrdinalIgnoreCase);
		foreach (var (target, node) in Entries(yaml, "native"))
		{
			ValidName(target);
			CheckKeys(node, target, "folder", "type", "directory", "include", "exclude", "includeDirectories", "defines",
				"dependencies", "libraries", "debugLibraries", "releaseLibraries", "wholeArchive", "copy");
			string type = Choice(node, "type", "console", "windows", "static", "dll");
			var project = new NativeProject(target, Text(node, "folder", "Native"), type, Selection(node),
				[.. Strings(node, "includeDirectories").Select(Resolve), .. includes],
				[.. defines, .. Strings(node, "defines")], Strings(node, "dependencies"),
				Strings(node, "libraries").Select(Library).ToArray(), Strings(node, "debugLibraries").Select(Library).ToArray(),
				Strings(node, "releaseLibraries").Select(Library).ToArray(), Strings(node, "wholeArchive"),
				Strings(node, "copy").Select(Resolve).ToArray());
			if (!native.TryAdd(target, project)) throw new InvalidDataException($"Duplicate target '{target}'.");
		}
		Dictionary<string, ManagedSelection> managed = new(StringComparer.OrdinalIgnoreCase);
		foreach (var (folder, node) in Entries(yaml, "managed"))
		{
			CheckKeys(node, folder, "type", "directory", "include", "exclude");
			string type = Choice(node, "type", "projects", "console", "library");
			if (type != "projects") ValidName(folder);
			if (!managed.TryAdd(folder, new ManagedSelection(folder, type, Selection(node))) || native.ContainsKey(folder))
				throw new InvalidDataException($"Duplicate target '{folder}'.");
		}
		if (native.Count + managed.Count == 0) throw new InvalidDataException("Provide native targets or managed project selections.");
		string? startup = yaml.GetMember("startup") is { } value ? Scalar(value, "startup") : native.Keys.FirstOrDefault();
		if (startup != null && !native.ContainsKey(startup)) throw new InvalidDataException($"Unknown startup target '{startup}'.");
		foreach (var project in native.Values)
		{
			foreach (string dependency in project.Dependencies)
				if (!native.ContainsKey(dependency)) throw new InvalidDataException($"{project.Name}: unknown dependency '{dependency}'.");
			foreach (string library in project.WholeArchive)
				if (!project.Dependencies.Contains(library) || native[library].Type != "static")
					throw new InvalidDataException($"{project.Name}: wholeArchive requires a static dependency '{library}'.");
		}
		return new(root, name, platform, configuration, compiler, backend, standard, warnings, Boolean(yaml, "warningsAsErrors"),
			Optimize("Debug"), Optimize("Release"), Boolean(yaml, "engineRuntime"), startup, native, managed);
	}

	private static string ValidName(string name) => name is "." or ".." || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
		? throw new InvalidDataException($"Invalid project name '{name}'.") : name;

	private static IEnumerable<KeyValuePair<string, YamlNode>> Entries(YamlNode node, string key)
	{
		var member = node.GetMember(key);
		if (member == null) return [];
		if (!member.IsMapping) throw new InvalidDataException($"{key} must be a mapping.");
		return member.Members;
	}

	private static void CheckKeys(YamlNode node, string name, params string[] keys)
	{
		if (!node.IsMapping) throw new InvalidDataException($"{name} must be a mapping.");
		foreach (var (key, _) in node.Members)
			if (!keys.Contains(key)) throw new InvalidDataException($"Unknown setting '{key}' in {name}.");
	}

	private static string Scalar(YamlNode node, string key) => node.IsScalar && !string.IsNullOrWhiteSpace(node.Scalar)
		? node.Scalar : throw new InvalidDataException($"{key} requires a non-empty value.");

	private static string Text(YamlNode node, string key, string fallback) =>
		node.GetMember(key) is { } value ? Scalar(value, key) : fallback;

	private static string Choice(YamlNode node, string key, params string[] choices)
	{
		string value = Text(node, key, choices[0]);
		return choices.FirstOrDefault(item => item.Equals(value, StringComparison.OrdinalIgnoreCase))
			?? throw new InvalidDataException($"{key} must be one of {string.Join(", ", choices)}.");
	}

	private static bool Boolean(YamlNode node, string key) => bool.TryParse(Text(node, key, "false"), out bool result)
		? result : throw new InvalidDataException($"{key} must be true or false.");

	private static string[] Strings(YamlNode node, string key)
	{
		var value = node.GetMember(key);
		if (value == null) return [];
		if (value.IsSequence) return value.Items.Select(item => Scalar(item, key)).ToArray();
		return [Scalar(value, key)];
	}
}
