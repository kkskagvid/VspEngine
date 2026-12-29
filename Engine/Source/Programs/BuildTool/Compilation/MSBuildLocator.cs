namespace BuildTool;

internal sealed class MSBuildLocator(IProcessRunner runner)
{
	public string Locate()
	{
		if (Environment.GetEnvironmentVariable("MSBUILD") is { Length: > 0 } path) return path;
		string finder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
			"Microsoft Visual Studio", "Installer", "vswhere.exe");
		if (!File.Exists(finder)) return "MSBuild.exe";
		var result = runner.Run(new ProcessRequest(finder,
			["-latest", "-products", "*", "-requires", "Microsoft.Component.MSBuild", "-property", "installationPath"],
			CaptureOutput: true));
		string directory = result.Output.Trim();
		return directory.Length > 0 ? Path.Combine(directory, "MSBuild", "Current", "Bin", "amd64", "MSBuild.exe") : "MSBuild.exe";
	}
}
