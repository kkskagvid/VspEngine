namespace BuildTool;

internal sealed class BuildCommand(IBuildCommand import, IBuildCommand compile, IBuildCommand stage, IBuildCommand shaders)
	: CompositeCommand("build")
{
	protected override IEnumerable<IBuildCommand> Steps(BuildOptions options)
	{
		yield return import;
		yield return compile;
		yield return stage;
		if (!options.SkipShaders) yield return shaders;
	}
}
