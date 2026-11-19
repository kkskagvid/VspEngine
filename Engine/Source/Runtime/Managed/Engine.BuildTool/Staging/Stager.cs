using System;
using System.Collections.Generic;
using System.IO;

namespace VspEngine.BuildTool
{
	/// <summary>
	/// MAKES A RUN DIRECTORY OUT OF WHAT THE BUILD PRODUCED.
	///
	/// A run directory is FLAT: the host executables, EngineHost.dll, the managed
	/// assemblies and the tools sit next to each other, next to the content
	/// directories the engine reads (Config, Resource, Shaders, and whatever the
	/// project stages). Which files those are is CONFIGURATION (the buildTool
	/// section's stageFiles/stagedFiles/stagedDirectories), so this class knows
	/// how to copy an entry, not which files a run carries.
	///
	/// THE THREE SOURCE LAYOUTS ARE ALL UNDERSTOOD: the configured
	/// &lt;binaries&gt;/&lt;configuration&gt;_&lt;platform&gt; directory (the legacy
	/// per-configuration build tree), the flat &lt;binaries&gt;/&lt;configuration&gt;
	/// directory, and the flat &lt;repoRoot&gt;/Engine/Binaries/&lt;configuration&gt;
	/// run tree the CMake build writes into. The order is the order a run's files
	/// are found in, and an entry's configured alternate source is last.
	///
	/// STAGING IS IDEMPOTENT: a file already identical to its source is left
	/// alone, so a second run copies nothing. Nothing is ever written outside the
	/// run directory (or the runtime directory the configuration names relative to
	/// it), and nothing throws.
	/// </summary>
	public static class Stager
	{
		private const string VulkanLoaderFileName = "vulkan-1.dll";
		private const string RuntimeHostDirectoryName = "host";
		private const string RuntimeHostLibraryFileName = "nethost.dll";

		/// <summary>Stages a run directory, using the configuration's default Debug/x64 layout.</summary>
		public static StageResult Stage(
			string runDirectory,
			bool cleanFirst,
			BuildToolPaths paths,
			string repositoryRoot,
			Action<string>? log = null) =>
			Stage(runDirectory, cleanFirst, paths, repositoryRoot, "Debug", "x64", false, false, log);

		/// <summary>Stages a run directory from the options a command line was given.</summary>
		public static StageResult Stage(BuildToolOptions options, BuildToolPaths paths, Action<string>? log = null)
		{
			if (options == null)
			{
				return FailStage(new StageResult(), "no build options were given");
			}

			string runDirectory = options.ResolveRunDirectory(paths);
			if (runDirectory.Length == 0)
			{
				return FailStage(new StageResult(), "no run directory was named and the path configuration names none");
			}

			string repositoryRoot = PathUtilities.Normalize(
				string.IsNullOrWhiteSpace(options.RepoRoot) && paths != null ? paths.RepositoryRoot : options.RepoRoot);
			return Stage(runDirectory, options.Clean, paths!, repositoryRoot, options.Configuration, options.Platform,
				options.DryRun, options.Verbose, log);
		}

