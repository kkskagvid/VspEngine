namespace BuildTool;

internal sealed record BuildOptions
{
	public string Command { get; init; } = "stage";
	public string Configuration { get; init; } = "Debug";
	public string Platform { get; init; } = "x64";
	public BuildManifest? Manifest { get; init; }
	public string? Root { get; init; }
	public string? Output { get; init; }
	public string? Project { get; init; }
	public string? Assets { get; init; }
	public string? ShaderSource { get; init; }
	public string? ShaderCompiler { get; init; }
	public string? Target { get; init; }
	public string[] CompilerArguments { get; init; } = [];
	public string Compiler { get; init; } = "cl";
	public string MemoryBackend { get; init; } = "TbbMalloc";
	public string? RuntimeSource { get; init; }
	public bool DryRun { get; init; }
	public bool Verbose { get; init; }
	public bool MetadataStdin { get; init; }
	public bool SceneStdin { get; init; }
	public bool Clean { get; init; }
	public bool SkipShaders { get; init; }
}
