using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;

namespace VspEngine.BuildTool
{
	/// <summary>
	/// THE WHOLE BUILD, IN ORDER: import the assets, compile the code, stage the
	/// run directory, compile the shaders and write the package.
	///
	/// WHY THE STEPS LIVE IN THIS ORDER: staging copies the containers a BUILD
	/// wrote, and the shader step then brings them up to date with the SOURCES, so
	/// a run directory is never made of stale shaders. Packaging comes last
	/// because it copies a run directory that must already be complete.
	///
	/// Every step keeps its own result object, so the caller can say which part
	/// failed and why. A failed step stops the run - packaging a half-staged run
	/// would be worse than not packaging it - and <see cref="Run"/> never throws.
	/// </summary>
	public static class BuildPipeline
	{
		/// <summary>Runs the whole pipeline. Never throws: a failure is a result.</summary>
		public static PipelineResult Run(BuildToolOptions options, Action<string>? log = null)
		{
			PipelineResult result = new PipelineResult();
			List<BuildStepResult> steps = new List<BuildStepResult>();
			result.Steps = steps;

			if (options == null)
			{
				result.Success = false;
				result.ErrorText = "no build options were given";
				steps.Add(new BuildStepResult { Name = "configuration", Success = false, Message = result.ErrorText });
				return result;
			}

			result.DryRun = options.DryRun;
			string repositoryRoot = PathUtilities.Normalize(options.RepoRoot);
			if (repositoryRoot.Length == 0 || !Directory.Exists(repositoryRoot))
			{
				result.Success = false;
				result.ErrorText = repositoryRoot.Length == 0
					? "no repository root was named"
					: "the repository root '" + repositoryRoot + "' does not exist";
				steps.Add(new BuildStepResult { Name = "configuration", Success = false, Message = result.ErrorText });
				return result;
			}

			BuildStepResult configurationStep = new BuildStepResult { Name = "configuration" };
			Stopwatch configurationStopwatch = Stopwatch.StartNew();
			if (!BuildToolPaths.TryLoad(repositoryRoot, options.PathConfigurationPath, out BuildToolPaths paths, out string pathError))
			{
				configurationStopwatch.Stop();
				configurationStep.Success = false;
				configurationStep.Message = pathError;
				configurationStep.DurationMilliseconds = configurationStopwatch.ElapsedMilliseconds;
				steps.Add(configurationStep);
				return Fail(result, pathError);
			}
			configurationStopwatch.Stop();
			configurationStep.Success = true;
			configurationStep.Message = "read '" + paths.ConfigurationFilePath + "'";
			configurationStep.DurationMilliseconds = configurationStopwatch.ElapsedMilliseconds;
			steps.Add(configurationStep);

			string runDirectory = options.ResolveRunDirectory(paths);
			result.RunDirectory = runDirectory;
			if (runDirectory.Length == 0)
			{
				return Fail(result, "no run directory was named and the path configuration names none");
			}

			// The project descriptor is OPTIONAL for a run that only compiles or
			// stages: the steps that need it (import defaults, shader defaults,
			// packaging) say so when it is missing.
			ProjectDescriptor? descriptor = LoadProjectDescriptor(options, repositoryRoot, runDirectory, log);

			// ---- 1. Import ----
			BuildStepResult importStep = new BuildStepResult { Name = "import" };
			Stopwatch importStopwatch = Stopwatch.StartNew();
			if (options.SkipImport)
			{
				importStep.Skipped = true;
				importStep.Success = true;
				importStep.Message = "skipped by the caller";
			}
			else
			{
				string assetsDirectory = ResolveAssetsDirectory(options, repositoryRoot, descriptor, log);
				if (assetsDirectory.Length == 0)
				{
					importStep.Skipped = true;
					importStep.Success = true;
					importStep.Message = "no asset directory was named; nothing to import";
				}
				else
				{
					ImportResult importResult = SourceImporter.Import(assetsDirectory, options.DryRun, log);
					result.Import = importResult;
					importStep.Success = importResult.Success;
					importStep.Message = importResult.Success
						? (importResult.Created + " created, " + importResult.Updated + " updated, "
							+ importResult.Unchanged + " unchanged, " + importResult.Removed + " orphaned")
						: importResult.ErrorText;
				}
			}
			importStopwatch.Stop();
			importStep.DurationMilliseconds = importStopwatch.ElapsedMilliseconds;
			steps.Add(importStep);
			if (!importStep.Success)
			{
				return Fail(result, "import failed: " + importStep.Message);
			}

			// ---- 2. Compile ----
			BuildStepResult compileStep = new BuildStepResult { Name = "compile" };
			Stopwatch compileStopwatch = Stopwatch.StartNew();
			if (options.SkipCompile)
			{
				compileStep.Skipped = true;
				compileStep.Success = true;
				compileStep.Message = "skipped by the caller";
			}
			else
			{
				CompileResult compileResult = CodeCompiler.Compile(options, paths, log);
				result.Compile = compileResult;
				compileStep.Success = compileResult.Success;
				compileStep.Message = compileResult.Success
					? (compileResult.CompiledProjects.Count + " managed project(s)"
						+ (compileResult.SolutionBuilt ? " and the solution" : string.Empty) + " compiled")
					: compileResult.ErrorText;
			}
			compileStopwatch.Stop();
			compileStep.DurationMilliseconds = compileStopwatch.ElapsedMilliseconds;
			steps.Add(compileStep);
			if (!compileStep.Success)
			{
				return Fail(result, "compile failed: " + compileStep.Message);
			}

			// ---- 3. Stage ----
			BuildStepResult stageStep = new BuildStepResult { Name = "stage" };
			Stopwatch stageStopwatch = Stopwatch.StartNew();
			if (options.SkipStage)
			{
				stageStep.Skipped = true;
				stageStep.Success = true;
				stageStep.Message = "skipped by the caller";
			}
			else
			{
				StageResult stageResult = Stager.Stage(options, paths, log);
				result.Stage = stageResult;
				stageStep.Success = stageResult.Success;
				stageStep.Message = stageResult.Success
					? (stageResult.Copied + " copied, " + stageResult.UpToDate + " up to date, "
						+ stageResult.Skipped + " skipped")
					: stageResult.ErrorText;
			}
			stageStopwatch.Stop();
			stageStep.DurationMilliseconds = stageStopwatch.ElapsedMilliseconds;
			steps.Add(stageStep);
			if (!stageStep.Success)
			{
				return Fail(result, "staging failed: " + stageStep.Message);
			}

			// ---- 4. Shaders ----
			BuildStepResult shaderStep = new BuildStepResult { Name = "shaders" };
			Stopwatch shaderStopwatch = Stopwatch.StartNew();
			if (options.SkipShaders)
			{
				shaderStep.Skipped = true;
				shaderStep.Success = true;
				shaderStep.Message = "skipped by the caller";
			}
			else
			{
				string shaderSourceDirectory = ResolveShaderSourceDirectory(options, descriptor);
				ShaderCompileResult shaderResult = CodeCompiler.CompileShaders(
					repositoryRoot, paths, runDirectory, shaderSourceDirectory, options.HlslccPath,
					options.Configuration, options.Verbose, log);
				result.Shaders = shaderResult;
				shaderStep.Success = shaderResult.Success;
				shaderStep.Message = shaderResult.Success
					? (shaderResult.CompiledCount + " shader(s) compiled into '" + shaderResult.OutputDirectory + "'")
					: shaderResult.ErrorText;
			}
			shaderStopwatch.Stop();
			shaderStep.DurationMilliseconds = shaderStopwatch.ElapsedMilliseconds;
			steps.Add(shaderStep);
			if (!shaderStep.Success)
			{
				return Fail(result, "shader compilation failed: " + shaderStep.Message);
			}

			// ---- 5. Pack ----
			BuildStepResult packStep = new BuildStepResult { Name = "pack" };
			Stopwatch packStopwatch = Stopwatch.StartNew();
			if (options.SkipPack)
			{
				packStep.Skipped = true;
				packStep.Success = true;
				packStep.Message = "skipped by the caller";
			}
			else if (descriptor == null)
			{
				packStep.Skipped = true;
				packStep.Success = true;
				packStep.Message = "no project descriptor was found; nothing to package";
			}
			else
			{
				// THE DESCRIPTOR THE PIPELINE READ IS THE ONE PACKED: an explicit
				// --project wins, otherwise the descriptor found here (a SOURCE-tree
				// descriptor is not at <runDir>/Project/Config.yaml, and looking there
				// again would read the staged copy or nothing at all).
				string packDescriptorPath = string.IsNullOrWhiteSpace(options.ProjectConfigPath)
					? descriptor.FilePath
					: options.ProjectConfigPath;
				PackResult packResult = Packager.Pack(runDirectory, packDescriptorPath,
					options.PackageOutputDirectory, options.DryRun, log);
				result.Pack = packResult;
				packStep.Success = packResult.Success;
				packStep.Message = packResult.Success
					? (packResult.FileCount + " file(s) packaged into '" + packResult.OutputDirectory + "'")
					: packResult.ErrorText;
				result.PackageDirectory = packResult.OutputDirectory;
			}
			packStopwatch.Stop();
			packStep.DurationMilliseconds = packStopwatch.ElapsedMilliseconds;
			steps.Add(packStep);
			if (!packStep.Success)
			{
				return Fail(result, "packaging failed: " + packStep.Message);
			}

			result.Success = true;
			result.ErrorText = string.Empty;
			log?.Invoke("BuildPipeline: finished" + (result.DryRun ? " (dry run)." : "."));
			return result;
		}

