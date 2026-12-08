using System;
using System.Collections.Generic;
using System.IO;

namespace VspBuildTool
{
	/// <summary>
	/// The commands this tool offers. The LEGACY flags (--shaders, --output, ...)
	/// keep working because the editor and the project acceptance scripts already
	/// drive them; the commands are the build pipeline the C# tool adds on top.
	/// </summary>
	internal enum BuildToolCommand
	{
		/// <summary>Print the plan and write nothing (legacy --list).</summary>
		List,
		/// <summary>Compile every .vsf with HLSLCC into the output directory's Shaders folder and exit.</summary>
		Shaders,
		/// <summary>Generate the .meta sidecars for the files put into the assets directory.</summary>
		Import,
		/// <summary>Compile the solution/projects.</summary>
		Compile,
		/// <summary>Stage the run directory (legacy default).</summary>
		Stage,
		/// <summary>Compile, then stage.</summary>
		Build,
		/// <summary>Copy the staged run directory into the project's package output.</summary>
		Pack,
		/// <summary>Import, compile, stage and pack, in that order.</summary>
		All,
	}

	/// <summary>
	/// ONE PARSED INVOCATION: the command plus every value it reads. The model is
	/// plain data so the parser can be tested (and the usage text written) without
	/// touching a file.
	/// </summary>
	internal sealed class ToolArguments
	{
		public BuildToolCommand Command = BuildToolCommand.Stage;

		/// <summary>True when the command came from the first argument, not from the legacy flags.</summary>
		public bool HasExplicitCommand;

		/// <summary>Repository root; empty means "walk up from the executable".</summary>
		public string m_sRootPath = string.Empty;

		/// <summary>Explicit path configuration (VspPaths.yaml); empty means "search".</summary>
		public string m_sPathConfigurationFile = string.Empty;

		/// <summary>Explicit project descriptor (Project/Config.yaml); empty means "the project's staged/default one".</summary>
		public string m_sProjectConfigurationFile = string.Empty;

		/// <summary>Explicit assets directory; empty means "the project's configured one".</summary>
		public string m_sAssetsDirectory = string.Empty;

		public string m_sConfiguration = "Debug";
		public string m_sPlatform = "x64";

		/// <summary>Run/package/output directory; the command decides what it names.</summary>
		public string m_sOutputDirectory = string.Empty;

		/// <summary>Explicit MSBuild.exe (with --build).</summary>
		public string m_sMSBuildPath = string.Empty;

		/// <summary>Explicit HLSLCC.exe (shader step).</summary>
		public string m_sShaderCompilerPath = string.Empty;

		/// <summary>Explicit shader source directory (shader step).</summary>
		public string m_sShaderSourceDirectory = string.Empty;

		/// <summary>Explicit dotnet runtime source (staging).</summary>
		public string m_sRuntimeSource = string.Empty;

		public bool m_bBuildFirst;
		public bool m_bClean;
		public bool m_bListOnly;
		public bool m_bDryRun;
		public bool m_bVerbose;
		public bool m_bShowHelp;

		/// <summary>
		/// Skip the HLSLCC shader step in the "all"/"build" commands. The shader
		/// step is part of a normal build (the runtime loads only Shaders/*.vsfo, so
		/// a build without it ships an empty window); this is the EXPLICIT opt-out
		/// for a docs-only build, never the default.
		/// </summary>
		public bool m_bSkipShaders;

		/// <summary>A one-line reason the arguments are unusable; empty when they are fine.</summary>
		public string m_sErrorText = string.Empty;
	}

	/// <summary>
	/// THE VspBuildTool ENTRY POINT.
	///
	/// The process is a THIN FRONT END: it parses the command line, resolves the
	/// repository root, prints the run's report and turns the library's result into
	/// an exit code. Everything it asks for lives in Engine.BuildTool, so the same
	/// operations are available to the editor and to tests.
	///
	/// EXIT CODES: 0 success (including --help and --list), 1 a step failed or a
	/// refusal (a missing shader source, a failed compile), 2 the command line
	/// itself is unusable.
	/// </summary>
	internal static class Program
	{
		/// <summary>The exit code every acceptance script reads.</summary>
		private static int s_nExitCode;

