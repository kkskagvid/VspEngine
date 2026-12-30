namespace BuildTool;

internal static class BuildContextResolver
{
	public static BuildContext Resolve(BuildOptions options, TextWriter log)
	{
		string? root = options.Root ?? FindRoot(AppContext.BaseDirectory);
		string binaries = root == null ? AppContext.BaseDirectory : Path.Combine(root, "Engine", "Binaries", options.Configuration);
		// For pack, --output names the package. For all, it names the staged run.
		string run = options.Command == "pack" ? binaries : options.Output ?? binaries;
		string assembly = root == null ? run : Path.Combine(root, "Assembly");
		var project = LoadProject(options, assembly);
		string assets = options.Assets ?? (project == null
			? Path.Combine(assembly, "Assets")
			: Path.GetFullPath(project.AssetDirectory, project.SourceRootDirectory));
		string source = options.ShaderSource ?? Path.GetFullPath(project?.ShaderSourceDirectory ?? "Shaders", assets);
		string compiler = options.ShaderCompiler ?? Path.Combine(binaries, "HLSLCC.exe");
		return new BuildContext(options, root, binaries, run, assets, source, compiler, project, log);
	}

	private static ProjectDescriptor? LoadProject(BuildOptions options, string assembly)
	{
		string? path = options.Project;
		if (path == null)
		{
			if (options.Command is "shaders" or "compile" or "generate" || options.Manifest is { EngineRuntime: false }) return null;
			path = Path.Combine(assembly, ProjectDescriptor.ProjectDirectoryName, ProjectDescriptor.ConfigFileName);
			if (!File.Exists(path)) return null;
		}
		if (!ProjectDescriptor.TryLoad(path, out var project, out string error)) throw new InvalidDataException(error);
		return project;
	}

	public static string? FindRoot(string path)
	{
		for (var directory = new DirectoryInfo(path); directory != null; directory = directory.Parent)
			if (File.Exists(Path.Combine(directory.FullName, BuildManifest.FileName)))
				return directory.FullName;
		return null;
	}
}
