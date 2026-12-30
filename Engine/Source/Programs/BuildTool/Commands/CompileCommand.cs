using System.Xml.Linq;

namespace BuildTool;

internal sealed class CompileCommand(IProcessRunner runner) : IBuildCommand
{
	public string Name => "compile";

	public void Execute(BuildContext context)
	{
		var options = context.Options;
		context.Log.WriteLine($"Building '{options.Target ?? context.Root}' for {options.Configuration} {options.Platform}.");
		var manifest = options.Manifest!;
		string root = manifest.Root;
		var native = manifest.Native;
		var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		var visiting = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		List<NativeProject> needed = [];
		void Include(NativeProject project)
		{
			if (visited.Contains(project.Name)) return;
			if (!visiting.Add(project.Name)) throw new InvalidDataException($"Project.yaml: dependency cycle involving '{project.Name}'.");
			foreach (string dependency in project.Dependencies) Include(native[dependency]);
			visiting.Remove(project.Name);
			visited.Add(project.Name);
			needed.Add(project);
		}

		List<ManagedProject> managed = [];
		if (options.Target == null)
		{
			foreach (var project in native.Values) Include(project);
			managed.AddRange(manifest.ManagedProjects());
		}
		else if (native.TryGetValue(options.Target, out var selected)) Include(selected);
		else if (manifest.Managed.TryGetValue(options.Target, out var group)) managed.AddRange(group.Scan());
		else
		{
			foreach (string path in Projects(Path.GetFullPath(options.Target)))
			{
				var generated = manifest.Managed.Values.FirstOrDefault(item =>
					item.Type != "projects" && PathUtilities.IsSamePath(path, item.ProjectPath));
				if (generated != null)
				{
					managed.AddRange(generated.Scan());
					continue;
				}
				if (!File.Exists(path)) throw new FileNotFoundException($"Project does not exist: {path}");
				switch (Path.GetExtension(path).ToLowerInvariant())
				{
					case ".csproj":
						managed.Add(new ManagedProject("Managed", path));
						break;
					case ".vcxproj" when native.TryGetValue(Path.GetFileNameWithoutExtension(path), out var project) && project.Matches(path):
						Include(project);
						break;
					default:
						throw new ArgumentException($"Unknown build target '{path}'.");
				}
			}
		}

		var plan = needed.Select(project => (Project: project, Files: manifest.Scan(project, options.MemoryBackend))).ToArray();
		string optimization = manifest.Optimization(options.Configuration);
		context.Log.WriteLine($"Project.yaml: {options.Compiler} {optimization}, {plan.Length} native targets, {managed.Count} managed projects.");
		if (options.DryRun)
		{
			foreach (var (project, files) in plan)
				foreach (string file in files.Sources.Concat(files.Resources)) context.Log.WriteLine($"  {project.Name}: {file}");
			foreach (var project in managed)
			{
				context.Log.WriteLine($"  dotnet build {project.FilePath}");
				foreach (string file in project.Sources ?? []) context.Log.WriteLine($"    {file}");
			}
			return;
		}
		if (plan.Length > 0)
		{
			var compiler = new NativeCompiler(context, manifest, WindowsToolchain.Locate(options.Compiler, options.Platform, runner), runner);
			foreach (var (project, files) in plan) compiler.Compile(project, files);
		}
		foreach (var project in managed)
		{
			project.Write(manifest, options.Platform);
			string path = project.FilePath;
			List<string> arguments = ["build", "--configuration", options.Configuration, "--nologo", "--disable-build-servers",
				$"-p:PlatformTarget={options.Platform}", $"-p:Optimize={optimization != "/Od"}",
				"-p:VspBuildTool=true", "-p:NuGetAudit=false", "-p:UseSharedCompilation=false"];
			if (options.Clean) arguments.Add("--no-incremental");
			if (Path.GetFileName(path).Equals("BuildTool.csproj", StringComparison.OrdinalIgnoreCase)
				&& PathUtilities.IsSamePath(AppContext.BaseDirectory, context.Binaries))
				arguments.Add("-p:BuildToolOutput=" + Path.Combine(root, "Engine", "Intermediate", "BuildTool", options.Configuration));
			arguments.Add(path);
			runner.Run(new ProcessRequest("dotnet", arguments, root, BuildLog: context.Log, Verbose: options.Verbose)).EnsureSuccess("dotnet");
		}
	}

	private static string[] Projects(string target)
	{
		if (!target.EndsWith(".slnx", StringComparison.OrdinalIgnoreCase)) return [target];
		var projects = XDocument.Load(target).Descendants("Project")
			.Select(element => Path.GetFullPath((string?)element.Attribute("Path") ??
				throw new InvalidDataException($"Missing project path in {target}."), Path.GetDirectoryName(target)!)).ToArray();
		if (projects.Length == 0) throw new InvalidDataException($"No projects in {target}.");
		return projects;
	}
}
