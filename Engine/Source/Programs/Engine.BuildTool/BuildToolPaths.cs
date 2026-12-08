using System;
using System.Collections.Generic;
using System.IO;

namespace VspEngine.BuildTool
{
	/// <summary>
	/// ONE ENTRY of the staging lists (<c>stageFiles</c> / <c>stagedFiles</c> /
	/// <c>stagedDirectories</c>).
	/// </summary>
	public sealed class StageEntry
	{
		/// <summary>The name the entry has INSIDE the run directory.</summary>
		public string Name { get; set; } = string.Empty;

		/// <summary>
		/// The source of an entry the binaries directory does not hold, relative
		/// to the repository root. Empty for a plain stage file, whose only
		/// source is the build's binaries directory.
		/// </summary>
		public string SourceRelativePath { get; set; } = string.Empty;
	}

	/// <summary>
	/// WHERE THE BUILD TOOL LOOKS, read from the <c>buildTool</c> section of the
	/// engine's own path configuration (Config/VspPaths.yaml).
	///
	/// THE SECTION IS THE AUTHORITY: the solution name, the binaries directory,
	/// the lists of files and directories a run carries, the shader source and
	/// compiler and the MSBuild probe list are all MEMBERS of it. A project that
	/// builds somewhere else, or with another Visual Studio, changes data instead
	/// of code.
	///
	/// A MISSING MEMBER IS AN ERROR, not a default: there is no built-in layout
	/// to fall back to, so a partial file cannot silently build with values
	/// nobody chose. The error NAMES every missing or mistyped member at once.
	///
	/// Every relative path is relative to the REPOSITORY ROOT (except
	/// <see cref="RuntimeStagedRelativePath"/>, which is relative to the RUN
	/// directory because that is where the engine resolves it from).
	/// </summary>
	public sealed class BuildToolPaths
	{
		/// <summary>The path configuration's file name (the one bootstrap string the tool keeps).</summary>
		public const string ConfigurationFileName = "VspPaths.yaml";

		/// <summary>The directory of the repository's configuration documents.</summary>
		public const string ConfigurationDirectoryName = "Config";

		private BuildToolPaths()
		{
		}

		/// <summary>The file these values were read from.</summary>
		public string ConfigurationFilePath { get; private set; } = string.Empty;

		/// <summary>The repository root the relative paths are resolved against.</summary>
		public string RepositoryRoot { get; private set; } = string.Empty;

		/// <summary>The solution the native and managed tree are built through.</summary>
		public string SolutionFileName { get; private set; } = string.Empty;

		/// <summary>Directories the C# runtime is staged FROM, relative to the repository root, in probe order.</summary>
		public IReadOnlyList<string> RuntimeSourceRelativePaths { get; private set; } = Array.Empty<string>();

		/// <summary>Where the C# runtime is staged, relative to the RUN directory (the engine resolves it there).</summary>
		public string RuntimeStagedRelativePath { get; private set; } = string.Empty;

		/// <summary>vswhere.exe, relative to "Program Files (x86)".</summary>
		public string VswhereRelativePath { get; private set; } = string.Empty;

		/// <summary>MSBuild.exe candidates, relative to "Program Files", in probe order.</summary>
		public IReadOnlyList<string> MSBuildRelativePaths { get; private set; } = Array.Empty<string>();

		/// <summary>The builds' binaries directory, relative to the repository root.</summary>
		public string BinariesRelativePath { get; private set; } = string.Empty;

		/// <summary>The builds' binaries directory, absolute.</summary>
		public string BinariesDirectory { get; private set; } = string.Empty;

		/// <summary>The files a run directory carries (host, assemblies, tools).</summary>
		public IReadOnlyList<StageEntry> StageFiles { get; private set; } = Array.Empty<StageEntry>();

		/// <summary>Additional files the configuration stages.</summary>
		public IReadOnlyList<StageEntry> StagedFiles { get; private set; } = Array.Empty<StageEntry>();

		/// <summary>Additional directories the configuration stages.</summary>
		public IReadOnlyList<StageEntry> StagedDirectories { get; private set; } = Array.Empty<StageEntry>();

		/// <summary>Directories the shader sources are read from, relative to the repository root, in probe order.</summary>
		public IReadOnlyList<string> ShaderSourceRelativePaths { get; private set; } = Array.Empty<string>();

		/// <summary>Name of the HLSL cross compiler the shader step runs (looked up next to the tool).</summary>
		public string ShaderCompilerFileName { get; private set; } = string.Empty;