		/// <summary>Stages a run directory with every choice made explicitly.</summary>
		public static StageResult Stage(
			string runDirectory,
			bool cleanFirst,
			BuildToolPaths paths,
			string repositoryRoot,
			string configuration,
			string platform,
			bool dryRun,
			bool verbose,
			Action<string>? log = null)
		{
			StageResult result = new StageResult { DryRun = dryRun };
			if (paths == null)
			{
				return FailStage(result, "no path configuration was given");
			}

			string normalizedRunDirectory = PathUtilities.Normalize(runDirectory);
			if (normalizedRunDirectory.Length == 0)
			{
				return FailStage(result, "no run directory was named");
			}
			result.RunDirectory = normalizedRunDirectory;

			string normalizedRoot = PathUtilities.Normalize(repositoryRoot);
			if (normalizedRoot.Length == 0 || !Directory.Exists(normalizedRoot))
			{
				return FailStage(result, normalizedRoot.Length == 0
					? "no repository root was named"
					: "the repository root '" + normalizedRoot + "' does not exist");
			}

			if (cleanFirst)
			{
				if (dryRun)
				{
					log?.Invoke("Stager: would delete the run directory '" + normalizedRunDirectory + "' (dry run).");
				}
				else if (!PathUtilities.RemoveDirectoryTree(normalizedRunDirectory, out string cleanError))
				{
					return FailStage(result, cleanError);
				}
			}

			if (!dryRun && !PathUtilities.EnsureDirectory(normalizedRunDirectory, out string directoryError))
			{
				return FailStage(result, directoryError);
			}

			log?.Invoke("Stager: staging into '" + normalizedRunDirectory + "'"
				+ " from the " + configuration + "|" + platform + " build.");

			// ---- 1. The configured runtime files ----
			string binariesRunDirectory = paths.GetRunDirectory(configuration, platform);
			string binariesFlatDirectory = PathUtilities.CombineNormalized(paths.BinariesDirectory, configuration);

			// The flat run tree the CMake build writes: a staging run into ANOTHER
			// directory copies the runtime files and the content from it, which is
			// what makes a package out of a build.
			string flatRunTreeDirectory = PathUtilities.CombineNormalized(
				Path.Combine(normalizedRoot, "Engine", "Binaries"), configuration);

			StageFileEntries(paths, normalizedRoot, normalizedRunDirectory, binariesRunDirectory, binariesFlatDirectory,
				flatRunTreeDirectory, dryRun, verbose, result, log);

			// ---- 2. The configured extra directories ----
			StageConfiguredDirectories(paths, normalizedRoot, normalizedRunDirectory, dryRun, result, log);

			// ---- 3. The bootstrap resources and the flat run tree's content ----
			StageBootstrapResources(normalizedRoot, flatRunTreeDirectory, normalizedRunDirectory, dryRun, result, log);

			// ---- 4. The compiled shader containers a build wrote ----
			StageCompiledShaderContainers(paths, normalizedRunDirectory, binariesRunDirectory, binariesFlatDirectory,
				flatRunTreeDirectory, dryRun, result, log);

			// ---- 5. The C# runtime, reachable from the run directory ----
			StageDotNetRuntime(paths, normalizedRoot, normalizedRunDirectory, dryRun, result, log);

			result.Success = result.Failed == 0;
			result.ErrorText = result.Success
				? string.Empty
				: result.Failed + " required file(s) or directory(ies) could not be staged; see the log";
			log?.Invoke("Stager: " + result.Copied + " copied, " + result.UpToDate + " up to date, "
				+ result.Skipped + " skipped, " + result.Failed + " failed"
				+ (dryRun ? " (dry run: nothing was written)." : "."));
			return result;
		}

		private static void StageFileEntries(
			BuildToolPaths paths,
			string repositoryRoot,
			string runDirectory,
			string binariesRunDirectory,
			string binariesFlatDirectory,
			string flatRunTreeDirectory,
			bool dryRun,
			bool verbose,
			StageResult result,
			Action<string>? log)
		{
			List<StageEntry> entries = new List<StageEntry>();
			entries.AddRange(paths.StageFiles);
			entries.AddRange(paths.StagedFiles);

			log?.Invoke("Stager: runtime files (source '" + binariesRunDirectory + "').");

			foreach (StageEntry entry in entries)
			{
				string destinationPath = Path.Combine(runDirectory, entry.Name);
				string sourcePath = ResolveStageFileSource(entry, repositoryRoot, binariesRunDirectory,
					binariesFlatDirectory, flatRunTreeDirectory);
				if (sourcePath.Length == 0)
				{
					if (string.Equals(entry.Name, VulkanLoaderFileName, StringComparison.OrdinalIgnoreCase))
					{
						// The loader may be found through the system search path; a run
						// directory without it is not broken.
						++result.Skipped;
						log?.Invoke("Stager: warning: '" + entry.Name + "' was not found; skipped.");
						continue;
					}

					++result.Failed;
					log?.Invoke("Stager: error: no source found for '" + entry.Name + "' (looked in '"
						+ binariesRunDirectory + "', '" + binariesFlatDirectory + "', '" + flatRunTreeDirectory + "'"
						+ (entry.SourceRelativePath.Length > 0 ? " and the configured source" : string.Empty) + ").");
					continue;
				}

				if (CopyOne(sourcePath, destinationPath, dryRun, verbose, result, log, entry.Name))
				{
					continue;
				}
			}
		}