		private static string ResolveAssetsDirectory(
			BuildToolOptions options,
			string repositoryRoot,
			ProjectDescriptor? descriptor,
			Action<string>? log)
		{
			if (!string.IsNullOrWhiteSpace(options.AssetsDirectory))
			{
				return PathUtilities.Normalize(options.AssetsDirectory);
			}

			if (descriptor != null)
			{
				// The descriptor's paths are relative to the directory the project was
				// read from, so a SOURCE descriptor names the source asset directory.
				string candidate = PathUtilities.CombineNormalized(descriptor.SourceRootDirectory, descriptor.AssetDirectory);
				if (Directory.Exists(candidate))
				{
					return candidate;
				}
			}

			string repositoryAssetsDirectory = Path.Combine(repositoryRoot, "Assembly", "Assets");
			if (Directory.Exists(repositoryAssetsDirectory))
			{
				log?.Invoke("BuildPipeline: no asset directory was named; importing the repository's Assembly/Assets.");
				return PathUtilities.Normalize(repositoryAssetsDirectory);
			}

			return string.Empty;
		}

		private static string ResolveShaderSourceDirectory(BuildToolOptions options, ProjectDescriptor? descriptor)
		{
			if (!string.IsNullOrWhiteSpace(options.ShaderSourceDirectory))
			{
				return PathUtilities.Normalize(options.ShaderSourceDirectory);
			}

			// The configured candidates are probed by the shader step itself; a
			// project descriptor in the SOURCE tree is a better answer than a probe
			// when it names one that exists.
			if (descriptor != null)
			{
				string candidate = PathUtilities.CombineNormalized(
					descriptor.SourceRootDirectory,
					Path.Combine(descriptor.AssetDirectory, descriptor.ShaderSourceDirectory));
				if (Directory.Exists(candidate))
				{
					return candidate;
				}
			}

			return string.Empty;
		}

		private static ProjectDescriptor? LoadProjectDescriptor(
			BuildToolOptions options,
			string repositoryRoot,
			string runDirectory,
			Action<string>? log)
		{
			List<string> candidates = new List<string>();
			if (!string.IsNullOrWhiteSpace(options.ProjectConfigPath))
			{
				candidates.Add(PathUtilities.Normalize(options.ProjectConfigPath));
			}
			candidates.Add(Path.Combine(runDirectory, ProjectDescriptor.ProjectDirectoryName, ProjectDescriptor.ConfigFileName));
			candidates.Add(Path.Combine(repositoryRoot, "Assembly", ProjectDescriptor.ProjectDirectoryName, ProjectDescriptor.ConfigFileName));

			foreach (string candidate in candidates)
			{
				if (File.Exists(candidate))
				{
					if (ProjectDescriptor.TryLoad(candidate, out ProjectDescriptor descriptor, out string loadError))
					{
						return descriptor;
					}
					log?.Invoke("BuildPipeline: " + loadError + "; trying the next project descriptor.");
				}
			}

			return null;
		}

		private static PipelineResult Fail(PipelineResult result, string errorText)
		{
			result.Success = false;
			result.ErrorText = errorText;
			return result;
		}
	}
}