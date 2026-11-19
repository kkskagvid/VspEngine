using System;
using System.IO;

namespace VspEngine.BuildTool
{
	/// <summary>
	/// WHAT A RUN OF THE BUILD TOOL WAS ASKED TO DO.
	///
	/// It is plain data: the command line (Programs/VspBuildTool.Managed) fills
	/// it in, and every step of the library reads it instead of reaching for the
	/// environment, so the same object can be built by a test without a process.
	///
	/// EVERY MEMBER HAS A DEFAULT THAT MEANS "the configured one": an empty path
	/// is answered from the path configuration or the project descriptor rather
	/// than from a literal in code, which is the rule the whole engine follows.
	/// </summary>
	public sealed class BuildToolOptions
	{
		/// <summary>Repository root: the directory holding Engine/ and Assembly/.</summary>
		public string RepoRoot { get; set; } = string.Empty;

		/// <summary>Configuration whose outputs are built and staged ("Debug" or "Release").</summary>
		public string Configuration { get; set; } = "Debug";

		/// <summary>Platform whose outputs are built and staged. The engine builds x64 only.</summary>
		public string Platform { get; set; } = "x64";

		/// <summary>An explicit VspPaths.yaml; empty searches the repository and the tool directory.</summary>
		public string PathConfigurationPath { get; set; } = string.Empty;

		/// <summary>An explicit project descriptor (Project/Config.yaml); empty means the run directory's own.</summary>
		public string ProjectConfigPath { get; set; } = string.Empty;

		/// <summary>The asset directory to import; empty means the project descriptor's.</summary>
		public string AssetsDirectory { get; set; } = string.Empty;

		/// <summary>The run directory to stage into; empty means the configured binaries run directory.</summary>
		public string RunDirectory { get; set; } = string.Empty;

		/// <summary>Where a package is written; empty means the project descriptor's packaging.outputDirectory.</summary>
		public string PackageOutputDirectory { get; set; } = string.Empty;

		/// <summary>A shader source directory that overrides the configured candidates.</summary>
		public string ShaderSourceDirectory { get; set; } = string.Empty;

		/// <summary>The HLSL cross compiler to run; empty looks next to the tool.</summary>
		public string HlslccPath { get; set; } = string.Empty;

		/// <summary>MSBuild.exe to use; empty probes MSBUILD, vswhere and the configured installations.</summary>
		public string MSBuildPath { get; set; } = string.Empty;

		/// <summary>The solution to build; empty looks for the configured solution name in the repository.</summary>
		public string SolutionPath { get; set; } = string.Empty;

		/// <summary>Delete the run directory before staging it.</summary>
		public bool Clean { get; set; }

		/// <summary>Report what would be written without writing anything.</summary>
		public bool DryRun { get; set; }

		/// <summary>Log every file the steps copy or write.</summary>
		public bool Verbose { get; set; }

		/// <summary>Skip the source importer (the assets are already imported).</summary>
		public bool SkipImport { get; set; }

		/// <summary>Skip the code compilation step.</summary>
		public bool SkipCompile { get; set; }

		/// <summary>Skip shader compilation (the build already wrote the containers).</summary>
		public bool SkipShaders { get; set; }

		/// <summary>Skip staging the run directory.</summary>
		public bool SkipStage { get; set; }

		/// <summary>Skip writing the package.</summary>
		public bool SkipPack { get; set; }

		/// <summary>
		/// The run directory a build stages into: the one the caller named, or the
		/// FLAT CMake run tree &lt;repoRoot&gt;/Engine/Binaries/&lt;Configuration&gt;
		/// that the build and every acceptance script treat as the run. The
		/// configured per-configuration layout is a fallback for a checkout that
		/// still builds into it.
		/// </summary>
		public string ResolveRunDirectory(BuildToolPaths paths)
		{
			if (!string.IsNullOrWhiteSpace(RunDirectory))
			{
				return PathUtilities.Normalize(RunDirectory);
			}

			if (paths == null || string.IsNullOrWhiteSpace(paths.RepositoryRoot))
			{
				return string.Empty;
			}

			string flatRunDirectory = PathUtilities.CombineNormalized(
				Path.Combine(paths.RepositoryRoot, "Engine", "Binaries"), Configuration);
			string legacyRunDirectory = paths.GetRunDirectory(Configuration, Platform);
			if (!Directory.Exists(flatRunDirectory) && Directory.Exists(legacyRunDirectory))
			{
				return legacyRunDirectory;
			}
			return flatRunDirectory;
		}
	}
}