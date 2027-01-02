using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;

using VspEngine;
using VspEngine.Assets;
using VspEngine.Serialization;
using VspEngine.UI;
using VspEngine.UI.IMGUI;

namespace VspEditor
{
	/// <summary>
	/// FINDS AND READS <c>Project/Config.yaml</c>: the file that describes a project.
	///
	/// THE EDITOR DOES NOT CREATE IT AND DOES NOT WRITE IT: it belongs to the
	/// project, is staged by the project's build next to its assets, and is edited
	/// like any other source file. It is read through the engine's own JSON reader,
	/// so a member that is missing or of the wrong type keeps its built-in default
	/// and is COUNTED, then reported in one summary warning.
	///
	/// Nothing throws: a file failure comes back as a false return with the reason
	/// in <c>errorText</c>.
	/// </summary>
	public static class ProjectFile
	{
		/// <summary>
		/// FINDS the project a run staged: <c>&lt;executable&gt;/Project/Config.yaml</c>
		/// - a directory AND a file name, never an extension to search for.
		/// </summary>
		public static bool TryFindStagedProject(out string filePath, out string errorText)
		{
			filePath = string.Empty;
			errorText = string.Empty;

			string executableDirectory = VspEngine.Application.ExecutableDirectory;
			if (string.IsNullOrEmpty(executableDirectory))
			{
				errorText = "the run does not know its own executable directory";
				return false;
			}

			string projectDirectory = Path.Combine(executableDirectory, Project.ProjectDirectoryName);
			if (!Directory.Exists(projectDirectory))
			{
				errorText = "there is no '" + Project.ProjectDirectoryName + "' directory under '" + executableDirectory + "'";
				return false;
			}

			string candidatePath = Path.Combine(projectDirectory, Project.ConfigFileName);
			if (!File.Exists(candidatePath))
			{
				errorText = "the '" + projectDirectory + "' directory holds no '" + Project.ConfigFileName + "'";
				return false;
			}

			filePath = candidatePath;
			return true;
		}

		/// <summary>The path a project's configuration is looked for at, whether or not it exists.</summary>
		public static string GetStagedProjectPath()
		{
			string executableDirectory = VspEngine.Application.ExecutableDirectory;
			string relativePath = Path.Combine(Project.ProjectDirectoryName, Project.ConfigFileName);
			if (string.IsNullOrEmpty(executableDirectory))
			{
				return relativePath;
			}
			return Path.GetFullPath(Path.Combine(executableDirectory, relativePath));
		}

		/// <summary>
		/// Reads a project file into a fresh project. A missing or malformed member
		/// keeps its default; the count of them is reported once. Returns false only
		/// when the file itself could not be read.
		/// </summary>
		public static bool TryLoad(string filePath, out Project project, out string errorText)
		{
			project = Project.Defaults.Clone();
			errorText = string.Empty;

			if (string.IsNullOrEmpty(filePath))
			{
				errorText = "no project file path was given";
				return false;
			}

			// THE DESCRIPTOR IS THE REPOSITORY'S YAML SUBSET (docs/Yaml-Configuration.md),
			// read through the engine's own managed reader: the editor and the build
			// tool read the same document with the same codec.
			string documentText;
			try
			{
				if (!File.Exists(filePath))
				{
					errorText = "the project file '" + filePath + "' does not exist";
					return false;
				}
				documentText = File.ReadAllText(filePath);
			}
			catch (Exception exception)
			{
				errorText = "the project file '" + filePath + "' could not be read: " + exception.Message;
				return false;
			}

			if (!YamlReader.TryParse(documentText, out YamlValue root, out string yamlError))
			{
				errorText = "the project file '" + filePath + "' is not valid YAML: " + yamlError;
				return false;
			}

			if (!root.IsMapping)
			{
				errorText = "the project file '" + filePath + "' is not a YAML mapping";
				return false;
			}

			int mismatchedMemberCount = 0;

			YamlValue? identity = root.GetMember("project");
			project.ProjectName = ReadString(identity, "name", project.ProjectName, ref mismatchedMemberCount);
			project.ProjectVersion = ReadString(identity, "version", project.ProjectVersion, ref mismatchedMemberCount);
			project.GameAssemblyFileName = ReadString(identity, "gameAssembly", project.GameAssemblyFileName, ref mismatchedMemberCount);
			project.DefaultSceneAssetPath = ReadString(identity, "defaultScene", project.DefaultSceneAssetPath, ref mismatchedMemberCount);

			YamlValue? paths = root.GetMember("paths");
			project.ShaderSourceDirectory = ReadString(paths, "shaderSourceDirectory", project.ShaderSourceDirectory, ref mismatchedMemberCount);
			project.AssetDirectory = ReadString(paths, "assetDirectory", project.AssetDirectory, ref mismatchedMemberCount);
			project.SourceDirectory = ReadString(paths, "sourceDirectory", project.SourceDirectory, ref mismatchedMemberCount);
			project.OutputDirectory = ReadString(paths, "outputDirectory", project.OutputDirectory, ref mismatchedMemberCount);

			YamlValue? build = root.GetMember("build");
			project.Build.TargetPlatform = ReadString(build, "targetPlatform", project.Build.TargetPlatform, ref mismatchedMemberCount);
			project.Build.TargetConfiguration = ReadString(build, "targetConfiguration", project.Build.TargetConfiguration, ref mismatchedMemberCount);
			project.Build.CompileShadersAtBuild = ReadBoolean(build, "compileShadersAtBuild", project.Build.CompileShadersAtBuild, ref mismatchedMemberCount);

			YamlValue? resources = root.GetMember("resources");
			project.Resources.SaveFormat = ReadString(resources, "saveFormat", project.Resources.SaveFormat, ref mismatchedMemberCount);

			YamlValue? packaging = root.GetMember("packaging");
			project.Packaging.OutputDirectory = ReadString(packaging, "outputDirectory", project.Packaging.OutputDirectory, ref mismatchedMemberCount);
			ReadPackagingEntries(packaging, "directories", project.Packaging.Directories, ref mismatchedMemberCount);
			ReadPackagingEntries(packaging, "files", project.Packaging.Files, ref mismatchedMemberCount);

			project.FilePath = Path.GetFullPath(filePath);
			project.SourceRootDirectory = ResolveSourceRoot(project.FilePath, project.SourceDirectory);

			if (mismatchedMemberCount > 0)
			{
				Debug.LogWarning("Editor: " + mismatchedMemberCount + " member(s) of '" + filePath
					+ "' are missing or are not of the type they should be; those keep their built-in default.");
			}

			Debug.Log("Editor: project '" + project.ProjectName + "' v" + project.ProjectVersion
				+ " read from '" + filePath + "' (assembly '" + project.GameAssemblyFileName
				+ "', assets '" + project.AssetDirectory + "', default scene '"
				+ project.DefaultSceneAssetPath + "', built for " + project.Build.TargetConfiguration
				+ "|" + project.Build.TargetPlatform + ", resources saved as "
				+ project.Resources.SaveFormat + ").");
			return true;
		}

