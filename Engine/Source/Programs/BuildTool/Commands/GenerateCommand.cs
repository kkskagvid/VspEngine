using System.Xml.Linq;

namespace BuildTool;

internal sealed class GenerateCommand : IBuildCommand
{
	private static readonly XNamespace Ms = "http://schemas.microsoft.com/developer/msbuild/2003";
	private static readonly string[] Configurations = ["Debug", "Release"];
	public string Name => "generate";

	public void Execute(BuildContext context)
	{
		var manifest = context.Options.Manifest!;
		string root = manifest.Root;
		var options = context.Options;
		string output = options.Output ?? Path.Combine(root, "Engine", "Intermediate", "VisualStudio");
		string path = Path.Combine(output, manifest.Name + ".slnx");
		if (PathUtilities.IsSamePath(output, root))
			throw new ArgumentException("Choose a separate output directory to preserve the source solution.");
		context.Log.WriteLine($"Generating Visual Studio solution '{path}'.");
		var native = manifest.Native.Values.OrderByDescending(p => p.Name.Equals(manifest.Startup, StringComparison.OrdinalIgnoreCase))
			.Select(project => (Project: project, Files: manifest.Scan(project, options.MemoryBackend))).ToArray();
		var managed = manifest.ManagedProjects().ToArray();
		if (native.Any(item => PathUtilities.IsSamePath(output, item.Project.Selection.Directory)))
			throw new ArgumentException("Choose a separate output directory to preserve the source projects.");
		if (options.DryRun) return;

		var solution = new XElement("Solution", new XElement("Configurations", new XElement("Platform", new XAttribute("Name", options.Platform))));
		var folders = new Dictionary<string, XElement>();
		void Add(string folder, XElement project)
		{
			if (!folders.TryGetValue(folder, out var group))
			{
				group = new XElement("Folder", new XAttribute("Name", "/" + folder + "/"));
				folders.Add(folder, group);
				solution.Add(group);
			}
			group.Add(project);
		}

		Directory.CreateDirectory(output);
		foreach (var (project, files) in native)
		{
			string file = project.Name + ".vcxproj";
			string id = project.Id.ToString();
			var entry = new XElement("Project", new XAttribute("Path", file), new XAttribute("Id", id));
			// Only one IDE build may write the shared runtime. The startup project drives the complete build.
			bool full = project.Name.Equals(manifest.Startup, StringComparison.OrdinalIgnoreCase);
			if (options.Platform == "x86") entry.Add(new XElement("Platform", new XAttribute("Project", "Win32")));
			if (!full) entry.Add(new XElement("Build", new XAttribute("Project", false)));
			Add(project.Folder, entry);
			WriteProject(project, files, options, manifest, output, file, id, full);
		}
		foreach (var project in managed)
		{
			project.Write(manifest, options.Platform);
			Add(project.Folder, new XElement("Project", new XAttribute("Path", Path.GetRelativePath(output, project.FilePath).Replace('\\', '/')),
				new XElement("Platform", new XAttribute("Project", options.Platform)), native.Length > 0 ? new XElement("Build", new XAttribute("Project", false)) : null));
		}
		solution.Save(path);
	}