		/// <summary>Name of the directory inside the run directory the compiled shaders are written to.</summary>
		public string ShaderOutputDirectoryName { get; private set; } = string.Empty;

		/// <summary>
		/// Reads the <c>buildTool</c> section. Returns false - with the reason, never
		/// an exception - when no file was found or a required member is missing.
		/// </summary>
		public static bool TryLoad(
			string repositoryRoot,
			string explicitConfigurationPath,
			out BuildToolPaths paths,
			out string errorText)
		{
			paths = new BuildToolPaths();
			errorText = string.Empty;

			string normalizedRoot = PathUtilities.Normalize(repositoryRoot ?? string.Empty);

			string filePath = string.Empty;
			if (!string.IsNullOrWhiteSpace(explicitConfigurationPath))
			{
				filePath = PathUtilities.Normalize(explicitConfigurationPath);
				if (!File.Exists(filePath))
				{
					errorText = "the path configuration '" + filePath + "' does not exist";
					return false;
				}
			}
			else
			{
				// WHERE THE FILE ACTUALLY IS, in the order a run meets the layouts:
				// a staged RUN keeps it in its own Config directory, while a CHECKOUT
				// keeps it in Engine/Resources/Config (the build stages that). Both
				// layouts are probed, so the same call works before and after staging.
				List<string> candidates = new List<string>();
				if (normalizedRoot.Length > 0)
				{
					candidates.Add(Path.Combine(normalizedRoot, ConfigurationDirectoryName, ConfigurationFileName));
					candidates.Add(Path.Combine(normalizedRoot, "Engine", "Resources", ConfigurationDirectoryName, ConfigurationFileName));
				}

				string toolDirectory = AppContext.BaseDirectory;
				if (!string.IsNullOrEmpty(toolDirectory))
				{
					candidates.Add(Path.Combine(toolDirectory, ConfigurationDirectoryName, ConfigurationFileName));
					candidates.Add(Path.Combine(toolDirectory, ConfigurationFileName));
				}

				foreach (string candidate in candidates)
				{
					if (File.Exists(candidate))
					{
						filePath = PathUtilities.Normalize(candidate);
						break;
					}
				}

				if (filePath.Length == 0)
				{
					errorText = "no path configuration ('" + ConfigurationFileName + "') was found in "
						+ (candidates.Count == 0 ? "the repository or next to the tool" : string.Join(", ", candidates))
						+ "; pass an explicit configuration path";
					return false;
				}
			}

			string documentText;
			try
			{
				documentText = File.ReadAllText(filePath);
			}
			catch (Exception exception)
			{
				errorText = "the path configuration '" + filePath + "' could not be read: " + exception.Message;
				return false;
			}

			if (!YamlSubset.TryParse(documentText, out YamlNode document, out string yamlError))
			{
				errorText = "the path configuration '" + filePath + "' is not valid YAML: " + yamlError;
				return false;
			}

			if (!document.IsMapping)
			{
				errorText = "the path configuration '" + filePath + "' is not a YAML mapping";
				return false;
			}

			YamlNode? section = document.GetMember("buildTool");
			if (section == null || !section.IsMapping)
			{
				errorText = "the path configuration '" + filePath + "' has no 'buildTool' mapping";
				return false;
			}

			List<string> problems = new List<string>();

			string solutionFileName = ReadString(section, "solutionFileName", problems);
			IReadOnlyList<string> runtimeSourceRelativePaths = ReadStringList(section, "runtimeSourceRelativePaths", problems);
			string runtimeStagedRelativePath = ReadString(section, "runtimeStagedRelativePath", problems);
			string vswhereRelativePath = ReadString(section, "vswhereRelativePath", problems);
			IReadOnlyList<string> msbuildRelativePaths = ReadStringList(section, "msbuildRelativePaths", problems);
			string binariesRelativePath = ReadString(section, "binariesRelativePath", problems);
			IReadOnlyList<StageEntry> stageFiles = ReadStageEntries(section, "stageFiles", problems);
			IReadOnlyList<StageEntry> stagedFiles = ReadStageEntries(section, "stagedFiles", problems);
			IReadOnlyList<StageEntry> stagedDirectories = ReadStageEntries(section, "stagedDirectories", problems);
			IReadOnlyList<string> shaderSourceRelativePaths = ReadStringList(section, "shaderSourceRelativePaths", problems);
			string shaderCompilerFileName = ReadString(section, "shaderCompilerFileName", problems);
			string shaderOutputDirectoryName = ReadString(section, "shaderOutputDirectoryName", problems);

			if (problems.Count > 0)
			{
				errorText = "the path configuration '" + filePath + "' is missing or mistypes " + problems.Count
					+ " required member(s) of 'buildTool': " + string.Join(", ", problems);
				return false;
			}

			paths.ConfigurationFilePath = filePath;
			paths.RepositoryRoot = normalizedRoot;
			paths.SolutionFileName = solutionFileName;
			paths.RuntimeSourceRelativePaths = runtimeSourceRelativePaths;
			paths.RuntimeStagedRelativePath = runtimeStagedRelativePath;
			paths.VswhereRelativePath = vswhereRelativePath;
			paths.MSBuildRelativePaths = msbuildRelativePaths;
			paths.BinariesRelativePath = binariesRelativePath;
			paths.BinariesDirectory = PathUtilities.CombineNormalized(normalizedRoot, binariesRelativePath);
			paths.StageFiles = stageFiles;
			paths.StagedFiles = stagedFiles;
			paths.StagedDirectories = stagedDirectories;
			paths.ShaderSourceRelativePaths = shaderSourceRelativePaths;
			paths.ShaderCompilerFileName = shaderCompilerFileName;
			paths.ShaderOutputDirectoryName = shaderOutputDirectoryName;
			return true;
		}

