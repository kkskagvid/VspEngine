namespace BuildTool;

public sealed class ProjectDescriptor
{
	/// <summary>The directory a run stages a project's configuration in.</summary>
	public const string ProjectDirectoryName = "Project";

	/// <summary>The descriptor's file name inside that directory.</summary>
	public const string ConfigFileName = "Config.yaml";

	public string FilePath { get; internal set; } = string.Empty;

	/// <summary>The directory the descriptor's relative source paths are relative to.</summary>
	public string SourceRootDirectory { get; internal set; } = string.Empty;

	public string ProjectName { get; internal set; } = "Project";

	public string ProjectVersion { get; internal set; } = "1.0.0";

	/// <summary>Directory the project's assets live in, relative to the source root.</summary>
	public string AssetDirectory { get; internal set; } = "Assets";

	/// <summary>Directory the shader sources live in, relative to the asset directory.</summary>
	public string ShaderSourceDirectory { get; internal set; } = "Shaders";

	public string TargetPlatform { get; internal set; } = "x64";

	public string TargetConfiguration { get; internal set; } = "Debug";

	public bool CompileShadersAtBuild { get; internal set; } = true;

	/// <summary>Directory a package is written to, relative to the run directory.</summary>
	public string PackagingOutputDirectory { get; internal set; } = string.Empty;

	/// <summary>Directories a package ships whole.</summary>
	public IReadOnlyList<PackagingEntry> PackagingDirectories { get; internal set; } = Array.Empty<PackagingEntry>();

	/// <summary>Single files a package ships.</summary>
	public IReadOnlyList<PackagingEntry> PackagingFiles { get; internal set; } = Array.Empty<PackagingEntry>();


	public static bool TryLoad(string filePath, out ProjectDescriptor descriptor, out string errorText) =>
		ProjectDescriptorReader.TryLoad(filePath, out descriptor, out errorText);
}
