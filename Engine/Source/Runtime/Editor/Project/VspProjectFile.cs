using System;
using System.Collections.Generic;

using VspEngine;

// The engine's own reader wins over System.Text.Json's type of the same name.
using JsonDocument = VspEngine.JsonDocument;

namespace VspEditor.Project
{
	/// <summary>
	/// FINDS AND READS <c>Project/Config.json</c>: the file that describes a
	/// project - its identity, its paths, how its content is BUILT and which
	/// format its resources are SAVED in.
	///
	/// It is the file that replaced the .vproject, and there are two consequences
	/// worth stating, because they are the whole point of the change:
	///
	///   * THE EDITOR DOES NOT CREATE IT AND DOES NOT WRITE IT. There is no Save
	///     here and no writer behind it: the file belongs to the project, is
	///     staged by the project's build next to its assets, and is edited like any
	///     other source file. A run therefore cannot generate a project file, and
	///     what a build staged cannot drift from what the editor read.
	///
	///   * IT IS READ THROUGH THE ENGINE'S OWN JSON READER
	///     (<see cref="JsonDocument"/>), so a project file, a scene file, a UI
	///     layout and the game's own parameters are all read by the one JSON
	///     implementation the engine has - and a member that is missing or of the
	///     wrong type keeps its built-in default and is COUNTED, then reported in
	///     one summary warning. A half-written file produces a running editor and a
	///     log line, never a crash and never a silent zero.
	///
	/// Nothing throws: a file failure comes back as a false return with the reason
	/// in <c>errorText</c>. NOTHING IS PRINTED HERE EITHER: a "Try" call answers
	/// whether it worked and why not, and the CALLER decides whether that reason is
	/// an error worth a log line. That split is what lets a negative self-test
	/// prove a corrupt file is refused without printing an error the run would then
	/// have to explain away as deliberate.
	/// </summary>
	public static class VspProjectFile
	{
		// -----------------------------------------------------------------
		// Finding
		// -----------------------------------------------------------------

		/// <summary>
		/// FINDS the project a run staged. It is <c>&lt;executable&gt;/Project/Config.json</c>
		/// - a directory AND a file name, never an extension to search for: a
		/// project names its own configuration, so the editor opens the one the
		/// build staged rather than whichever file happened to end in the right
		/// letters.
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

			string projectDirectory = System.IO.Path.Combine(executableDirectory, VspProject.ProjectDirectoryName);
			if (!System.IO.Directory.Exists(projectDirectory))
			{
				errorText = "there is no '" + VspProject.ProjectDirectoryName + "' directory under '" + executableDirectory + "'";
				return false;
			}

			string candidatePath = System.IO.Path.Combine(projectDirectory, VspProject.ConfigFileName);
			if (!System.IO.File.Exists(candidatePath))
			{
				errorText = "the '" + projectDirectory + "' directory holds no '" + VspProject.ConfigFileName + "'";
				return false;
			}

			filePath = candidatePath;
			return true;
		}

		/// <summary>The path a project's configuration is looked for at, whether or not it exists.</summary>
		public static string GetStagedProjectPath()
		{
			string executableDirectory = VspEngine.Application.ExecutableDirectory;
			string relativePath = System.IO.Path.Combine(
				VspProject.ProjectDirectoryName, VspProject.ConfigFileName);
			if (string.IsNullOrEmpty(executableDirectory))
			{
				return relativePath;
			}
			return System.IO.Path.GetFullPath(System.IO.Path.Combine(executableDirectory, relativePath));
		}

		// -----------------------------------------------------------------
		// Reading
		// -----------------------------------------------------------------

