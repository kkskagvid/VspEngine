using System;
using System.IO;

using VspEngine.BuildTool;

namespace VspBuildTool
{
	/// <summary>
	/// THE FRONT END'S ADAPTER: it turns one parsed <see cref="ToolArguments"/> into
	/// Engine.BuildTool calls, resolves the two directories the library does not
	/// guess (the run directory and the assets directory), prints the report a
	/// person and the acceptance scripts read, and maps a result to an exit code.
	///
	/// The library owns every operation; this file owns only the CLI's defaults
	/// and its output. Nothing throws: every failure becomes a printed error and a
	/// 1 exit code.
	/// </summary>
	internal sealed class BuildToolRunner
	{
		private readonly string m_sRepositoryRoot;
		private readonly ToolArguments m_Arguments;
		private readonly Action<string> m_LogLine;
		private readonly Action<string> m_LogError;

		public BuildToolRunner(string sRepositoryRoot, ToolArguments arguments, Action<string> logLine, Action<string> logError)
		{
			m_sRepositoryRoot = sRepositoryRoot;
			m_Arguments = arguments;
			m_LogLine = logLine;
			m_LogError = logError;
		}

		public void PrintPlan()
		{
			m_LogLine("repository root: " + m_sRepositoryRoot);
			m_LogLine("run directory: " + ResolveRunDirectory());
			m_LogLine("project descriptor: " + DescribeOrNone(ResolveProjectConfigurationFile()));
			m_LogLine("assets directory: " + DescribeOrNone(ResolveAssetsDirectory()));
			m_LogLine("nothing was written (--list).");
		}

		// ---------------------------------------------------------------------
		// import
		// ---------------------------------------------------------------------

		public int ImportSources()
		{
			string sAssetsDirectory = ResolveAssetsDirectory();
			if (sAssetsDirectory.Length == 0)
			{
				m_LogError("the project does not name an assets directory; pass --assets <dir>.");
				return 1;
			}
			if (!Directory.Exists(sAssetsDirectory))
			{
				m_LogError("the assets directory '" + sAssetsDirectory + "' does not exist.");
				return 1;
			}

			m_LogLine("importing sources under '" + sAssetsDirectory + "' ...");
			ImportResult result = SourceImporter.Import(sAssetsDirectory, m_Arguments.m_bDryRun, m_LogLine);
			if (!result.Success)
			{
				m_LogError(string.IsNullOrEmpty(result.ErrorText) ? "the source import failed." : result.ErrorText);
				return 1;
			}
			if (result.Failed > 0)
			{
				m_LogError(result.Failed + " source file(s) could not be imported; see the log.");
				return 1;
			}

			m_LogLine("VspBuildTool import finished: " + result.Created + " created, " + result.Updated
				+ " updated, " + result.Unchanged + " unchanged, " + result.Removed + " orphaned sidecar(s) reported"
				+ (m_Arguments.m_bDryRun ? " (dry run)." : "."));
			return 0;
		}

		// ---------------------------------------------------------------------
		// compile / stage / build
		// ---------------------------------------------------------------------

		public int CompileCode()
		{
			if (!TryLoadPaths(out BuildToolPaths paths))
			{
				return 1;
			}

			BuildToolOptions options = CreateOptions();
			m_LogLine("compiling for " + m_Arguments.m_sConfiguration + "|" + m_Arguments.m_sPlatform + " ...");
			CompileResult result = CodeCompiler.Compile(options, paths, m_LogLine);
			if (!result.Success)
			{
				m_LogError(string.IsNullOrEmpty(result.ErrorText) ? "the code compilation failed." : result.ErrorText);
				return 1;
			}

			m_LogLine("VspBuildTool compile finished: " + result.CompiledProjects.Count + " managed project(s) compiled"
				+ (result.SolutionBuilt ? ", native solution built." : ", no native solution was built."));
			return 0;
		}

		public int StageRunDirectory()
		{
			if (!TryLoadPaths(out BuildToolPaths paths))
			{
				return 1;
			}

			BuildToolOptions options = CreateOptions();
			string sRunDirectory = ResolveRunDirectory();
			m_LogLine("staging the run directory '" + sRunDirectory + "' ...");
			StageResult result = Stager.Stage(options, paths, m_LogLine);
			if (!result.Success)
			{
				m_LogError(string.IsNullOrEmpty(result.ErrorText) ? "the run directory could not be staged." : result.ErrorText);
				return 1;
			}

			m_LogLine("VspBuildTool stage finished: " + result.Copied + " copied, " + result.UpToDate
				+ " up to date, " + result.Skipped + " skipped into '" + result.RunDirectory + "'.");
			return 0;
		}

		public int BuildAndStage()
		{
			int nExitCode = CompileCode();
			if (nExitCode != 0)
			{
				return nExitCode;
			}
			nExitCode = StageRunDirectory();
			if (nExitCode != 0)
			{
				return nExitCode;
			}
			return BuildShadersAfterStage();
		}

