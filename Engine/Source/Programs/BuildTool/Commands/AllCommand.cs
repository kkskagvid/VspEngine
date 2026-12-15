namespace BuildTool;

internal sealed class AllCommand(IBuildCommand import, IBuildCommand build, IBuildCommand pack)
	: CompositeCommand("all")
{
	protected override IEnumerable<IBuildCommand> Steps(BuildOptions options) => [import, build, pack];
}