		private static int Main(string[] pArguments)
		{
			ToolArguments arguments = ParseArguments(pArguments);
			if (arguments.m_bShowHelp)
			{
				PrintUsage();
				return 0;
			}
			if (arguments.m_sErrorText.Length > 0)
			{
				PrintError(arguments.m_sErrorText);
				PrintUsage();
				return 2;
			}

			string repositoryRoot = ResolveRepositoryRoot(arguments);
			if (repositoryRoot.Length == 0)
			{
				PrintError("could not locate the repository root (no Config\\VspPaths.yaml next to an Engine and Assembly directory); pass --root <dir>.");
				return 2;
			}

			if (arguments.m_bVerbose)
			{
				PrintLine("repository root: " + repositoryRoot);
				PrintLine("command: " + DescribeCommand(arguments.Command));
			}

			s_nExitCode = Run(arguments, repositoryRoot);
			return s_nExitCode;
		}

		/// <summary>Runs the parsed command through the build-tool library.</summary>
		private static int Run(ToolArguments arguments, string repositoryRoot)
		{
			BuildToolRunner runner = new BuildToolRunner(repositoryRoot, arguments, PrintLine, PrintError);
			switch (arguments.Command)
			{
				case BuildToolCommand.Shaders:
					return runner.CompileShaders();
				case BuildToolCommand.Import:
					return runner.ImportSources();
				case BuildToolCommand.Compile:
					return runner.CompileCode();
				case BuildToolCommand.Stage:
					return runner.StageRunDirectory();
				case BuildToolCommand.Build:
					return runner.BuildAndStage();
				case BuildToolCommand.Pack:
					return runner.PackProject();
				case BuildToolCommand.All:
					return runner.RunEverything();
				default:
					runner.PrintPlan();
					return 0;
			}
		}

		// ---------------------------------------------------------------------
		// Argument parsing
		// ---------------------------------------------------------------------

		/// <summary>Parses the command line. Never throws on bad input; it records the reason.</summary>
		internal static ToolArguments ParseArguments(string[] pArguments)
		{
			ToolArguments arguments = new ToolArguments();
			if (pArguments == null || pArguments.Length == 0)
			{
				// The legacy tool STAGES when it is given no option at all.
				arguments.Command = BuildToolCommand.Stage;
				return arguments;
			}

			// The first non-option argument may name a command; the legacy --shaders
			// flag selects the shader command even when no command word is present.
			int nArgumentIndex = 0;
			if (!pArguments[0].StartsWith("--", StringComparison.Ordinal) &&
				!pArguments[0].StartsWith("-", StringComparison.Ordinal))
			{
				if (!TryParseCommand(pArguments[0], out arguments.Command))
				{
					arguments.m_sErrorText = "unknown command '" + pArguments[0] + "'";
					return arguments;
				}
				arguments.HasExplicitCommand = true;
				nArgumentIndex = 1;
			}

			for (; nArgumentIndex < pArguments.Length; ++nArgumentIndex)
			{
				string argument = pArguments[nArgumentIndex];
				string value = string.Empty;
				string optionName = argument;
				int nEqualsIndex = argument.IndexOf('=');
				if (nEqualsIndex > 0)
				{
					optionName = argument.Substring(0, nEqualsIndex);
					value = argument.Substring(nEqualsIndex + 1);
				}

				// Options that take a value read it from --name=value, or from the next
				// argument when the value was not attached.
				if (OptionTakesValue(optionName))
				{
					if (nEqualsIndex <= 0)
					{
						if (nArgumentIndex + 1 >= pArguments.Length)
						{
							arguments.m_sErrorText = "the option '" + optionName + "' needs a value";
							return arguments;
						}
						++nArgumentIndex;
						value = pArguments[nArgumentIndex];
					}

					if (!AssignOptionValue(arguments, optionName, value))
					{
						arguments.m_sErrorText = "unknown option '" + optionName + "'";
						return arguments;
					}
					continue;
				}

				switch (optionName.ToLowerInvariant())
				{
					case "--help":
					case "-h":
						arguments.m_bShowHelp = true;
						break;
					case "--build":
						arguments.m_bBuildFirst = true;
						break;
					case "--clean":
						arguments.m_bClean = true;
						break;
					case "--list":
						arguments.m_bListOnly = true;
						arguments.Command = BuildToolCommand.List;
						break;
					case "--shaders":
						arguments.Command = BuildToolCommand.Shaders;
						break;
					case "--verbose":
						arguments.m_bVerbose = true;
						break;
					case "--dry-run":
						arguments.m_bDryRun = true;
						break;
					case "--no-shaders":
						arguments.m_bSkipShaders = true;
						break;
					default:
						arguments.m_sErrorText = "unknown option '" + argument + "'";
						return arguments;
				}
			}

			if (arguments.m_sConfiguration != "Debug" && arguments.m_sConfiguration != "Release")
			{
				arguments.m_sErrorText = "--config must be Debug or Release (got '" + arguments.m_sConfiguration + "')";
				return arguments;
			}
			if (arguments.m_sPlatform != "x64")
			{
				arguments.m_sErrorText = "--platform must be x64 (got '" + arguments.m_sPlatform + "')";
				return arguments;
			}

			// --list is a mode of the stage command, not a command of its own.
			if (arguments.Command == BuildToolCommand.List && !arguments.HasExplicitCommand)
			{
				arguments.m_bListOnly = true;
			}
			return arguments;
		}

