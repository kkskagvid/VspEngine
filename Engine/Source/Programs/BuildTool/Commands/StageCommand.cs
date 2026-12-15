namespace BuildTool;

internal sealed class StageCommand(IReadOnlyList<IStagingStep> steps) : IBuildCommand
{
	public string Name => "stage";

	public void Execute(BuildContext context)
	{
		context.Log.WriteLine($"Staging '{context.Binaries}' into '{context.RunDirectory}'.");
		if (context.Options.DryRun) return;
		if (!Directory.Exists(context.Binaries)) throw new DirectoryNotFoundException(context.Binaries);
		Directory.CreateDirectory(context.RunDirectory);
		foreach (var step in steps) step.Stage(context);
	}
}
