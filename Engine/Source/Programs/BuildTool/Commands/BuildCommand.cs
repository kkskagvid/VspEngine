namespace BuildTool;

internal sealed class BuildCommand(IBuildCommand import, IBuildCommand compile, IBuildCommand stage, IBuildCommand shaders)
	: CompositeCommand("build")
{
	protected override IEnumerable<IBuildCommand> Steps(BuildOptions options)
	{
		if (options.Manifest is { EngineRuntime: false })
		{
			yield return compile;
			yield break;
		}
		yield return import;
		yield return compile;
		yield return stage;
		if (!options.SkipShaders)
		{
			yield return new RuntimeShaders(shaders);
			yield return shaders;
		}
	}

	private sealed class RuntimeShaders(IBuildCommand shaders) : IBuildCommand
	{
		public string Name => "runtime shaders";
		public void Execute(BuildContext context) => shaders.Execute(context with
		{
			ShaderSource = Path.Combine(context.Root!, "Engine", "Resources", "Shaders", "Runtime")
		});
	}
}