		private static bool TryParseCommand(string sCommand, out BuildToolCommand outCommand)
		{
			switch (sCommand.ToLowerInvariant())
			{
				case "import": outCommand = BuildToolCommand.Import; return true;
				case "compile": outCommand = BuildToolCommand.Compile; return true;
				case "stage": outCommand = BuildToolCommand.Stage; return true;
				case "build": outCommand = BuildToolCommand.Build; return true;
				case "pack": outCommand = BuildToolCommand.Pack; return true;
				case "all": outCommand = BuildToolCommand.All; return true;
				case "shaders": outCommand = BuildToolCommand.Shaders; return true;
				case "list": outCommand = BuildToolCommand.List; return true;
				default: outCommand = BuildToolCommand.Stage; return false;
			}
		}

		private static bool OptionTakesValue(string sOptionName)
		{
			switch (sOptionName.ToLowerInvariant())
			{
				case "--root":
				case "--paths":
				case "--config":
				case "--platform":
				case "--output":
				case "--project":
				case "--assets":
				case "--msbuild":
				case "--hlslcc":
				case "--shader-source":
				case "--runtime-source":
					return true;
				default:
					return false;
			}
		}

		private static bool AssignOptionValue(ToolArguments arguments, string sOptionName, string sValue)
		{
			switch (sOptionName.ToLowerInvariant())
			{
				case "--root": arguments.m_sRootPath = sValue; return true;
				case "--paths": arguments.m_sPathConfigurationFile = sValue; return true;
				case "--config": arguments.m_sConfiguration = sValue; return true;
				case "--platform": arguments.m_sPlatform = sValue; return true;
				case "--output": arguments.m_sOutputDirectory = sValue; return true;
				case "--project": arguments.m_sProjectConfigurationFile = sValue; return true;
				case "--assets": arguments.m_sAssetsDirectory = sValue; return true;
				case "--msbuild": arguments.m_sMSBuildPath = sValue; return true;
				case "--hlslcc": arguments.m_sShaderCompilerPath = sValue; return true;
				case "--shader-source": arguments.m_sShaderSourceDirectory = sValue; return true;
				case "--runtime-source": arguments.m_sRuntimeSource = sValue; return true;
				default: return false;
			}
		}

		// ---------------------------------------------------------------------
		// Root resolution and reporting
		// ---------------------------------------------------------------------

