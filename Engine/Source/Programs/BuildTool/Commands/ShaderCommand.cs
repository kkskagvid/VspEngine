namespace BuildTool;

internal sealed class ShaderCommand(IShaderCompiler compiler, IShaderValidator validator, ShaderPublisher publisher)
	: IBuildCommand
{
	public string Name => "shaders";

	public void Execute(BuildContext context)
	{
		string source = context.ShaderSource;
		// A single source is useful for variant verification and compiler diagnostics.
		if (File.Exists(source))
		{
			if (!context.Options.DryRun)
			{
				Directory.CreateDirectory(context.RunDirectory);
				compiler.Compile(context with { ShaderSource = Path.GetDirectoryName(source)! }, source, context.RunDirectory);
			}
			return;
		}
		string output = Path.Combine(context.RunDirectory, "Shaders");
		string[] files = ShaderDiscovery.FindSources(source);
		if (context.Options.Verbose || context.Options.DryRun)
			context.Log.WriteLine($"Compiling {files.Length} shader(s) from '{source}' into '{output}' with '{context.ShaderCompiler}'.");
		if (context.Options.DryRun) return;

		// Only fresh containers can satisfy validation. Publish after the whole batch passes.
		using (var scratch = new ScratchDirectory(context.RunDirectory, "shaders"))
		{
			foreach (string file in files)
			{
				compiler.Compile(context, file, scratch.Location);
				validator.Validate(file, scratch.Location);
			}
			publisher.Publish(source, scratch.Location, output);
		}
		context.Log.WriteLine($"BuildTool shader build finished: {files.Length} shader(s) compiled into '{output}'.");
	}
}