		/// <summary>Turns a path relative to the repository root into an absolute one.</summary>
		public string ResolveRepositoryPath(string relativePath) =>
			PathUtilities.CombineNormalized(RepositoryRoot, relativePath);

		/// <summary>
		/// The run directory a build's outputs live in:
		/// &lt;binaries&gt;\&lt;configuration&gt;_&lt;platform&gt;. A caller that
		/// stages somewhere else passes its own directory instead.
		/// </summary>
		public string GetRunDirectory(string configuration, string platform) =>
			PathUtilities.Normalize(Path.Combine(BinariesDirectory, configuration + "_" + platform));

		private static string ReadString(YamlNode section, string memberName, List<string> problems)
		{
			YamlNode? member = section.GetMember(memberName);
			if (member != null && member.IsScalar && member.GetString().Length > 0)
			{
				return member.GetString();
			}

			problems.Add(memberName);
			return string.Empty;
		}

		private static IReadOnlyList<string> ReadStringList(YamlNode section, string memberName, List<string> problems)
		{
			YamlNode? member = section.GetMember(memberName);
			if (member != null && member.IsSequence && member.ItemCount > 0)
			{
				List<string> values = new List<string>(member.ItemCount);
				bool hasValidShape = true;
				foreach (YamlNode item in member.Items)
				{
					if (!item.IsScalar || item.GetString().Length == 0)
					{
						hasValidShape = false;
						break;
					}
					values.Add(item.GetString());
				}

				if (hasValidShape)
				{
					return values;
				}
			}

			// An EMPTY list is a mistyped member here: the runtime sources, the MSBuild
			// probes and the shader sources are probed in order, and a list with nothing
			// to probe states nothing.
			problems.Add(memberName);
			return Array.Empty<string>();
		}

		private static IReadOnlyList<StageEntry> ReadStageEntries(YamlNode section, string memberName, List<string> problems)
		{
			YamlNode? member = section.GetMember(memberName);
			if (member != null && member.IsSequence)
			{
				List<StageEntry> entries = new List<StageEntry>(member.ItemCount);
				bool hasValidShape = true;
				foreach (YamlNode item in member.Items)
				{
					YamlNode? nameMember = item.IsMapping ? item.GetMember("name") : null;
					if (nameMember == null || !nameMember.IsScalar || nameMember.GetString().Length == 0)
					{
						hasValidShape = false;
						break;
					}

					StageEntry entry = new StageEntry { Name = nameMember.GetString() };
					YamlNode? sourceMember = item.GetMember("sourceRelativePath");
					if (sourceMember != null && sourceMember.IsScalar)
					{
						entry.SourceRelativePath = sourceMember.GetString();
					}
					entries.Add(entry);
				}

				// An EMPTY staging list is VALID configuration: it says "nothing extra is
				// staged by this member".
				if (hasValidShape)
				{
					return entries;
				}
			}

			problems.Add(memberName);
			return Array.Empty<StageEntry>();
		}
	}
}