	private static void WriteProject(NativeProject target, NativeFiles files, BuildOptions options,
		BuildManifest manifest, string output, string file, string id, bool full)
	{
		string root = manifest.Root;
		string platform = options.Platform == "x86" ? "Win32" : "x64";
		string Relative(string path) => Path.GetRelativePath(output, path);
		string tool = typeof(GenerateCommand).Assembly.Location;
		string command = $"dotnet \"{tool}\" {(full ? "build" : "compile")} --root \"{root}\" --config $(Configuration)" +
			(options.Compiler != manifest.Compiler ? $" --compiler {options.Compiler}" : "") +
			(options.MemoryBackend != manifest.MemoryBackend ? $" --memory-backend {options.MemoryBackend}" : "") +
			(options.Platform != manifest.Platform ? $" --platform {options.Platform}" : "") +
			(full ? "" : $" --target \"$(ProjectPath)\"");
		var project = new XElement(Ms + "Project", new XAttribute("DefaultTargets", "Build"),
			new XElement(Ms + "ItemGroup", new XAttribute("Label", "ProjectConfigurations"),
				Configurations.Select(config => new XElement(Ms + "ProjectConfiguration", new XAttribute("Include", config + "|" + platform),
					new XElement(Ms + "Configuration", config), new XElement(Ms + "Platform", platform)))),
			new XElement(Ms + "PropertyGroup", new XAttribute("Label", "Globals"),
				new XElement(Ms + "ProjectGuid", "{" + id + "}"), new XElement(Ms + "Keyword", "MakeFileProj"),
				new XElement(Ms + "RootNamespace", target.Name), new XElement(Ms + "WindowsTargetPlatformVersion", "10.0")),
			Import("Microsoft.Cpp.Default.props"),
			new XElement(Ms + "PropertyGroup", new XAttribute("Label", "Configuration"),
				new XElement(Ms + "ConfigurationType", "Makefile"), new XElement(Ms + "PlatformToolset", "v145")),
			Import("Microsoft.Cpp.props"));

		foreach (string config in Configurations)
		{
			string run = Path.Combine(root, "Engine", "Binaries", config);
			string work = BuildManifest.ObjectDirectory(root, config, options);
			string binaries = target.Extension == ".lib" ? Path.Combine(work, "lib") : run;
			project.Add(new XElement(Ms + "PropertyGroup", new XAttribute("Condition", $"'$(Configuration)|$(Platform)'=='{config}|{platform}'"),
				new XElement(Ms + "OutDir", binaries + "\\"), new XElement(Ms + "IntDir", Path.Combine(work, target.Name) + "\\"),
				new XElement(Ms + "NMakeBuildCommandLine", command), new XElement(Ms + "NMakeReBuildCommandLine", command + " --clean"),
				new XElement(Ms + "NMakeOutput", Path.Combine(binaries, target.Name + target.Extension)),
				new XElement(Ms + "NMakeIncludeSearchPath", string.Join(';', target.Includes) + ";$(IncludePath)"),
				new XElement(Ms + "NMakePreprocessorDefinitions", string.Join(';', target.Definitions.Append(config == "Debug" ? "_DEBUG" : "NDEBUG"))),
				new XElement(Ms + "AdditionalOptions", "/std:" + manifest.Standard + " " + string.Join(' ', manifest.CompilerFlags(config))),
				new XElement(Ms + "LocalDebuggerWorkingDirectory", run), new XElement(Ms + "DebuggerFlavor", "WindowsLocalDebugger")));
		}
		var items = new XElement(Ms + "ItemGroup");
		var filters = new XElement(Ms + "Project");
		void Group(string type, string name, IEnumerable<string> paths)
		{
			var files = paths.Select(Relative).ToArray();
			if (files.Length == 0) return;
			filters.Add(new XElement(Ms + "ItemGroup", new XElement(Ms + "Filter", new XAttribute("Include", name))));
			var group = new XElement(Ms + "ItemGroup");
			foreach (string item in files)
			{
				items.Add(new XElement(Ms + type, new XAttribute("Include", item)));
				group.Add(new XElement(Ms + type, new XAttribute("Include", item), new XElement(Ms + "Filter", name)));
			}
			filters.Add(group);
		}
		Group("ClCompile", "Source Files", files.Sources);
		Group("ClInclude", "Header Files", files.Headers);
		Group("ResourceCompile", "Resource Files", files.Resources);
		Group("Image", "Icons", files.Icons);
		project.Add(items, Import("Microsoft.Cpp.targets"));
		project.Save(Path.Combine(output, file));
		filters.Save(Path.Combine(output, file + ".filters"));
	}

	private static XElement Import(string name) =>
		new(Ms + "Import", new XAttribute("Project", @"$(VCTargetsPath)\" + name));
}
