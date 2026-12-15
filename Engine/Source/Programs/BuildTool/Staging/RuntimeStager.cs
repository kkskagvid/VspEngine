namespace BuildTool;

internal sealed class RuntimeStager(IProcessRunner runner) : IStagingStep
{
	public void Stage(BuildContext context)
	{
		if (context.Root is not { } root) return;
		runner.Run(new ProcessRequest("powershell.exe", [
			"-NoProfile", "-ExecutionPolicy", "Bypass", "-File",
			Path.Combine(root, "Engine", "Tools", "Build", "StageRuntime.ps1"),
			"-RepositoryRoot", root, "-RunDirectory", context.RunDirectory, "-Configuration", context.Options.Configuration
		])).EnsureSuccess("powershell.exe");
	}
}
