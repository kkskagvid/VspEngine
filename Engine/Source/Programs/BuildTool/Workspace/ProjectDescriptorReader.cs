using Vsp.Shared;

namespace BuildTool;

internal static class ProjectDescriptorReader
{
	/// <summary>Reads a project descriptor. False only when the file cannot be read or is not a mapping.</summary>
	public static bool TryLoad(string filePath, out ProjectDescriptor descriptor, out string errorText)
	{
		descriptor = new ProjectDescriptor();
		errorText = string.Empty;

		if (string.IsNullOrWhiteSpace(filePath))
		{
			errorText = "no project descriptor path was given";
			return false;
		}

		string normalizedPath = PathUtilities.Normalize(filePath);
		string text;
		try
		{
			if (!File.Exists(normalizedPath))
			{
				errorText = "the project descriptor '" + normalizedPath + "' does not exist";
				return false;
			}
			text = File.ReadAllText(normalizedPath);
		}
		catch (Exception exception)
		{
			errorText = "cannot read the project descriptor '" + normalizedPath + "': " + exception.Message;
			return false;
		}

		if (!YamlParser.TryParse(text, out YamlNode root, out string yamlError))
		{
			errorText = "the project descriptor '" + normalizedPath + "' is not valid YAML: " + yamlError;
			return false;
		}

		if (!root.IsMapping)
		{
			errorText = "the project descriptor '" + normalizedPath + "' is not a YAML mapping";
			return false;
		}

		descriptor.FilePath = normalizedPath;
		string? projectDirectory = Path.GetDirectoryName(normalizedPath);
		string? sourceRoot = string.IsNullOrEmpty(projectDirectory) ? null : Path.GetDirectoryName(projectDirectory);
		descriptor.SourceRootDirectory = string.IsNullOrEmpty(sourceRoot)
			? (projectDirectory ?? string.Empty)
			: PathUtilities.Normalize(sourceRoot);

		YamlNode? project = root.GetMember("project");
		descriptor.ProjectName = ReadString(project, "name", descriptor.ProjectName);
		descriptor.ProjectVersion = ReadString(project, "version", descriptor.ProjectVersion);

		YamlNode? paths = root.GetMember("paths");
		descriptor.AssetDirectory = ReadString(paths, "assetDirectory", descriptor.AssetDirectory);
		descriptor.ShaderSourceDirectory = ReadString(paths, "shaderSourceDirectory", descriptor.ShaderSourceDirectory);

		YamlNode? build = root.GetMember("build");
		descriptor.TargetPlatform = ReadString(build, "targetPlatform", descriptor.TargetPlatform);
		descriptor.TargetConfiguration = ReadString(build, "targetConfiguration", descriptor.TargetConfiguration);
		descriptor.CompileShadersAtBuild = ReadBoolean(build, "compileShadersAtBuild", descriptor.CompileShadersAtBuild);

		YamlNode? packaging = root.GetMember("packaging");
		descriptor.PackagingOutputDirectory = ReadString(packaging, "outputDirectory", descriptor.PackagingOutputDirectory);
		descriptor.PackagingDirectories = ReadPackagingEntries(packaging, "directories");
		descriptor.PackagingFiles = ReadPackagingEntries(packaging, "files");
		return true;
	}

	private static string ReadString(YamlNode? parent, string memberName, string fallback)
	{
		YamlNode? member = parent != null && parent.IsMapping ? parent.GetMember(memberName) : null;
		if (member != null && member.IsScalar && member.GetString().Length > 0)
		{
			return member.GetString();
		}
		return fallback;
	}

	private static bool ReadBoolean(YamlNode? parent, string memberName, bool fallback)
	{
		YamlNode? member = parent != null && parent.IsMapping ? parent.GetMember(memberName) : null;
		if (member != null && member.TryGetBoolean(out bool value))
		{
			return value;
		}
		return fallback;
	}

	private static IReadOnlyList<PackagingEntry> ReadPackagingEntries(YamlNode? packaging, string memberName)
	{
		List<PackagingEntry> entries = new List<PackagingEntry>();
		YamlNode? member = packaging != null && packaging.IsMapping ? packaging.GetMember(memberName) : null;
		if (member == null || !member.IsSequence)
		{
			return entries;
		}

		foreach (YamlNode item in member.Items)
		{
			if (!item.IsMapping)
			{
				continue;
			}

			string source = ReadString(item, "source", string.Empty);
			if (source.Length == 0)
			{
				continue;
			}

			string destination = ReadString(item, "destination", source);
			entries.Add(new PackagingEntry(source, destination));
		}
		return entries;
	}
}
