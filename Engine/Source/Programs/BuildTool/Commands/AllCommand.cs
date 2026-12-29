namespace BuildTool;

internal sealed class AllCommand(IBuildCommand build, IBuildCommand pack)
	: CompositeCommand("all")
{
	protected override IEnumerable<IBuildCommand> Steps(BuildOptions options) => [build, pack];
}
