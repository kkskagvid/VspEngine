using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace VspEngine.BuildTool
{
	/// <summary>
	/// RUNS THE COMPILE STEPS THE REPOSITORY NEEDS: the managed projects through
	/// "dotnet build", the native tree through the configured MSBuild, and the
	/// shader sources through the configured HLSL cross compiler.
	///
	/// THE THREE ARE DELIBERATELY SEPARATE ENTRY POINTS. A run may build only the
	/// managed assemblies, only the shaders (the editor recompiles them while a
	/// run is alive), or everything; and the shader step is used by the command
	/// line's --shaders mode, which never stages anything.
	///
	/// NOTHING HERE THROWS ON A MISSING TOOL. "MSBuild is not installed" is a
	/// build result with a reason, not an exception, because a command line has to
	/// print that reason and exit non-zero rather than produce a stack trace.
	/// Every argument is passed as an ArgumentList entry, never as a command-line
	/// string, so a path with a space or a quote cannot change which command runs.
	/// </summary>
	public static class CodeCompiler
	{
		private const string ManagedSourceRelativePath = "Engine/Source/Runtime/Managed";

		// THE THREE RUNTIME ASSEMBLIES ARE NOT THE WHOLE MANAGED TREE ANY MORE. The editor, the
		// build-tool library and the tests are product projects of their own: the build tool lives
		// under Programs/, the editor directly under Source/ and the tests under Tests/, outside the
		// runtime group they used to sit in. The scan follows them there, so a relocated consumer
		// cannot silently drop out of a build.
		private static readonly string[] ManagedProductSourceRelativePaths = new string[]
		{
			"Engine/Source/Programs",
			"Engine/Source/Editor",
			"Engine/Source/Tests",
		};
		private const string AssemblyProjectRelativePath = "Assembly/Assembly.csproj";
		private const string BuildDirectoryName = "Build";

		/// <summary>
		/// Compiles the repository: the solution (when one is found - it builds the
		/// native tree and the managed projects), then every managed project on its
		/// own. A checkout without a solution still compiles the managed projects
		/// and succeeds.
		/// </summary>
		public static CompileResult Compile(BuildToolOptions options, BuildToolPaths paths, Action<string>? log = null)
		{
			CompileResult result = new CompileResult();
			StringBuilder transcript = new StringBuilder(2048);

			if (options == null)
			{
				return FailCompile(result, "no build options were given", transcript);
			}

			string repositoryRoot = PathUtilities.Normalize(
				string.IsNullOrWhiteSpace(options.RepoRoot) && paths != null ? paths.RepositoryRoot : options.RepoRoot);
			if (repositoryRoot.Length == 0 || !Directory.Exists(repositoryRoot))
			{
				return FailCompile(result, repositoryRoot.Length == 0
					? "no repository root was named"
					: "the repository root '" + repositoryRoot + "' does not exist", transcript);
			}

			string managedSourceDirectory = Path.Combine(repositoryRoot, ManagedSourceRelativePath.Replace('/', Path.DirectorySeparatorChar));
			if (!Directory.Exists(managedSourceDirectory))
			{
				return FailCompile(result, "the repository root '" + repositoryRoot
					+ "' holds no Engine/Source/Runtime/Managed directory", transcript);
			}

			List<string> projectPaths = CollectManagedProjectPaths(repositoryRoot, log);
			if (projectPaths.Count == 0)
			{
				return FailCompile(result, "no managed project was found under '" + repositoryRoot + "'", transcript);
			}

			string? dotnetPath = FindExecutable("dotnet.exe", FindExecutableOnPath("dotnet.exe"));
			List<string> compiledProjects = new List<string>();

			// THE SOLUTION FIRST. It is the ONE build description and it builds
			// every project this tool would otherwise build one at a time - and,
			// more importantly, the managed projects compile their shaders in an
			// after-build step, so HLSLCC (a native project of the same solution)
			// must exist before they run. Building the solution first is what makes
			// "a clean checkout builds its shaders" true for the tool as well.
			string solutionPath = ResolveSolutionPath(options, paths!, repositoryRoot, log);
			if (solutionPath.Length != 0)
			{
				string? msbuildPath = FindMSBuild(options, paths!, log);
				if (string.IsNullOrEmpty(msbuildPath))
				{
					return FailCompile(result, "MSBuild.exe was not found; pass an MSBuild path or install Visual Studio", transcript);
				}

				AppendLog(transcript, log, "Building solution: " + solutionPath);
				ProcessRunResult build = ProcessRunner.Run(
					msbuildPath,
					new[]
					{
						solutionPath,
						"/restore",
						"/p:Configuration=" + options.Configuration,
						"/p:Platform=" + options.Platform,
						"/v:m",
						"/nologo",
					},
					repositoryRoot);

				AppendToolOutput(transcript, log, build.CombinedLog);
				if (!build.Started || build.ExitCode != 0)
				{
					result.Success = false;
					result.ErrorText = build.Started
						? "MSBuild failed with exit code " + build.ExitCode
						: build.ErrorText;
					result.ExitCode = build.ExitCode;
					result.Log = transcript.ToString();
					result.CompiledProjects = compiledProjects;
					return result;
				}

				result.SolutionBuilt = true;
			}

			// Every managed project on its own as well, so the caller gets one
			// result per project (the solution build is incremental for them now).
			foreach (string projectPath in projectPaths)
			{
				AppendLog(transcript, log, "Compiling managed project: " + Path.GetRelativePath(repositoryRoot, projectPath));

				CompileResult projectResult = CompileManagedProjectWith(
					dotnetPath, projectPath, options.Configuration, repositoryRoot, log, transcript);
				if (!projectResult.Success)
				{
					result.Success = false;
					result.ErrorText = projectResult.ErrorText;
					result.ExitCode = projectResult.ExitCode;
					result.Log = transcript.ToString();
					result.CompiledProjects = compiledProjects;
					return result;
				}

				compiledProjects.Add(projectPath);
			}

			result.Success = true;
			result.CompiledProjects = compiledProjects;
			result.Log = transcript.ToString();
			log?.Invoke("CodeCompiler: compiled " + compiledProjects.Count + " managed project(s)"
				+ (result.SolutionBuilt ? " and the solution." : "."));
			return result;
		}

		/// <summary>Compiles ONE managed project file through "dotnet build".</summary>
		public static CompileResult CompileManagedProject(string projectPath, string configuration, Action<string>? log = null)
		{
			CompileResult result = new CompileResult();
			StringBuilder transcript = new StringBuilder(1024);

			if (string.IsNullOrWhiteSpace(projectPath))
			{
				return FailCompile(result, "no managed project file was named", transcript);
			}

			string normalizedProjectPath = PathUtilities.Normalize(projectPath);
			if (!File.Exists(normalizedProjectPath))
			{
				return FailCompile(result, "the managed project '" + normalizedProjectPath + "' does not exist", transcript);
			}

			string? dotnetPath = FindExecutable("dotnet.exe", FindExecutableOnPath("dotnet.exe"));
			if (string.IsNullOrEmpty(dotnetPath))
			{
				return FailCompile(result, "the dotnet executable was not found; the managed projects cannot be compiled", transcript);
			}

			AppendLog(transcript, log, "Compiling managed project: " + normalizedProjectPath);
			CompileResult compiled = CompileManagedProjectWith(
				dotnetPath, normalizedProjectPath, string.IsNullOrWhiteSpace(configuration) ? "Debug" : configuration,
				Path.GetDirectoryName(normalizedProjectPath) ?? string.Empty, log, transcript);

			result.Success = compiled.Success;
			result.ErrorText = compiled.ErrorText;
			result.ExitCode = compiled.ExitCode;
			result.Log = transcript.ToString();
			result.CompiledProjects = compiled.Success
				? new[] { normalizedProjectPath }
				: Array.Empty<string>();
			return result;
		}

		/// <summary>
		/// Compiles every .vsf source under the configured (or overridden) shader
		/// source directory into &lt;runDirectory&gt;/&lt;shader output directory&gt;,
		/// then copies the .vsf and .hlsl sources beside the containers so a run is
		/// self-describing.
		///
		/// A NAMED SOURCE DIRECTORY THAT IS NOT THERE IS A FAILURE: a compiler that
		/// reported success while compiling nothing would be worse than one that
		/// fails. A configuration whose candidates are all absent is only a note,
		/// because the build may legitimately not have produced shaders yet.
		/// </summary>
		public static ShaderCompileResult CompileShaders(
			string repositoryRoot,
			BuildToolPaths paths,
			string runDirectory,
			string? shaderSourceDirectory = null,
			string? hlslccPath = null,
			string configuration = "Debug",
			bool verbose = false,
			Action<string>? log = null)
		{
			ShaderCompileResult result = new ShaderCompileResult();
			StringBuilder transcript = new StringBuilder(2048);

			string normalizedRoot = PathUtilities.Normalize(repositoryRoot);
			if (normalizedRoot.Length == 0 || paths == null)
			{
				return FailShaders(result, "no repository root or path configuration was given", transcript);
			}

			if (string.IsNullOrWhiteSpace(runDirectory))
			{
				return FailShaders(result, "no run directory was named, so the compiled shaders have nowhere to go", transcript);
			}

			string normalizedRunDirectory = PathUtilities.Normalize(runDirectory);
			string outputDirectory = PathUtilities.Normalize(
				Path.Combine(normalizedRunDirectory, paths.ShaderOutputDirectoryName));
			result.OutputDirectory = outputDirectory;

			// ---- Which sources ----
			string sourceDirectory = string.Empty;
			if (!string.IsNullOrWhiteSpace(shaderSourceDirectory))
			{
				sourceDirectory = PathUtilities.Normalize(shaderSourceDirectory);
				if (!Directory.Exists(sourceDirectory))
				{
					return FailShaders(result,
						"the shader source directory '" + sourceDirectory + "' does not exist.", transcript);
				}
			}
			else
			{
				foreach (string relativePath in paths.ShaderSourceRelativePaths)
				{
					string candidate = paths.ResolveRepositoryPath(relativePath);
					if (Directory.Exists(candidate))
					{
						sourceDirectory = candidate;
						break;
					}
				}

				if (sourceDirectory.Length == 0)
				{
					// Nothing to compile is a NOTE: the build may not have staged the
					// shader sources yet, and a run of the tool must not fail for it.
					result.Success = true;
					result.Log = transcript.ToString();
					log?.Invoke("CodeCompiler: no shader source directory is present; nothing to compile.");
					return result;
				}
			}
			result.ShaderSourceDirectory = sourceDirectory;

			// ---- Which compiler ----
			string compilerPath = string.Empty;
			if (!string.IsNullOrWhiteSpace(hlslccPath))
			{
				compilerPath = PathUtilities.Normalize(hlslccPath);
				if (!File.Exists(compilerPath))
				{
					return FailShaders(result, "the HLSL compiler '" + compilerPath + "' does not exist.", transcript);
				}
			}
			else
			{
				compilerPath = FindShaderCompiler(normalizedRoot, paths, configuration);
				if (compilerPath.Length == 0)
				{
					return FailShaders(result,
						"the HLSL compiler '" + paths.ShaderCompilerFileName
						+ "' was not found next to the tool or in the configured binaries directory; pass an HLSL compiler path.",
						transcript);
				}
			}
			result.CompilerPath = compilerPath;

			// ---- Every .vsf, compiled ----
			List<string> shaderPaths = new List<string>();
			try
			{
				string[] candidates = Directory.GetFiles(sourceDirectory, "*.vsf", SearchOption.AllDirectories);
				Array.Sort(candidates, StringComparer.OrdinalIgnoreCase);
				shaderPaths.AddRange(candidates);
			}
			catch (Exception exception)
			{
				return FailShaders(result, "cannot walk the shader source directory '" + sourceDirectory + "': " + exception.Message, transcript);
			}

			if (!PathUtilities.EnsureDirectory(outputDirectory, out string directoryError))
			{
				return FailShaders(result, directoryError, transcript);
			}

			AppendLog(transcript, log, "Compiling shaders:");
			AppendLog(transcript, log, "  sources  : " + sourceDirectory);
			AppendLog(transcript, log, "  compiler : " + compilerPath);
			AppendLog(transcript, log, "  output   : " + outputDirectory);

			List<string> compiledShaders = new List<string>();
			int failedCount = 0;
			foreach (string shaderPath in shaderPaths)
			{
				string relativePath = Path.GetRelativePath(sourceDirectory, shaderPath).Replace('\\', '/');
				if (verbose)
				{
					AppendLog(transcript, log, "  compiling: " + relativePath);
				}

				ProcessRunResult compilation = ProcessRunner.Run(
					compilerPath,
					new[] { shaderPath, "--output-directory", outputDirectory, "--quiet" },
					sourceDirectory);

				AppendToolOutput(transcript, log, compilation.CombinedLog);
				if (!compilation.Started || compilation.ExitCode != 0)
				{
					++failedCount;
					AppendLog(transcript, log, "  error: the HLSL compiler failed for '" + relativePath + "'"
						+ (compilation.Started ? " (exit code " + compilation.ExitCode + ")" : " (" + compilation.ErrorText + ")") + ".");
					continue;
				}

				compiledShaders.Add(relativePath);
			}

			// ---- The sources, beside the containers ----
			if (!CopyShaderSources(sourceDirectory, outputDirectory, verbose, log, transcript, out int copiedSourceCount))
			{
				++failedCount;
			}

			// ---- The artifact assertion ----
			// A compile step that reports success while a container is missing is
			// exactly the failure this step exists to prevent: the runtime loads only
			// <run>/Shaders/*.vsfo, so a missing one is an empty window at run time.
			// Every compiled source must therefore have produced its container.
			foreach (string relativeShaderPath in compiledShaders)
			{
				string expectedContainer = Path.Combine(
					outputDirectory, Path.GetFileNameWithoutExtension(relativeShaderPath) + ".vsfo");
				if (File.Exists(expectedContainer))
				{
					continue;
				}

				++failedCount;
				AppendLog(transcript, log, "  error: the shader '" + relativeShaderPath
					+ "' compiled, but no container was written at '" + expectedContainer + "'.");
			}

			result.CompiledCount = compiledShaders.Count;
			result.CompiledShaders = compiledShaders;
			result.Log = transcript.ToString();
			result.Success = failedCount == 0;
			if (!result.Success)
			{
				result.ErrorText = failedCount + " shader step(s) failed; see the log";
				return result;
			}

			log?.Invoke("VspBuildTool shader build finished: " + result.CompiledCount
				+ " shader(s) compiled into '" + outputDirectory + "'.");
			if (copiedSourceCount >= 0 && verbose)
			{
				log?.Invoke("CodeCompiler: staged " + copiedSourceCount + " shader source file(s).");
			}
			return result;
		}

		private static CompileResult CompileManagedProjectWith(
			string? dotnetPath,
			string projectPath,
			string configuration,
			string workingDirectory,
			Action<string>? log,
			StringBuilder transcript)
		{
			CompileResult result = new CompileResult();
			if (string.IsNullOrEmpty(dotnetPath))
			{
				return FailCompile(result, "the dotnet executable was not found; the managed projects cannot be compiled", transcript);
			}

			// The .NET CLI wants a writable home; a confined build machine's user
			// profile is not one. This step sets the variable itself, so a run
			// started from a shell that has not set it still builds.
			Dictionary<string, string> environment = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
			if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DOTNET_CLI_HOME")))
			{
				environment["DOTNET_CLI_HOME"] = Path.Combine(workingDirectory, "Engine", "Intermediate", "dotnet-home");
			}
			environment["DOTNET_NOLOGO"] = "1";
			environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
			environment["DOTNET_SKIP_FIRST_TIME_EXPERIENCE"] = "1";

			ProcessRunResult build = ProcessRunner.Run(
				dotnetPath,
				new[]
				{
					"build",
					projectPath,
					"-c", string.IsNullOrWhiteSpace(configuration) ? "Debug" : configuration,
					"-m:1",
					"-v:minimal",
					"-nologo",
				},
				workingDirectory,
				environment);

			AppendToolOutput(transcript, log, build.CombinedLog);
			if (!build.Started)
			{
				return FailCompile(result, build.ErrorText, transcript);
			}
			if (build.ExitCode != 0)
			{
				return FailCompile(result, "dotnet build failed for '" + projectPath + "' with exit code " + build.ExitCode, transcript, build.ExitCode);
			}

			result.Success = true;
			return result;
		}

		private static List<string> CollectManagedProjectPaths(string repositoryRoot, Action<string>? log)
		{
			List<string> projectPaths = new List<string>();

			List<string> sourceRoots = new List<string>();
			sourceRoots.Add(ManagedSourceRelativePath);
			sourceRoots.AddRange(ManagedProductSourceRelativePaths);

			foreach (string relativeRoot in sourceRoots)
			{
				string managedSourceDirectory = Path.Combine(repositoryRoot, relativeRoot.Replace('/', Path.DirectorySeparatorChar));
				if (!Directory.Exists(managedSourceDirectory))
				{
					continue;
				}

				foreach (string projectPath in Directory.GetFiles(managedSourceDirectory, "*.csproj", SearchOption.AllDirectories))
				{
					if (IsBuildArtefact(projectPath))
					{
						continue;
					}

					// A BUILD TOOL CANNOT REBUILD THE LIBRARY IT IS EXECUTING: the
					// running process has Engine.BuildTool.dll loaded, so replacing it
					// fails with a file lock (MSB3021/MSB3027). The library is built by
					// whoever builds the tool; the tool's own compile step leaves it be.
					if (string.Equals(Path.GetFileName(projectPath), "Engine.BuildTool.csproj", StringComparison.OrdinalIgnoreCase))
					{
						log?.Invoke("CodeCompiler: Engine.BuildTool is the tool's own library; not rebuilt (its assembly is loaded by the running tool).");
						continue;
					}

					projectPaths.Add(projectPath);
				}
			}

			string gameProjectPath = Path.Combine(repositoryRoot, AssemblyProjectRelativePath.Replace('/', Path.DirectorySeparatorChar));
			if (File.Exists(gameProjectPath))
			{
				projectPaths.Add(gameProjectPath);
			}

			projectPaths.Sort(StringComparer.OrdinalIgnoreCase);
			return projectPaths;
		}

		private static bool IsBuildArtefact(string filePath)
		{
			string normalized = filePath.Replace('\\', '/');
			return normalized.Contains("/obj/", StringComparison.OrdinalIgnoreCase) ||
				normalized.Contains("/bin/", StringComparison.OrdinalIgnoreCase);
		}

		private static string ResolveSolutionPath(BuildToolOptions options, BuildToolPaths paths, string repositoryRoot, Action<string>? log)
		{
			// AN EXPLICIT SOLUTION IS ALWAYS HONOURED: the caller said which one to
			// build, so it is not this tool's business to second-guess it.
			if (!string.IsNullOrWhiteSpace(options.SolutionPath))
			{
				string explicitPath = PathUtilities.Normalize(options.SolutionPath);
				if (File.Exists(explicitPath))
				{
					return explicitPath;
				}

				log?.Invoke("CodeCompiler: the named solution '" + explicitPath
					+ "' does not exist; the native tree was not built by this step.");
				return string.Empty;
			}

			string solutionFileName = paths != null ? paths.SolutionFileName : string.Empty;
			if (solutionFileName.Length == 0)
			{
				log?.Invoke("CodeCompiler: the path configuration names no solution; the native tree was not built by this step.");
				return string.Empty;
			}

			string[] candidates =
			{
				Path.Combine(repositoryRoot, solutionFileName),
				Path.Combine(repositoryRoot, BuildDirectoryName, solutionFileName),
			};
			foreach (string candidate in candidates)
			{
				if (!File.Exists(candidate))
				{
					continue;
				}

				string normalizedCandidate = PathUtilities.Normalize(candidate);

				// A solution inside a build-output directory is a PRODUCT of a build,
				// not the way to build it: a stale one left by an old build would
				// fail a build that is otherwise fine. Only a solution that is part of
				// the repository is auto-built.
				if (IsInsideBuildOutputDirectory(normalizedCandidate, repositoryRoot))
				{
					log?.Invoke("CodeCompiler: '" + normalizedCandidate
						+ "' is a generated build-tree solution; the native tree was not built by this step.");
					return string.Empty;
				}

				return normalizedCandidate;
			}

			log?.Invoke("CodeCompiler: no solution named '" + solutionFileName
				+ "' was found under '" + repositoryRoot + "'; the native tree was not built by this step.");
			return string.Empty;
		}

		/// <summary>
		/// Whether a path sits inside a build-output directory: the repository's
		/// Build/ directory and the engine's Intermediate/ tree are where the build
		/// writes, so what is found there is generated, not authored.
		/// </summary>
		private static bool IsInsideBuildOutputDirectory(string path, string repositoryRoot)
		{
			StringComparison comparison = OperatingSystem.IsWindows()
				? StringComparison.OrdinalIgnoreCase
				: StringComparison.Ordinal;

			foreach (string directory in new[]
			{
				Path.Combine(repositoryRoot, BuildDirectoryName),
				Path.Combine(repositoryRoot, "Engine", "Intermediate"),
			})
			{
				string normalizedDirectory = PathUtilities.Normalize(directory);
				if (normalizedDirectory.Length == 0)
				{
					continue;
				}

				string prefix = normalizedDirectory + Path.DirectorySeparatorChar;
				if (path.StartsWith(prefix, comparison))
				{
					return true;
				}
			}
			return false;
		}

		private static string? FindMSBuild(BuildToolOptions options, BuildToolPaths paths, Action<string>? log)
		{
			if (!string.IsNullOrWhiteSpace(options.MSBuildPath))
			{
				string explicitPath = PathUtilities.Normalize(options.MSBuildPath);
				if (File.Exists(explicitPath))
				{
					return explicitPath;
				}
				log?.Invoke("CodeCompiler: the named MSBuild '" + explicitPath + "' does not exist; probing the installation.");
			}

			string? environmentPath = FindExecutable("MSBuild.exe", Environment.GetEnvironmentVariable("MSBUILD"));
			if (!string.IsNullOrEmpty(environmentPath))
			{
				return environmentPath;
			}

			string? programFilesX86 = Environment.GetEnvironmentVariable("ProgramFiles(x86)");
			if (!string.IsNullOrEmpty(programFilesX86) && paths != null)
			{
				string vswherePath = PathUtilities.CombineNormalized(programFilesX86, paths.VswhereRelativePath);
				if (File.Exists(vswherePath))
				{
					ProcessRunResult query = ProcessRunner.Run(
						vswherePath,
						new[] { "-latest", "-products", "*", "-requires", "Microsoft.Component.MSBuild", "-property", "installationPath" },
						string.Empty);
					string installationRoot = (query.StandardOutput ?? string.Empty).Trim();
					if (query.Started && query.ExitCode == 0 && installationRoot.Length > 0 && paths.MSBuildRelativePaths.Count > 0)
					{
						string relativePath = paths.MSBuildRelativePaths[0];
						int msbuildOffset = relativePath.IndexOf("MSBuild", StringComparison.OrdinalIgnoreCase);
						string tail = msbuildOffset >= 0
							? relativePath.Substring(msbuildOffset)
							: "MSBuild\\Current\\Bin\\MSBuild.exe";
						string candidate = PathUtilities.CombineNormalized(installationRoot, tail);
						if (File.Exists(candidate))
						{
							return candidate;
						}
					}
				}
			}

			string? programFiles = Environment.GetEnvironmentVariable("ProgramFiles");
			if (!string.IsNullOrEmpty(programFiles) && paths != null)
			{
				foreach (string relativePath in paths.MSBuildRelativePaths)
				{
					string candidate = PathUtilities.CombineNormalized(programFiles, relativePath);
					if (File.Exists(candidate))
					{
						return candidate;
					}
				}
			}

			return null;
		}

		private static string FindShaderCompiler(string repositoryRoot, BuildToolPaths paths, string configuration)
		{
			List<string> candidates = new List<string>();
			candidates.Add(PathUtilities.CombineNormalized(AppContext.BaseDirectory, paths.ShaderCompilerFileName));
			candidates.Add(PathUtilities.CombineNormalized(
				Path.Combine(repositoryRoot, "Engine", "Binaries", configuration), paths.ShaderCompilerFileName));
			candidates.Add(PathUtilities.CombineNormalized(paths.BinariesDirectory, paths.ShaderCompilerFileName));

			foreach (string candidate in candidates)
			{
				if (File.Exists(candidate))
				{
					return candidate;
				}
			}
			return string.Empty;
		}

		private static bool CopyShaderSources(
			string sourceDirectory,
			string outputDirectory,
			bool verbose,
			Action<string>? log,
			StringBuilder transcript,
			out int copiedCount)
		{
			copiedCount = 0;
			bool allSucceeded = true;

			foreach (string pattern in new[] { "*.vsf", "*.hlsl" })
			{
				string[] sources;
				try
				{
					sources = Directory.GetFiles(sourceDirectory, pattern, SearchOption.AllDirectories);
				}
				catch (Exception exception)
				{
					AppendLog(transcript, log, "  error: cannot list the shader sources: " + exception.Message);
					allSucceeded = false;
					continue;
				}

				Array.Sort(sources, StringComparer.OrdinalIgnoreCase);
				foreach (string sourcePath in sources)
				{
					string relativePath = Path.GetRelativePath(sourceDirectory, sourcePath);
					string destinationPath = Path.Combine(outputDirectory, relativePath);
					CopyOutcome outcome = PathUtilities.CopyFileIfNewer(sourcePath, destinationPath, out string copyError);
					if (outcome == CopyOutcome.Failed)
					{
						AppendLog(transcript, log, "  error: " + copyError);
						allSucceeded = false;
						continue;
					}
					if (outcome == CopyOutcome.Copied)
					{
						++copiedCount;
						if (verbose)
						{
							AppendLog(transcript, log, "  staged: " + Path.GetRelativePath(outputDirectory, destinationPath).Replace('\\', '/'));
						}
					}
				}
			}

			return allSucceeded;
		}

		private static string? FindExecutableOnPath(string executableName)
		{
			string? pathVariable = Environment.GetEnvironmentVariable("PATH");
			if (string.IsNullOrEmpty(pathVariable))
			{
				return null;
			}

			foreach (string directory in pathVariable.Split(Path.PathSeparator))
			{
				if (string.IsNullOrWhiteSpace(directory))
				{
					continue;
				}

				string candidate = Path.Combine(directory.Trim(), executableName);
				if (File.Exists(candidate))
				{
					return PathUtilities.Normalize(candidate);
				}
			}
			return null;
		}

		private static string? FindExecutable(string executableName, string? candidatePath)
		{
			if (!string.IsNullOrEmpty(candidatePath) && File.Exists(candidatePath))
			{
				return candidatePath;
			}

			string? programFiles = Environment.GetEnvironmentVariable("ProgramFiles");
			if (!string.IsNullOrEmpty(programFiles))
			{
				string candidate = Path.Combine(programFiles, "dotnet", executableName);
				if (File.Exists(candidate))
				{
					return PathUtilities.Normalize(candidate);
				}
			}

			string? dotnetRoot = Environment.GetEnvironmentVariable("DOTNET_ROOT");
			if (!string.IsNullOrEmpty(dotnetRoot))
			{
				string candidate = Path.Combine(dotnetRoot, executableName);
				if (File.Exists(candidate))
				{
					return PathUtilities.Normalize(candidate);
				}
			}

			return null;
		}

		private static void AppendLog(StringBuilder transcript, Action<string>? log, string line)
		{
			transcript.Append(line).Append('\n');
			log?.Invoke(line);
		}

		private static void AppendToolOutput(StringBuilder transcript, Action<string>? log, string output)
		{
			if (string.IsNullOrEmpty(output))
			{
				return;
			}

			foreach (string line in output.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
			{
				if (line.Length == 0)
				{
					continue;
				}
				transcript.Append(line).Append('\n');
				log?.Invoke("  " + line);
			}
		}

		private static CompileResult FailCompile(CompileResult result, string errorText, StringBuilder transcript, int exitCode = -1)
		{
			result.Success = false;
			result.ErrorText = errorText;
			result.ExitCode = exitCode;
			transcript.Append("error: ").Append(errorText).Append('\n');
			result.Log = transcript.ToString();
			return result;
		}

		private static ShaderCompileResult FailShaders(ShaderCompileResult result, string errorText, StringBuilder transcript)
		{
			result.Success = false;
			result.ErrorText = errorText;
			transcript.Append("error: ").Append(errorText).Append('\n');
			result.Log = transcript.ToString();
			return result;
		}
	}
}