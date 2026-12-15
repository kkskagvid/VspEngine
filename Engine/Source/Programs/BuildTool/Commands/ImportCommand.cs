namespace BuildTool;

internal sealed class ImportCommand : IBuildCommand
{
	public string Name => "import";

	public void Execute(BuildContext context)
	{
		var result = SourceImporter.Import(context.Assets, context.Options.DryRun,
			context.Options.Verbose ? context.Log.WriteLine : null);
		if (!result.Success) throw new IOException(result.ErrorText);
		context.Log.WriteLine($"Import finished. {result.Created} created, {result.Updated} updated, {result.Unchanged} unchanged.");
	}
}