		private static string ResolveStageFileSource(
			StageEntry entry,
			string repositoryRoot,
			string binariesRunDirectory,
			string binariesFlatDirectory,
			string flatRunTreeDirectory)
		{
			string[] candidates =
			{
				Path.Combine(binariesRunDirectory, entry.Name),
				Path.Combine(binariesFlatDirectory, entry.Name),
				Path.Combine(flatRunTreeDirectory, entry.Name),
				entry.SourceRelativePath.Length > 0 ? PathUtilities.CombineNormalized(repositoryRoot, entry.SourceRelativePath) : string.Empty,
			};

			foreach (string candidate in candidates)
			{
				if (candidate.Length > 0 && File.Exists(candidate))
				{
					return candidate;
				}
			}

			if (string.Equals(entry.Name, VulkanLoaderFileName, StringComparison.OrdinalIgnoreCase))
			{
				string? vulkanSdk = Environment.GetEnvironmentVariable("VULKAN_SDK");
				if (!string.IsNullOrEmpty(vulkanSdk))
				{
					string sdkLoader = PathUtilities.CombineNormalized(vulkanSdk, "Bin\\vulkan-1.dll");
					if (File.Exists(sdkLoader))
					{
						return sdkLoader;
					}
				}

				string repositoryLoader = PathUtilities.CombineNormalized(
					repositoryRoot, "Engine\\Source\\Thirdparty\\Vulkan\\Bin\\vulkan-1.dll");
				if (File.Exists(repositoryLoader))
				{
					return repositoryLoader;
				}
			}

			return string.Empty;
		}

		private static void StageConfiguredDirectories(
			BuildToolPaths paths,
			string repositoryRoot,
			string runDirectory,
			bool dryRun,
			StageResult result,
			Action<string>? log)
		{
			if (paths.StagedDirectories.Count == 0)
			{
				return;
			}

			log?.Invoke("Stager: configured directories.");
			foreach (StageEntry entry in paths.StagedDirectories)
			{
				string sourceDirectory = PathUtilities.CombineNormalized(repositoryRoot, entry.SourceRelativePath);
				string destinationDirectory = Path.Combine(runDirectory, entry.Name);
				if (!Directory.Exists(sourceDirectory))
				{
					// A project that ships no layouts has none to stage: the engine
					// reports the missing file when one is asked for.
					++result.Skipped;
					log?.Invoke("Stager: '" + entry.Name + "': no source directory at '" + sourceDirectory + "'; skipped.");
					continue;
				}

				if (dryRun)
				{
					int fileCount = CountFiles(sourceDirectory);
					result.Copied += fileCount;
					log?.Invoke("Stager: would stage '" + sourceDirectory + "' -> '" + destinationDirectory + "' (" + fileCount + " file(s), dry run).");
					continue;
				}

				if (!PathUtilities.CopyDirectoryTree(sourceDirectory, destinationDirectory,
					out int copiedCount, out int upToDateCount, out int failedCount, out string copyError, log))
				{
					++result.Failed;
					log?.Invoke("Stager: error: " + copyError + ".");
					continue;
				}

				result.Copied += copiedCount;
				result.UpToDate += upToDateCount;
				result.Failed += failedCount;
				log?.Invoke("Stager: '" + entry.Name + "': " + copiedCount + " copied, " + upToDateCount + " up to date.");
			}
		}

