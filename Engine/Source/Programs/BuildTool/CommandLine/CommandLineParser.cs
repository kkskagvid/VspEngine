namespace BuildTool;

internal static class CommandLineParser
{
	public const string Usage = """
		BuildTool [stage|shaders|import|compile|build|pack|all|list] [options]
		  --root DIR --config Debug|Release --platform x64 --output DIR
		  --shaders --shader-source DIR|FILE --hlslcc FILE
		  compile --target PROJECT [-- MSBUILD_ARGS] | shaders --shader-source FILE [-- HLSLCC_ARGS]
		  --project FILE --assets DIR|FILE [--metadata-stdin] [--scene-stdin] --msbuild FILE --runtime-source DIR
		  --build --no-shaders --clean --list --dry-run --verbose --help
		""";

	public static BuildOptions Parse(string[] args)
	{
		int index = 0;
		string command = args.Length > 0 && !args[0].StartsWith('-') ? args[index++].ToLowerInvariant() : "stage";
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
				case "--shader-source": case "--hlslcc": case "--msbuild": case "--assets": case "--runtime-source":
					string value = pair.Length == 2 ? pair[1] : ++index < args.Length ? args[index] : "";
					if (string.IsNullOrWhiteSpace(value) || value.StartsWith("--"))
						throw new ArgumentException($"Missing value for {key}.");
					values[key] = value;
					break;
				default: throw new ArgumentException($"Unknown option '{key}'.");
			}
		}

		string? OptionPath(string name) => values.TryGetValue(name, out var path) ? Path.GetFullPath(path) : null;
		string configuration = values.GetValueOrDefault("--config", "Debug").ToLowerInvariant() switch
		{
			"debug" => "Debug",
			"release" => "Release",
			_ => throw new ArgumentException("Use Debug or Release for --config.")
		};
		if (!values.GetValueOrDefault("--platform", "x64").Equals("x64", StringComparison.OrdinalIgnoreCase))
			throw new ArgumentException("Only x64 is supported.");

		return new BuildOptions
		{
			Command = command,
			Target = OptionPath("--target"),
			CompilerArguments = index < args.Length ? args[(index + 1)..] : [],
			Configuration = configuration,
			Root = OptionPath("--root"),
			Output = OptionPath("--output"),
			Project = OptionPath("--project"),
			Assets = OptionPath("--assets"),
			ShaderSource = OptionPath("--shader-source"),
			ShaderCompiler = OptionPath("--hlslcc"),
			MSBuild = OptionPath("--msbuild"),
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