		/// <summary>
		/// The shader step of a full build: HLSLCC turns the project's .vsf sources
		/// into the .vsfo containers in &lt;run&gt;/Shaders, which is the only place the
		/// runtime loads shaders from. It runs AFTER staging so a --clean stage
		/// cannot delete the containers this build just wrote. --no-shaders is the
		/// explicit docs-only opt-out; a normal build must not skip it.
		/// </summary>
		private int BuildShadersAfterStage()
		{
			if (m_Arguments.m_bSkipShaders)
			{
				m_LogLine("VspBuildTool: --no-shaders was given; the shader step was skipped (docs-only build).");
				return 0;
			}
			return CompileShaders();
		}

		// ---------------------------------------------------------------------
		// pack
		// ---------------------------------------------------------------------

		public int PackProject()
		{
			string sProjectFile = ResolveProjectConfigurationFile();
			if (sProjectFile.Length == 0)
			{
				m_LogError("there is no project descriptor (Project/Config.yaml); pass --project <file>.");
				return 1;
			}

			string sRunDirectory = ResolveRunDirectory();
			if (!Directory.Exists(sRunDirectory))
			{
				m_LogError("the run directory '" + sRunDirectory + "' does not exist; build and stage it first.");
				return 1;
			}

			// The packager resolves a relative package directory against the RUN
			// directory (that is how a project descriptor means it); a path a person
			// typed on the command line is relative to where they typed it. For "all"
			// the --output option already named the RUN directory, so it is not a
			// package override there.
			string sPackageOutputDirectory = m_Arguments.Command == BuildToolCommand.Pack && m_Arguments.m_sOutputDirectory.Length > 0
				? Path.GetFullPath(m_Arguments.m_sOutputDirectory)
				: string.Empty;

			m_LogLine("packing '" + sRunDirectory + "' through '" + sProjectFile + "' ...");
			PackResult result = Packager.Pack(sRunDirectory, sProjectFile, sPackageOutputDirectory, m_Arguments.m_bDryRun, m_LogLine);
			if (!result.Success)
			{
				m_LogError(string.IsNullOrEmpty(result.ErrorText) ? "the package could not be written." : result.ErrorText);
				return 1;
			}

			m_LogLine("VspBuildTool pack finished: " + result.FileCount + " file(s), " + result.TotalBytes
				+ " byte(s) into '" + result.OutputDirectory + "'"
				+ (result.DryRun ? " (dry run)." : "."));
			return 0;
		}

		public int RunEverything()
		{
			int nExitCode = ImportSources();
			if (nExitCode != 0)
			{
				return nExitCode;
			}
			nExitCode = CompileCode();
			if (nExitCode != 0)
			{
				return nExitCode;
			}
			nExitCode = StageRunDirectory();
			if (nExitCode != 0)
			{
				return nExitCode;
			}
			nExitCode = BuildShadersAfterStage();
			if (nExitCode != 0)
			{
				return nExitCode;
			}
			return PackProject();
		}

		// ---------------------------------------------------------------------
		// shaders (the legacy compatibility surface)
		// ---------------------------------------------------------------------

		/// <summary>
		/// Compiles the project's .vsf files through HLSLCC into &lt;output&gt;/Shaders and
		/// copies the sources beside the containers. The library refuses a named
		/// source directory that is absent and logs the acceptance line itself.
		/// </summary>
		public int CompileShaders()
		{
			if (!TryLoadPaths(out BuildToolPaths paths))
			{
				return 1;
			}

			string sOutputRoot = ResolveRunDirectory();
			ShaderCompileResult result = CodeCompiler.CompileShaders(
				m_sRepositoryRoot,
				paths,
				sOutputRoot,
				m_Arguments.m_sShaderSourceDirectory,
				m_Arguments.m_sShaderCompilerPath,
				m_Arguments.m_sConfiguration,
				m_Arguments.m_bVerbose,
				m_LogLine);

			if (!result.Success)
			{
				m_LogError(string.IsNullOrEmpty(result.ErrorText) ? "the shaders could not be compiled." : result.ErrorText);
				return 1;
			}

			if (result.CompiledCount == 0 && m_Arguments.m_sShaderSourceDirectory.Length > 0)
			{
				// A NAMED source directory that holds nothing is a refusal: a compiler
				// that reports success while compiling nothing is worse than one that fails.
				m_LogError("the shader source directory '" + result.ShaderSourceDirectory + "' holds no .vsf file.");
				return 1;
			}
			return 0;
		}

		// ---------------------------------------------------------------------
		// configuration resolution
		// ---------------------------------------------------------------------

