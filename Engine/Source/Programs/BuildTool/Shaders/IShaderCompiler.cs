namespace BuildTool;

internal interface IShaderCompiler
{
	void Compile(BuildContext context, string sourceFile, string outputDirectory);
}
