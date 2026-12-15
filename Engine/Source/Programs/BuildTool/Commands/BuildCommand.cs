namespace BuildTool;

internal sealed class BuildCommand(IBuildCommand compile, IBuildCommand stage, IBuildCommand shaders)
	: CompositeCommand("build")
{
	protected override IEnumerable<IBuildCommand> Steps(BuildOptions options)
	{
		yield return compile;
		yield return stage;
		if (!options.SkipShaders) yield return shaders;
	}
}