		private bool TryLoadPaths(out BuildToolPaths outPaths)
		{
			// The repository keeps its configuration under Engine/Resources/Config and the
			// run stages a copy at <runDir>/Config; an explicit --paths always wins. The
			// library also probes those two, and this explicit value keeps the CLI working
			// even when another checkout lays the repository's Config/ out differently.
			string sConfigurationPath = m_Arguments.m_sPathConfigurationFile;
			if (sConfigurationPath.Length == 0)
			{
				string sRepositoryConfiguration = Path.Combine(m_sRepositoryRoot, "Engine", "Resources", "Config", BuildToolPaths.ConfigurationFileName);
				if (File.Exists(sRepositoryConfiguration))
				{
					sConfigurationPath = sRepositoryConfiguration;
				}
			}

			if (!BuildToolPaths.TryLoad(m_sRepositoryRoot, sConfigurationPath, out outPaths, out string sErrorText))
			{
				m_LogError(sErrorText);
				return false;
			}
			return true;
		}

		/// <summary>The options the library steps read; every empty member means "the configured one".</summary>
		private BuildToolOptions CreateOptions()
		{
			return new BuildToolOptions
			{
				RepoRoot = m_sRepositoryRoot,
				Configuration = m_Arguments.m_sConfiguration,
				Platform = m_Arguments.m_sPlatform,
				PathConfigurationPath = m_Arguments.m_sPathConfigurationFile,
				ProjectConfigPath = ResolveProjectConfigurationFile(),
				AssetsDirectory = ResolveAssetsDirectory(),
				RunDirectory = ResolveRunDirectory(),
				PackageOutputDirectory = m_Arguments.Command == BuildToolCommand.Pack ? m_Arguments.m_sOutputDirectory : string.Empty,
				ShaderSourceDirectory = m_Arguments.m_sShaderSourceDirectory,
				HlslccPath = m_Arguments.m_sShaderCompilerPath,
				MSBuildPath = m_Arguments.m_sMSBuildPath,
				Clean = m_Arguments.m_bClean,
				DryRun = m_Arguments.m_bDryRun,
				Verbose = m_Arguments.m_bVerbose,
			};
		}

		/// <summary>
		/// The run directory: --output, else Engine/Binaries/&lt;Configuration&gt; - the
		/// flat run tree the build and every acceptance script use.
		/// </summary>
		private string ResolveRunDirectory()
		{
			// --output names the RUN directory for the staging commands and the PACKAGE
			// directory for "pack"; packing reads the run directory the build staged, so
			// the override is not applied to it.
			if (m_Arguments.Command != BuildToolCommand.Pack && m_Arguments.m_sOutputDirectory.Length > 0)
			{
				return Path.GetFullPath(m_Arguments.m_sOutputDirectory);
			}
			return Path.Combine(m_sRepositoryRoot, "Engine", "Binaries", m_Arguments.m_sConfiguration);
		}

		/// <summary>The project descriptor: --project, else &lt;root&gt;/Assembly/Project/Config.yaml.</summary>
		private string ResolveProjectConfigurationFile()
		{
			if (m_Arguments.m_sProjectConfigurationFile.Length > 0)
			{
				return Path.GetFullPath(m_Arguments.m_sProjectConfigurationFile);
			}
			string sDefaultPath = Path.Combine(m_sRepositoryRoot, "Assembly", "Project", "Config.yaml");
			return File.Exists(sDefaultPath) ? sDefaultPath : string.Empty;
		}

		/// <summary>
		/// The assets directory: --assets, else the project descriptor's path. A
		/// descriptor states its paths relative to the project root (the directory
		/// holding Project/ and Assets/), so the descriptor's own folder and its
		/// parent are both tried before the repository root.
		/// </summary>
		private string ResolveAssetsDirectory()
		{
			if (m_Arguments.m_sAssetsDirectory.Length > 0)
			{
				return Path.GetFullPath(m_Arguments.m_sAssetsDirectory);
			}

			string sProjectFile = ResolveProjectConfigurationFile();
			if (sProjectFile.Length == 0)
			{
				return string.Empty;
			}

			if (!ProjectDescriptor.TryLoad(sProjectFile, out ProjectDescriptor descriptor, out string _))
			{
				return string.Empty;
			}
			string sAssetDirectoryName = descriptor.AssetDirectory;
			if (sAssetDirectoryName.Length == 0)
			{
				return string.Empty;
			}

			string sProjectFileDirectory = Path.GetDirectoryName(sProjectFile) ?? string.Empty;
			string sProjectRoot = Directory.GetParent(sProjectFileDirectory)?.FullName ?? sProjectFileDirectory;
			foreach (string sCandidateRoot in new string[] { sProjectRoot, sProjectFileDirectory, m_sRepositoryRoot })
			{
				string sCandidate = Path.GetFullPath(Path.Combine(sCandidateRoot, sAssetDirectoryName));
				if (Directory.Exists(sCandidate))
				{
					return sCandidate;
				}
			}
			return Path.GetFullPath(Path.Combine(sProjectRoot, sAssetDirectoryName));
		}

		private static string DescribeOrNone(string sValue) => sValue.Length > 0 ? "'" + sValue + "'" : "(none)";
	}
}