		/// <summary>
		/// Reads a project file into a fresh project. A missing or malformed member
		/// keeps its default; the count of them is reported once. Returns false only
		/// when the file itself could not be read.
		/// </summary>
		public static bool TryLoad(string filePath, out VspProject project, out string errorText)
		{
			project = VspProject.Defaults.Clone();
			errorText = string.Empty;

			if (string.IsNullOrEmpty(filePath))
			{
				errorText = "no project file path was given";
				return false;
			}

			using JsonDocument document = JsonDocument.Load(filePath);
			if (!document.IsValid)
			{
				errorText = "the project file '" + filePath + "' could not be read";
				return false;
			}

			JsonNode root = document.Root;
			if (!root.IsObject)
			{
				errorText = "the project file '" + filePath + "' is not a JSON object";
				return false;
			}

			int mismatchedMemberCount = 0;

			JsonNode identity = root.GetMember("project");
			project.ProjectName = ReadString(identity, "name", project.ProjectName, ref mismatchedMemberCount);
			project.ProjectVersion = ReadString(identity, "version", project.ProjectVersion, ref mismatchedMemberCount);
			project.GameAssemblyFileName = ReadString(identity, "gameAssembly", project.GameAssemblyFileName, ref mismatchedMemberCount);
			project.DefaultSceneAssetPath = ReadString(identity, "defaultScene", project.DefaultSceneAssetPath, ref mismatchedMemberCount);

			JsonNode paths = root.GetMember("paths");
			project.ShaderSourceDirectory = ReadString(paths, "shaderSourceDirectory", project.ShaderSourceDirectory, ref mismatchedMemberCount);
			project.AssetDirectory = ReadString(paths, "assetDirectory", project.AssetDirectory, ref mismatchedMemberCount);
			project.SourceDirectory = ReadString(paths, "sourceDirectory", project.SourceDirectory, ref mismatchedMemberCount);
			project.OutputDirectory = ReadString(paths, "outputDirectory", project.OutputDirectory, ref mismatchedMemberCount);

			// HOW IT IS BUILT: the target platform and configuration, and whether the
			// shaders are compiled as part of a build.
			JsonNode build = root.GetMember("build");
			project.Build.TargetPlatform = ReadString(build, "targetPlatform", project.Build.TargetPlatform, ref mismatchedMemberCount);
			project.Build.TargetConfiguration = ReadString(build, "targetConfiguration", project.Build.TargetConfiguration, ref mismatchedMemberCount);
			project.Build.CompileShadersAtBuild = ReadBoolean(build, "compileShadersAtBuild", project.Build.CompileShadersAtBuild, ref mismatchedMemberCount);

			// HOW ITS RESOURCES ARE SAVED.
			JsonNode resources = root.GetMember("resources");
			project.Resources.SaveFormat = ReadString(resources, "saveFormat", project.Resources.SaveFormat, ref mismatchedMemberCount);

			JsonNode packaging = root.GetMember("packaging");
			project.Packaging.OutputDirectory = ReadString(packaging, "outputDirectory", project.Packaging.OutputDirectory, ref mismatchedMemberCount);
			ReadPackagingEntries(packaging, "directories", project.Packaging.Directories, ref mismatchedMemberCount);
			ReadPackagingEntries(packaging, "files", project.Packaging.Files, ref mismatchedMemberCount);

			project.FilePath = filePath;

			if (mismatchedMemberCount > 0)
			{
				Debug.LogWarning("VspProject: " + mismatchedMemberCount + " member(s) of '" + filePath
					+ "' are missing or are not of the type they should be; those keep their built-in default.");
			}

			Debug.Log("VspProject: project '" + project.ProjectName + "' v" + project.ProjectVersion
				+ " read from '" + filePath + "' (assembly '" + project.GameAssemblyFileName
				+ "', assets '" + project.AssetDirectory + "', default scene '"
				+ project.DefaultSceneAssetPath + "', built for " + project.Build.TargetConfiguration
				+ "|" + project.Build.TargetPlatform + ", resources saved as "
				+ project.Resources.SaveFormat + ").");
			return true;
		}

		/// <summary>Reads a project file and publishes it as the session's current project.</summary>
		public static bool Load(string filePath)
		{
			if (TryLoad(filePath, out VspProject project, out string _))
			{
				VspProject.Publish(project);
				return true;
			}

			VspProject.Publish(VspProject.Defaults);
			return false;
		}

		private static void ReadPackagingEntries(JsonNode parent, string memberName, List<PackagingEntry> target, ref int mismatchedMemberCount)
		{
			JsonNode array = parent.GetMember(memberName);
			if (!parent.IsObject || !array.IsArray)
			{
				++mismatchedMemberCount;
				return;
			}

			for (int elementIndex = 0; elementIndex < array.ElementCount; ++elementIndex)
			{
				JsonNode element = array.GetElement(elementIndex);
				if (!element.IsObject)
				{
					++mismatchedMemberCount;
					continue;
				}

				string source = element.GetMemberString("source", string.Empty);
				string destination = element.GetMemberString("destination", string.Empty);
				if (source.Length == 0)
				{
					++mismatchedMemberCount;
					continue;
				}

				target.Add(new PackagingEntry(source, destination.Length > 0 ? destination : source));
			}
		}

		private static string ReadString(JsonNode parent, string memberName, string fallback, ref int mismatchedMemberCount)
		{
			if (!parent.IsObject || parent.GetMember(memberName).Type != JsonValueType.String)
			{
				++mismatchedMemberCount;
				return fallback;
			}
			return parent.GetMemberString(memberName, fallback);
		}

		private static bool ReadBoolean(JsonNode parent, string memberName, bool fallback, ref int mismatchedMemberCount)
		{
			if (!parent.IsObject || parent.GetMember(memberName).Type != JsonValueType.Boolean)
			{
				++mismatchedMemberCount;
				return fallback;
			}
			return parent.GetMemberBool(memberName, fallback);
		}
	}
}