		// A source project and a standalone run both keep Project/Config.yaml next
		// to Assets. Only a run staged in Engine/Binaries/<configuration> redirects
		// edits to the workspace. Anchor that lookup to the config, never the cwd.
		private static string ResolveSourceRoot(string filePath, string sourceDirectory)
		{
			DirectoryInfo config = new FileInfo(filePath).Directory!;
			DirectoryInfo root = config.Name.Equals(Project.ProjectDirectoryName, StringComparison.OrdinalIgnoreCase)
				? config.Parent ?? config : config;
			DirectoryInfo? binaries = root.Parent;
			DirectoryInfo? engine = binaries?.Parent;
			if (binaries?.Name.Equals("Binaries", StringComparison.OrdinalIgnoreCase) == true &&
				engine?.Name.Equals("Engine", StringComparison.OrdinalIgnoreCase) == true &&
				engine.Parent is { } workspace && File.Exists(Path.Combine(workspace.FullName, "Project.yaml")))
			{
				string source = Path.Combine(workspace.FullName, sourceDirectory);
				if (File.Exists(Path.Combine(source, Project.ProjectDirectoryName, Project.ConfigFileName)))
					return Path.GetFullPath(source);
			}
			return root.FullName;
		}

		/// <summary>Reads a project file and publishes it as the session's current project.</summary>
		public static bool Load(string filePath)
		{
			if (TryLoad(filePath, out Project project, out string _))
			{
				Project.Publish(project);
				return true;
			}

			Project.Publish(Project.Defaults);
			return false;
		}

		private static void ReadPackagingEntries(YamlValue? parent, string memberName, List<PackagingEntry> target, ref int mismatchedMemberCount)
		{
			YamlValue? array = parent != null && parent.IsMapping ? parent.GetMember(memberName) : null;
			if (array == null || !array.IsSequence)
			{
				++mismatchedMemberCount;
				return;
			}

			for (int elementIndex = 0; elementIndex < array.ItemCount; ++elementIndex)
			{
				YamlValue? element = array.GetItem(elementIndex);
				if (element == null || !element.IsMapping)
				{
					++mismatchedMemberCount;
					continue;
				}

				string source = element.GetMember("source") is YamlValue sourceMember && sourceMember.IsScalar
					? sourceMember.GetString()
					: string.Empty;
				string destination = element.GetMember("destination") is YamlValue destinationMember && destinationMember.IsScalar
					? destinationMember.GetString()
					: string.Empty;
				if (source.Length == 0)
				{
					++mismatchedMemberCount;
					continue;
				}

				target.Add(new PackagingEntry(source, destination.Length > 0 ? destination : source));
			}
		}

		private static string ReadString(YamlValue? parent, string memberName, string fallback, ref int mismatchedMemberCount)
		{
			YamlValue? member = parent != null && parent.IsMapping ? parent.GetMember(memberName) : null;
			if (member == null || !member.IsScalar)
			{
				++mismatchedMemberCount;
				return fallback;
			}
			return member.GetString(fallback);
		}

		private static bool ReadBoolean(YamlValue? parent, string memberName, bool fallback, ref int mismatchedMemberCount)
		{
			YamlValue? member = parent != null && parent.IsMapping ? parent.GetMember(memberName) : null;
			if (member == null || !member.TryGetBoolean(out bool value))
			{
				++mismatchedMemberCount;
				return fallback;
			}
			return value;
		}
	}

}
