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
	/// HOW THE PROJECT IS BUILT: which platform and configuration its content is
	/// built for, and whether the shaders are compiled as part of a build.
	///
	/// These are members of <c>Project/Config.yaml</c> - the file that replaced the
	/// .vproject - and this class only CARRIES them: nothing here decides what a
	/// build does.
	/// </summary>
	public sealed class ProjectBuildSettings
	{
		/// <summary>Platform the content is built for ("x64").</summary>
		public string TargetPlatform { get; set; } =
			"x64";

		/// <summary>Configuration the content is built for ("Debug").</summary>
		public string TargetConfiguration { get; set; } =
			"Debug";

		/// <summary>Whether the shader compiler runs as part of a build.</summary>
		public bool CompileShadersAtBuild { get; set; } =
			true;

		/// <summary>A copy, so a caller can compare against the built-in defaults.</summary>
		public ProjectBuildSettings Clone() => new ProjectBuildSettings
		{
			TargetPlatform = TargetPlatform,
			TargetConfiguration = TargetConfiguration,
			CompileShadersAtBuild = CompileShadersAtBuild,
		};
	}

	/// <summary>HOW THE PROJECT'S RESOURCES ARE SAVED: the format every resource document is written in.</summary>
	public sealed class ProjectResources
	{
		/// <summary>Format resource documents are saved in ("Json" or "Yaml").</summary>
		public string SaveFormat { get; set; } =
			"Yaml";

		/// <summary>A copy, so a caller can compare against the built-in defaults.</summary>
		public ProjectResources Clone() => new ProjectResources
		{
			SaveFormat = SaveFormat,
		};
	}

	/// <summary>One thing a build ships, and where it lands.</summary>
	public sealed class PackagingEntry
	{
		public string Source { get; set; } = string.Empty;
		public string Destination { get; set; } = string.Empty;

		public PackagingEntry()
		{
		}

		public PackagingEntry(string source, string destination)
		{
			Source = source;
			Destination = destination;
		}

		public PackagingEntry Clone() => new PackagingEntry(Source, Destination);
	}

	/// <summary>WHAT A BUILD SHIPS AND WHERE IT GOES: a destination, whole directories and single files.</summary>
	public sealed class ProjectPackaging
	{
		/// <summary>Directory the packaged project is written to.</summary>
		public string OutputDirectory { get; set; } =
			"Package";

		/// <summary>Directories copied whole, each into its destination.</summary>
		public List<PackagingEntry> Directories { get; } = new List<PackagingEntry>();

		/// <summary>Single files copied into their destination.</summary>
		public List<PackagingEntry> Files { get; } = new List<PackagingEntry>();

		public ProjectPackaging Clone()
		{
			ProjectPackaging clone = new ProjectPackaging { OutputDirectory = OutputDirectory };
			foreach (PackagingEntry entry in Directories)
			{
				clone.Directories.Add(entry.Clone());
			}
			foreach (PackagingEntry entry in Files)
			{
				clone.Files.Add(entry.Clone());
			}
			return clone;
		}
	}

	/// <summary>
	/// THE CURRENT PROJECT, as <c>Project/Config.yaml</c> describes it.
	///
	/// A project is IDENTITY (what it is), PATHS (where its parts live), BUILD
	/// settings, RESOURCE settings (which format its documents are saved in) and
	/// PACKAGING settings (what a build ships). It is plain data: nothing in this
	/// class touches a file - <see cref="ProjectFile"/> does that.
	///
	/// THE FILE IS THE PROJECT'S CONFIGURATION, NOT A DOCUMENT THE EDITOR WRITES:
	/// it belongs to the project, is staged by the project's build next to its
	/// assets, and the editor only READS it.
	///
	/// Every member has a built-in default, so the file may state only what it cares
	/// about; a member that is missing or mistyped keeps its default and is counted
	/// by the reader.
	/// </summary>
	public sealed class Project
	{
		/// <summary>
		/// The DIRECTORY the project's configuration is staged in, relative to the run
		/// directory.
		/// </summary>
		public static readonly string ProjectDirectoryName =
			"Project";

		/// <summary>The FILE NAME of that configuration.</summary>
		public static readonly string ConfigFileName =
			"Config.yaml";

		/// <summary>What every member falls back to.</summary>
		public static readonly Project Defaults = new Project();

		/// <summary>The project of this editor session; the defaults until one is loaded.</summary>
		public static Project Current { get; private set; } = Defaults;

		/// <summary>Name of the project.</summary>
		public string ProjectName { get; set; } =
			"Project";

		/// <summary>Version the project calls itself.</summary>
		public string ProjectVersion { get; set; } =
			"1.0.0";

		/// <summary>File name of the game assembly the launcher hosts (empty = whatever the run loads).</summary>
		public string GameAssemblyFileName { get; set; } = string.Empty;

		/// <summary>Asset path of the scene the editor opens, relative to the asset directory.</summary>
		public string DefaultSceneAssetPath { get; set; } =
			"Scenes/Demo.assets";

		/// <summary>Directory the shader sources are read from, relative to the asset directory.</summary>
		public string ShaderSourceDirectory { get; set; } =
			"Shaders";

		/// <summary>Directory the project's assets live in.</summary>
		public string AssetDirectory { get; set; } =
			"Assets";

		/// <summary>Directory the project's managed source lives in.</summary>
		public string SourceDirectory { get; set; } =
			".";

		/// <summary>Directory a built run of the project is written to.</summary>
		public string OutputDirectory { get; set; } =
			".";

		/// <summary>Which platform and configuration the content is built for.</summary>
		public ProjectBuildSettings Build { get; set; } = new ProjectBuildSettings();

		/// <summary>Which format the project's resource documents are saved in.</summary>
		public ProjectResources Resources { get; set; } = new ProjectResources();

		/// <summary>What a build ships and where it goes.</summary>
		public ProjectPackaging Packaging { get; set; } = new ProjectPackaging();

		/// <summary>The absolute path of the project's file, or empty while it has none.</summary>
		public string FilePath { get; set; } = string.Empty;

		/// <summary>Whether a loaded project states a non-empty identity.</summary>
		public bool IsValid => !string.IsNullOrEmpty(ProjectName);

		/// <summary>The default scene as an absolute path, or empty when there is none.</summary>
		public string GetDefaultScenePath()
		{
			if (string.IsNullOrEmpty(DefaultSceneAssetPath))
			{
				return string.Empty;
			}
			if (Path.IsPathRooted(DefaultSceneAssetPath))
			{
				return DefaultSceneAssetPath;
			}
			return Path.Combine(GetAssetDirectoryPath(), DefaultSceneAssetPath);
		}

		/// <summary>The project's asset directory as an absolute path, or empty.</summary>
		public string GetAssetDirectoryPath()
		{
			if (string.IsNullOrEmpty(AssetDirectory))
			{
				return string.Empty;
			}
			if (Path.IsPathRooted(AssetDirectory))
			{
				return AssetDirectory;
			}

			// Relative asset paths start at the executable directory. The project file sits under it
			// (Project\Config.yaml), so resolving against the file's directory would
			// put "Assets" under "Project".
			string baseDirectory = VspEngine.Application.ExecutableDirectory;
			if (string.IsNullOrEmpty(baseDirectory) && !string.IsNullOrEmpty(FilePath))
			{
				baseDirectory = Path.GetDirectoryName(FilePath) ?? string.Empty;
			}
			return Path.GetFullPath(Path.Combine(baseDirectory, AssetDirectory));
		}

		/// <summary>
		/// The project's SHADER SOURCE directory as an absolute path, or empty. It is
		/// the asset directory plus <see cref="ShaderSourceDirectory"/> - the game's
		/// shaders live under its assets - and a rooted value is taken as it is.
		/// </summary>
		public string GetShaderSourceDirectoryPath()
		{
			if (string.IsNullOrEmpty(ShaderSourceDirectory))
			{
				return string.Empty;
			}
			if (Path.IsPathRooted(ShaderSourceDirectory))
			{
				return ShaderSourceDirectory;
			}

			string assetDirectory = GetAssetDirectoryPath();
			return string.IsNullOrEmpty(assetDirectory)
				? string.Empty
				: Path.GetFullPath(Path.Combine(assetDirectory, ShaderSourceDirectory));
		}

		/// <summary>Publishes a loaded project as the session's <see cref="Current"/>.</summary>
		public static void Publish(Project project) => Current = project ?? Defaults;

		/// <summary>A deep copy, so a caller can edit without touching the original.</summary>
		public Project Clone() => new Project
		{
			ProjectName = ProjectName,
			ProjectVersion = ProjectVersion,
			GameAssemblyFileName = GameAssemblyFileName,
			DefaultSceneAssetPath = DefaultSceneAssetPath,
			ShaderSourceDirectory = ShaderSourceDirectory,
			AssetDirectory = AssetDirectory,
			SourceDirectory = SourceDirectory,
			OutputDirectory = OutputDirectory,
			Build = Build.Clone(),
			Resources = Resources.Clone(),
			Packaging = Packaging.Clone(),
			FilePath = FilePath,
		};
	}

}
