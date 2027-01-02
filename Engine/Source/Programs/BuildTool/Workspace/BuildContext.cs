namespace BuildTool;

internal sealed record BuildContext(
	BuildOptions Options,
	string? Root,
	string Binaries,
	string RunDirectory,
	string Assets,
	string ShaderSource,
	string ShaderCompiler,
	ProjectDescriptor? Project,
	TextWriter Log)
{
	public string Library => Path.Combine(Root!, "Assembly", "Library");
}
