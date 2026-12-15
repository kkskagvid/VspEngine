namespace BuildTool;

internal sealed class ListCommand : IBuildCommand
{
	public string Name => "list";

	public void Execute(BuildContext context)
	{
		context.Log.WriteLine($"Binaries {context.Binaries}\nOutput {context.RunDirectory}\nAssets {context.Assets}");
		context.Log.WriteLine($"Shaders {context.ShaderSource}\nCompiler {context.ShaderCompiler}");
	}
}
