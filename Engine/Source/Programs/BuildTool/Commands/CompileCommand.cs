namespace BuildTool;

internal sealed class CompileCommand(MSBuildLocator locator, IProcessRunner runner) : IBuildCommand
{
	public string Name => "compile";

	public void Execute(BuildContext context)
	{
		string root = context.Root ?? throw new ArgumentException("Pass --root to locate VspEngine.slnx.");
		var options = context.Options;
		string solution = options.Target ?? Path.Combine(root, "VspEngine.slnx");
		string platform = solution.EndsWith(".slnx", StringComparison.OrdinalIgnoreCase)
			&& !PathUtilities.IsSamePath(solution, Path.Combine(root, "VspEngine.slnx")) ? "Any CPU" : "x64";
		context.Log.WriteLine($"Building '{solution}' for {options.Configuration} {platform}.");
		if (options.DryRun) return;

		string executable = options.MSBuild ?? locator.Locate();
		// Nested builds must leave the running tool unlocked.
		string toolOutput = PathUtilities.IsSamePath(AppContext.BaseDirectory, context.Binaries)
			? Path.Combine(root, "Engine", "Intermediate", "BuildTool", options.Configuration)
			: context.Binaries;
		context.Log.WriteLine($"BuildTool compile -> {executable}");
		runner.Run(new ProcessRequest(executable, [
			solution, "/restore", "/m:4", "/nr:false", "/p:VspBuildTool=true", "/p:NuGetAudit=false", "/nologo", "/v:minimal",
			options.Clean ? "/t:Rebuild" : "/t:Build", $"/p:Configuration={options.Configuration}", $"/p:Platform={platform}",
			.. options.CompilerArguments, $"/p:BuildToolOutput={toolOutput}"
		])).EnsureSuccess(executable);
	}
}
