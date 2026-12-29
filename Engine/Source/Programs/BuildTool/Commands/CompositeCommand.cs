namespace BuildTool;

internal abstract class CompositeCommand(string name) : IBuildCommand
{
	public string Name => name;

	protected abstract IEnumerable<IBuildCommand> Steps(BuildOptions options);

	public void Execute(BuildContext context)
	{
		// A failed step throws, so downstream stages never consume incomplete outputs.
		foreach (var step in Steps(context.Options))
		{
			context.Log.WriteLine($"BuildTool {Name} -> {step.Name}");
			step.Execute(context);
		}
	}
}
