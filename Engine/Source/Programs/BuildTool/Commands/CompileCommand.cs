namespace BuildTool;

internal sealed class CompileCommand(MSBuildLocator locator, IProcessRunner runner) : IBuildCommand
{
	public string Name => "compile";

	public void Execute(BuildContext context)
	{
		string root = context.Root ?? throw new ArgumentException("Pass --root to locate VspEngine.slnx.");
		var options = context.Options;
		string solution = Path.Combine(root, "VspEngine.slnx");
		context.Log.WriteLine($"Building '{solution}' for {options.Configuration} x64.");
		if (options.DryRun) return;

		string executable = options.MSBuild ?? locator.Locate();
		// Nested builds must leave the running tool unlocked.
		string toolOutput = Path.Combine(root, "Engine", "Intermediate", "BuildTool", options.Configuration);
		runner.Run(new ProcessRequest(executable, [
			solution, "/restore", "/m", "/nologo", "/v:minimal",
			options.Clean ? "/t:Rebuild" : "/t:Build", $"/p:Configuration={options.Configuration}", "/p:Platform=x64",
			$"/p:VspSkipShaderCompilation={options.SkipShaders}", $"/p:BuildToolOutput={toolOutput}"
		])).EnsureSuccess(executable);
	}
}