		private static void StageBootstrapResources(
			string repositoryRoot,
			string flatRunTreeDirectory,
			string runDirectory,
			bool dryRun,
			StageResult result,
			Action<string>? log)
		{
			string engineResourcesDirectory = Path.Combine(repositoryRoot, "Engine", "Resources");

			// ONE SOURCE PER DESTINATION. The checkout's resources and the flat run
			// tree's content overlap on Config/, Locales/ and Resource/: staging both
			// in turn would make every run copy the same directory twice (and never
			// settle), so a directory is filled from exactly one of them. A flat run
			// tree is a PRODUCED run - it already holds the engine's documents AND the
			// project's configuration - so it wins where it exists; the checkout's
			// resources are what a first staging run starts from.
			StageResourceDirectory(
				Directory.Exists(Path.Combine(flatRunTreeDirectory, "Config"))
					? Path.Combine(flatRunTreeDirectory, "Config")
					: Path.Combine(engineResourcesDirectory, "Config"),
				Path.Combine(runDirectory, "Config"), dryRun, result, log);
			StageResourceDirectory(
				Directory.Exists(Path.Combine(flatRunTreeDirectory, "Locales"))
					? Path.Combine(flatRunTreeDirectory, "Locales")
					: Path.Combine(engineResourcesDirectory, "Locales"),
				Path.Combine(runDirectory, "Locales"), dryRun, result, log);
			StageResourceDirectory(
				Directory.Exists(Path.Combine(flatRunTreeDirectory, "Resource"))
					? Path.Combine(flatRunTreeDirectory, "Resource")
					: Path.Combine(engineResourcesDirectory, "Resource"),
				Path.Combine(runDirectory, "Resource"), dryRun, result, log);

			// The content only a produced run tree holds: its assets, its project
			// descriptor, its layouts and its built-in shader library.
			foreach (string contentDirectoryName in new[] { "Assets", "Project", "Ui", "Builtin" })
			{
				StageResourceDirectory(
					Path.Combine(flatRunTreeDirectory, contentDirectoryName),
					Path.Combine(runDirectory, contentDirectoryName),
					dryRun, result, log);
			}

			// The HLSL compiler's tool locations are read from the run root.
			string hlslccConfiguration = Path.Combine(engineResourcesDirectory, "hlslcc.yaml");
			if (File.Exists(hlslccConfiguration))
			{
				string destinationPath = Path.Combine(runDirectory, "hlslcc.yaml");
				CopyOne(hlslccConfiguration, destinationPath, dryRun, false, result, log, "hlslcc.yaml");
			}
		}

		private static void StageResourceDirectory(
			string sourceDirectory,
			string destinationDirectory,
			bool dryRun,
			StageResult result,
			Action<string>? log)
		{
			if (!Directory.Exists(sourceDirectory) || PathUtilities.IsSamePath(sourceDirectory, destinationDirectory))
			{
				// Nothing to copy: the source is absent, or the run directory IS the
				// run tree the content already sits in.
				return;
			}

			if (dryRun)
			{
				result.Copied += CountFiles(sourceDirectory);
				log?.Invoke("Stager: would stage '" + sourceDirectory + "' -> '" + destinationDirectory + "' (dry run).");
				return;
			}

			if (!PathUtilities.CopyDirectoryTree(sourceDirectory, destinationDirectory,
				out int copiedCount, out int upToDateCount, out int failedCount, out string copyError, log))
			{
				++result.Failed;
				log?.Invoke("Stager: error: " + copyError + ".");
				return;
			}

			result.Copied += copiedCount;
			result.UpToDate += upToDateCount;
			result.Failed += failedCount;
		}

		private static void StageCompiledShaderContainers(
			BuildToolPaths paths,
			string runDirectory,
			string binariesRunDirectory,
			string binariesFlatDirectory,
			string flatRunTreeDirectory,
			bool dryRun,
			StageResult result,
			Action<string>? log)
		{
			string destinationDirectory = Path.Combine(runDirectory, paths.ShaderOutputDirectoryName);

			// The build writes its shader containers into the binaries tree; stage them
			// from whichever of the three build layouts holds them.
			string[] sourceCandidates =
			{
				Path.Combine(binariesRunDirectory, paths.ShaderOutputDirectoryName),
				Path.Combine(binariesFlatDirectory, paths.ShaderOutputDirectoryName),
				Path.Combine(flatRunTreeDirectory, paths.ShaderOutputDirectoryName),
			};

			string sourceDirectory = string.Empty;
			foreach (string candidate in sourceCandidates)
			{
				if (Directory.Exists(candidate) && !PathUtilities.IsSamePath(candidate, destinationDirectory))
				{
					sourceDirectory = candidate;
					break;
				}
			}

			if (sourceDirectory.Length == 0)
			{
				log?.Invoke("Stager: no compiled shaders at '" + sourceCandidates[0] + "'; the shader step compiles them.");
				return;
			}

			if (dryRun)
			{
				result.Copied += CountFiles(sourceDirectory);
				log?.Invoke("Stager: would stage compiled shaders '" + sourceDirectory + "' -> '" + destinationDirectory + "' (dry run).");
				return;
			}

			if (!PathUtilities.CopyDirectoryTree(sourceDirectory, destinationDirectory,
				out int copiedCount, out int upToDateCount, out int failedCount, out string copyError, log))
			{
				++result.Failed;
				log?.Invoke("Stager: error: " + copyError + ".");
				return;
			}

			result.Copied += copiedCount;
			result.UpToDate += upToDateCount;
			result.Failed += failedCount;
			log?.Invoke("Stager: compiled shaders: " + copiedCount + " copied, " + upToDateCount + " up to date.");
		}