		/// <summary>
		/// The repository root: the explicit --root, else the first ancestor of this
		/// tool that holds Config/VspPaths.yaml next to an Engine and Assembly
		/// directory (a staged run directory does not, so the walk has to succeed in
		/// the repository layout).
		/// </summary>
		internal static string ResolveRepositoryRoot(ToolArguments arguments)
		{
			if (arguments.m_sRootPath.Length > 0)
			{
				return Path.GetFullPath(arguments.m_sRootPath);
			}

			string candidateDirectory = AppContext.BaseDirectory;
			for (int nLevel = 0; nLevel < 16 && candidateDirectory.Length > 0; ++nLevel)
			{
				// The repository root is the directory that holds BOTH source trees the
				// tool builds: Engine/Source/Runtime (the seven modules, the Engine.Native
				// image and the managed runtime group) and Assembly (the game). The launchers,
				// the editor, Programs/ and Tests/ live beside Runtime there. The path configuration
				// is NOT a marker for it - it lives at Engine/Resources/Config - so a walk
				// that required one would never succeed in the repository layout.
				if (Directory.Exists(Path.Combine(candidateDirectory, "Engine", "Source", "Runtime")) &&
					Directory.Exists(Path.Combine(candidateDirectory, "Assembly")))
				{
					return candidateDirectory;
				}
				DirectoryInfo? parent = Directory.GetParent(candidateDirectory);
				candidateDirectory = parent == null ? string.Empty : parent.FullName;
			}
			return string.Empty;
		}

		private static string DescribeCommand(BuildToolCommand command)
		{
			switch (command)
			{
				case BuildToolCommand.Import: return "import";
				case BuildToolCommand.Compile: return "compile";
				case BuildToolCommand.Pack: return "pack";
				case BuildToolCommand.Build: return "build";
				case BuildToolCommand.All: return "all";
				case BuildToolCommand.Shaders: return "shaders";
				case BuildToolCommand.List: return "list";
				default: return "stage";
			}
		}

		internal static void PrintLine(string sLine) => Console.WriteLine(sLine);
		internal static void PrintError(string sLine) => Console.Error.WriteLine("[VspBuildTool] error: " + sLine);

		private static void PrintUsage()
		{
			Console.WriteLine(
@"VspBuildTool - the VspEngine project build tool.

USAGE
  VspBuildTool <command> [options]
  VspBuildTool --shaders [--shader-source <dir>] [--output <dir>] [--hlslcc <path>]
  VspBuildTool [options]                     (legacy: stage the run directory)

COMMANDS
  import     Generate the .meta sidecars (importer settings + stable GUID) for
             the files put into the project's assets directory.
  compile    Compile the configured projects (managed via dotnet, native via MSBuild).
  stage      Copy the built binaries, managed assemblies, content and shaders
             into the run directory (Engine/Binaries/<Configuration>).
  build      compile, stage and compile the shaders.
  pack       Copy the staged run directory into the project's package directory
             (Project/Config.yaml packaging settings) and write the package manifest.
  all        import, compile, stage, shaders and pack, in that order.
  shaders    Compile the project's shaders and exit (no staging).

OPTIONS
  --root <dir>            Repository root (default: found by walking up from this tool).
  --paths <file>          Path configuration (VspPaths.yaml); default: <root>\Config\VspPaths.yaml.
  --project <file>        Project descriptor (Project/Config.yaml).
  --assets <dir>          Assets directory (default: the project's configured one).
  --config <Debug|Release>  Configuration (default: Debug).
  --platform <x64>        Platform (default: x64).
  --output <dir>          Run directory for stage, package directory for pack.
  --msbuild <path>        Explicit MSBuild.exe (with --build / compile).
  --shader-source <dir>   Shader source directory (shaders).
  --hlslcc <path>         Explicit HLSLCC.exe (shaders).
  --runtime-source <dir>  Explicit .NET runtime source directory (stage).
  --build                 Compile before staging (legacy).
  --clean                 Delete the run directory before staging.
  --list                  Print the plan; write nothing.
  --dry-run               Report what import/pack would do; write nothing.
  --no-shaders            Skip the shader step of build/all (docs-only builds;
                          a normal build compiles its shaders and fails if one
                          does not produce a .vsfo container).
  --verbose               Log every step.
  --help                  Show this help.");

			Console.WriteLine();
			Console.WriteLine("EXIT CODES: 0 success, 1 a step failed or refused, 2 the command line is unusable.");
		}
	}
}
