namespace BuildTool;

internal sealed class PackCommand : IBuildCommand
{
	public string Name => "pack";

	public void Execute(BuildContext context)
	{
		string? output = context.Options.Command == Name ? context.Options.Output : null;
		var result = Packager.Pack(context.RunDirectory, context.Project?.FilePath ?? "", output,
			context.Options.DryRun, context.Log.WriteLine);
		if (!result.Success) throw new IOException(result.ErrorText);
		context.Log.WriteLine($"Package contains {result.FileCount} files in '{result.OutputDirectory}'.");
	}
}