		private static void StageDotNetRuntime(
			BuildToolPaths paths,
			string repositoryRoot,
			string runDirectory,
			bool dryRun,
			StageResult result,
			Action<string>? log)
		{
			// WHERE the engine looks for the runtime is configured relative to the RUN
			// directory (the engine resolves it from its executable), so that is what
			// the stager resolves it against too.
			string runtimeDirectory = PathUtilities.CombineNormalized(runDirectory, paths.RuntimeStagedRelativePath);
			string markerPath = Path.Combine(runtimeDirectory, RuntimeHostDirectoryName, RuntimeHostLibraryFileName);
			if (File.Exists(markerPath))
			{
				log?.Invoke("Stager: C# runtime verified at '" + runtimeDirectory + "'.");
				return;
			}

			string runtimeSourceDirectory = string.Empty;
			foreach (string relativePath in paths.RuntimeSourceRelativePaths)
			{
				string candidate = paths.ResolveRepositoryPath(relativePath);
				if (Directory.Exists(candidate))
				{
					runtimeSourceDirectory = candidate;
					break;
				}
			}

			if (runtimeSourceDirectory.Length == 0)
			{
				++result.Failed;
				log?.Invoke("Stager: error: the C# runtime was not found (probed "
					+ string.Join(", ", paths.RuntimeSourceRelativePaths) + ").");
				return;
			}

			if (dryRun)
			{
				result.Copied += CountFiles(runtimeSourceDirectory);
				log?.Invoke("Stager: would copy the C# runtime '" + runtimeSourceDirectory + "' -> '" + runtimeDirectory + "' (dry run).");
				return;
			}

			log?.Invoke("Stager: copying the C# runtime '" + runtimeSourceDirectory + "' -> '" + runtimeDirectory + "'.");
			if (!PathUtilities.CopyDirectoryTree(runtimeSourceDirectory, runtimeDirectory,
				out int copiedCount, out int upToDateCount, out int failedCount, out string copyError, log))
			{
				++result.Failed;
				log?.Invoke("Stager: error: " + copyError + ".");
				return;
			}

			result.Copied += copiedCount;
			result.UpToDate += upToDateCount;
			result.Failed += failedCount;
			log?.Invoke("Stager: C# runtime: " + copiedCount + " copied, " + upToDateCount + " up to date.");
		}

		private static bool CopyOne(
			string sourcePath,
			string destinationPath,
			bool dryRun,
			bool verbose,
			StageResult result,
			Action<string>? log,
			string displayName)
		{
			if (dryRun)
			{
				++result.Copied;
				log?.Invoke("Stager: would copy '" + displayName + "' (dry run).");
				return true;
			}

			CopyOutcome outcome = PathUtilities.CopyFileIfNewer(sourcePath, destinationPath, out string copyError);
			switch (outcome)
			{
				case CopyOutcome.Copied:
					++result.Copied;
					if (verbose)
					{
						log?.Invoke("Stager: copied '" + displayName + "'.");
					}
					return true;
				case CopyOutcome.UpToDate:
					++result.UpToDate;
					return true;
				default:
					++result.Failed;
					log?.Invoke("Stager: error: " + copyError + ".");
					return false;
			}
		}

		private static int CountFiles(string directoryPath)
		{
			try
			{
				return Directory.GetFiles(directoryPath, "*", SearchOption.AllDirectories).Length;
			}
			catch (Exception)
			{
				return 0;
			}
		}

		private static StageResult FailStage(StageResult result, string errorText)
		{
			result.Success = false;
			result.ErrorText = errorText;
			return result;
		}
	}
}