namespace BuildTool;

internal sealed record WindowsToolchain(string Compiler, string Librarian, string Linker, string ResourceCompiler,
	string[] Includes, string[] Libraries)
{
	public static WindowsToolchain Locate(string compiler, string platform, IProcessRunner runner)
	{
		string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
		string finder = Path.Combine(programFiles, "Microsoft Visual Studio", "Installer", "vswhere.exe");
		string? vs = Environment.GetEnvironmentVariable("VSINSTALLDIR");
		if (string.IsNullOrEmpty(vs))
		{
			var result = runner.Run(new ProcessRequest(finder, ["-latest", "-products", "*", "-requires",
				"Microsoft.VisualStudio.Component.VC.Tools.x86.x64", "-property", "installationPath"], CaptureOutput: true));
			result.EnsureSuccess(finder);
			vs = result.Output.Trim();
			if (vs.Length == 0) throw new FileNotFoundException("Install the Visual Studio x64 C++ tools.");
		}

		string vc = Path.Combine(vs, "VC");
		string tools = Environment.GetEnvironmentVariable("VCToolsInstallDir") ??
			Path.Combine(vc, "Tools", "MSVC", File.ReadAllText(Path.Combine(vc, "Auxiliary", "Build", "Microsoft.VCToolsVersion.default.txt")).Trim());
		string bin = Path.Combine(tools, "bin", "Hostx64", platform);
		string sdk = Environment.GetEnvironmentVariable("WindowsSdkDir") ?? Path.Combine(programFiles, "Windows Kits", "10");
		string? version = Environment.GetEnvironmentVariable("WindowsSDKVersion")?.TrimEnd('\\', '/');
		version ??= Directory.EnumerateDirectories(Path.Combine(sdk, "Lib")).Select(Path.GetFileName)
			.Where(v => Version.TryParse(v, out _) && File.Exists(Path.Combine(sdk, "bin", v!, "x64", "rc.exe"))
				&& File.Exists(Path.Combine(sdk, "Lib", v!, "um", platform, "kernel32.lib")))
			.OrderByDescending(v => Version.Parse(v!)).FirstOrDefault();
		if (version == null) throw new FileNotFoundException($"Install the Windows SDK with {platform} libraries.");
		string include = Path.Combine(sdk, "Include", version);
		string lib = Path.Combine(sdk, "Lib", version);

		string driver = Path.Combine(bin, "cl.exe");
		if (compiler == "clang-cl")
		{
			string[] search = [Path.Combine(vc, "Tools", "Llvm", "x64", "bin"),
				Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "LLVM", "bin"),
				.. (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)];
			driver = search.Select(dir => Path.Combine(dir.Trim('"'), "clang-cl.exe")).FirstOrDefault(File.Exists)
				?? throw new FileNotFoundException("Install clang-cl.exe with Visual Studio or add it to PATH.");
		}
		return new(driver, Path.Combine(bin, "lib.exe"), Path.Combine(bin, "link.exe"),
			Path.Combine(sdk, "bin", version, "x64", "rc.exe"),
			[Path.Combine(tools, "include"), Path.Combine(include, "ucrt"), Path.Combine(include, "shared"),
				Path.Combine(include, "um"), Path.Combine(include, "winrt")],
			[Path.Combine(tools, "lib", platform), Path.Combine(lib, "ucrt", platform), Path.Combine(lib, "um", platform)]);
	}
}
