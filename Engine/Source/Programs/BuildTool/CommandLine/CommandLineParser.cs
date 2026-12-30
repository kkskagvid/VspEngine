namespace BuildTool;

internal static class CommandLineParser
{
	public const string Usage = """
		BuildTool [stage|shaders|import|compile|generate|build|pack|all|list] [options]
		  --root DIR --config Debug|Release --platform x64|x86 --output DIR
		  With Project.yaml in the current directory or an ancestor, the default command is compile.
		  --shaders --shader-source DIR|FILE --hlslcc FILE
		  compile [--target NAME|PROJECT|SOLUTION] [--compiler cl|clang-cl] [--memory-backend TbbMalloc|Portable]
		  generate [--output DIR] | shaders --shader-source FILE [-- HLSLCC_ARGS]
		  --project FILE --assets DIR|FILE [--metadata-stdin] [--scene-stdin] --runtime-source DIR
		  --build --no-shaders --clean --list --dry-run --verbose --help
		""";

	public static BuildOptions Parse(string[] args)
	{
		int index = 0;
		string command = args.Length > 0 && !args[0].StartsWith('-') ? args[index++].ToLowerInvariant() : "";
		var values = new Dictionary<string, string>();
		var flags = new HashSet<string>();
		for (; index < args.Length; index++)
		{
			string[] pair = args[index].Split('=', 2);
			string key = pair[0];
			if (key == "--") break;
			switch (key)
			{
				case "--shaders": case "--build": case "--list":
					command = key[2..];
					break;
				case "--metadata-stdin": case "--scene-stdin": case "--verbose": case "--dry-run": case "--no-shaders": case "--clean":
					flags.Add(key);
					break;
				case "--target": case "--root": case "--config": case "--platform": case "--output": case "--project":
				case "--shader-source": case "--hlslcc": case "--compiler": case "--memory-backend": case "--assets": case "--runtime-source":
					string value = pair.Length == 2 ? pair[1] : ++index < args.Length ? args[index] : "";
					if (string.IsNullOrWhiteSpace(value) || value.StartsWith("--"))
						throw new ArgumentException($"Missing value for {key}.");
					values[key] = value;
					break;
				default: throw new ArgumentException($"Unknown option '{key}'.");
			}
		}

		string? OptionPath(string name) => values.TryGetValue(name, out var path) ? Path.GetFullPath(path) : null;
		string? root = OptionPath("--root") ?? BuildContextResolver.FindRoot(Environment.CurrentDirectory);
		string? file = root == null ? null : Path.Combine(root, BuildManifest.FileName);
		if (command == "") command = File.Exists(file) ? "compile" : "stage";
		BuildManifest? manifest = null;
		if (command is "compile" or "generate" or "build" or "all")
		{
			if (!File.Exists(file)) throw new FileNotFoundException("No Project.yaml found. Run in a project directory or pass --root DIR.");
			manifest = BuildManifest.Load(root!);
		}
		string configuration = values.GetValueOrDefault("--config", manifest?.Configuration ?? "Debug").ToLowerInvariant() switch
		{
			"debug" => "Debug",
			"release" => "Release",
			_ => throw new ArgumentException("Use Debug or Release for --config.")
		};
		string platform = values.GetValueOrDefault("--platform", manifest?.Platform ?? "x64").ToLowerInvariant();
		if (platform is not ("x64" or "x86")) throw new ArgumentException("Use x64 or x86 for --platform.");
		if (platform != "x64" && manifest?.EngineRuntime == true)
			throw new InvalidDataException("Project.yaml: the engine runtime requires x64 libraries.");
		if (index < args.Length && command != "shaders")
			throw new ArgumentException("Only shaders accepts trailing arguments after --.");
		string compiler = values.GetValueOrDefault("--compiler", manifest?.Compiler ?? "cl").ToLowerInvariant();
		if (compiler is not ("cl" or "clang-cl")) throw new ArgumentException("Use cl or clang-cl for --compiler.");
		string backend = values.GetValueOrDefault("--memory-backend", manifest?.MemoryBackend ?? "TbbMalloc");
		if (backend is not ("TbbMalloc" or "Portable")) throw new ArgumentException("Use TbbMalloc or Portable for --memory-backend.");

		return new BuildOptions
		{
			Command = command,
			Target = values.GetValueOrDefault("--target"),
			CompilerArguments = index < args.Length ? args[(index + 1)..] : [],
			Configuration = configuration,
			Root = root,
			Platform = platform,
			Manifest = manifest,
			Output = OptionPath("--output"),
			Project = OptionPath("--project"),
			Assets = OptionPath("--assets"),
			ShaderSource = OptionPath("--shader-source"),
			ShaderCompiler = OptionPath("--hlslcc"),
			Compiler = compiler,
			MemoryBackend = backend,
			RuntimeSource = OptionPath("--runtime-source"),
			DryRun = flags.Contains("--dry-run"),
			Verbose = flags.Contains("--verbose"),
			MetadataStdin = flags.Contains("--metadata-stdin"),
			SceneStdin = flags.Contains("--scene-stdin"),
			Clean = flags.Contains("--clean"),
			SkipShaders = flags.Contains("--no-shaders")
		};
	}
}
