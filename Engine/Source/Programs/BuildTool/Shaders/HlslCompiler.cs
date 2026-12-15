namespace BuildTool;

internal sealed class HlslCompiler(IProcessRunner runner) : IShaderCompiler
{
	public void Compile(BuildContext context, string sourceFile, string outputDirectory)
	{
		if (!File.Exists(context.ShaderCompiler))
			throw new FileNotFoundException($"Shader compiler '{context.ShaderCompiler}' does not exist.");

		var result = runner.Run(new ProcessRequest(context.ShaderCompiler,
			[sourceFile, "--output-directory", outputDirectory, "--quiet"], context.ShaderSource, CaptureOutput: true));
		string diagnostics = (result.Output + result.Error).Trim();
		if (result.ExitCode != 0)
			throw new InvalidDataException($"HLSLCC failed for '{sourceFile}' (exit {result.ExitCode}).\n{diagnostics}");
		if (context.Options.Verbose && diagnostics.Length > 0) context.Log.WriteLine(diagnostics);
	}
}
