namespace BuildTool;

internal sealed class NativeCompiler(BuildContext context, BuildManifest manifest, WindowsToolchain tools, IProcessRunner runner)
{
	private readonly BuildOptions options = context.Options;
	private readonly string objects = BuildManifest.ObjectDirectory(manifest.Root, context.Options.Configuration, context.Options);

	public void Compile(NativeProject project, NativeFiles files)
	{
		string work = Path.Combine(objects, project.Name);
		string lib = Path.Combine(objects, "lib");
		Directory.CreateDirectory(work);
		Directory.CreateDirectory(lib);
		Directory.CreateDirectory(context.Binaries);
		bool debug = options.Configuration == "Debug";
		string[] flags = ["/nologo", "/c", "/Z7", debug ? "/MDd" : "/MD",
			.. options.Compiler == "clang-cl" ? new[] { options.Platform == "x86" ? "-m32" : "-m64" } : Array.Empty<string>(),
			.. manifest.CompilerFlags(options.Configuration),
			.. project.Definitions.Select(value => "/D" + value),
			.. project.Includes.Concat(tools.Includes).Select(path => "/I" + path)];
		string[] sources = files.Sources;
		context.Log.WriteLine($"Building {project.Name} ({sources.Length} sources) with {tools.Compiler}");
		string[] inputs = sources.Select((source, index) => Path.Combine(work, $"{index}_{Path.GetFileNameWithoutExtension(source)}.obj")).ToArray();
		try
		{
			Parallel.For(0, sources.Length, new ParallelOptions { MaxDegreeOfParallelism = Math.Min(8, Environment.ProcessorCount) },
				index =>
				{
					bool c = Path.GetExtension(sources[index]).Equals(".c", StringComparison.OrdinalIgnoreCase);
					Run(tools.Compiler, [.. flags, .. c ? new[] { "/TC", "/std:c11" } : new[] { "/TP", "/EHsc", "/std:" + manifest.Standard },
						"/Fo" + inputs[index], sources[index]], work);
				});
		}
		catch (AggregateException errors)
		{
			throw new IOException($"{project.Name}: {errors.InnerExceptions[0].Message}", errors);
		}

		foreach (string resource in files.Resources)
		{
			string res = Path.Combine(work, $"{inputs.Length}.res");
			Run(tools.ResourceCompiler, ["/nologo", .. project.Definitions.Select(value => "/d" + value),
				.. tools.Includes.SelectMany(path => new[] { "/i", path }), "/fo", res, resource], Path.GetDirectoryName(resource)!);
			inputs = [.. inputs, res];
		}

		if (project.Extension == ".lib")
		{
			Run(tools.Librarian, ["/nologo", .. inputs, "/OUT:" + Path.Combine(lib, project.Name + ".lib")], work);
			return;
		}

		string output = Path.Combine(context.Binaries, project.Name + project.Extension);
		var dependencies = project.Dependencies.Where(name => manifest.Native[name].Extension == ".lib")
			.Select(name => Path.Combine(lib, name + ".lib"));
		List<string> link = ["/NOLOGO", "/DEBUG", "/INCREMENTAL:NO", "/MACHINE:" + options.Platform, "/MANIFEST:EMBED",
			.. tools.Libraries.Select(path => "/LIBPATH:" + path), .. inputs, .. dependencies, .. project.Libraries,
			.. debug ? project.DebugLibraries : project.ReleaseLibraries,
			.. project.WholeArchive.Select(name => "/WHOLEARCHIVE:" + Path.Combine(lib, name + ".lib")),
			"kernel32.lib", "oleaut32.lib", "uuid.lib", "comdlg32.lib", "winspool.lib", "odbc32.lib", "odbccp32.lib"];
		bool tbb = manifest.EngineRuntime && options.MemoryBackend == "TbbMalloc" && project.Dependencies.Contains("Core");
		string allocator = Path.Combine(manifest.Root, "Engine", "Binaries", "oneTBB", debug ? "tbbmalloc_debug" : "tbbmalloc");
		if (tbb) link.Add(allocator + ".lib");
		if (manifest.Optimization(options.Configuration) != "/Od") link.AddRange(["/OPT:REF", "/OPT:ICF"]);
		if (project.Extension == ".dll")
			link.AddRange(["/DLL", "/IMPLIB:" + Path.Combine(lib, project.Name + ".lib")]);
		else link.Add(project.Type == "windows" ? "/SUBSYSTEM:WINDOWS" : "/SUBSYSTEM:CONSOLE");
		Run(tools.Linker, [.. link, "/OUT:" + output], work);

		void Stage(string path) => File.Copy(path, Path.Combine(context.Binaries, Path.GetFileName(path)), true);
		if (tbb) Stage(allocator + ".dll");
		foreach (string path in project.Copy)
		{
			if (Directory.Exists(path)) DirectoryCopier.CopyTree(path, Path.Combine(context.Binaries, Path.GetFileName(path)), context.Log);
			else Stage(path);
		}
	}

	private void Run(string executable, string[] arguments, string directory) =>
		// LINK invokes the SDK's resource compiler when embedding the application manifest.
		runner.Run(new ProcessRequest(executable, arguments, directory, BuildLog: context.Log, Verbose: options.Verbose,
			ToolDirectory: Path.GetDirectoryName(tools.ResourceCompiler))).EnsureSuccess(executable);
}
