using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace VspEngine.BuildTool
{
	/// <summary>What running one tool produced: its exit code and both output streams.</summary>
	internal sealed class ProcessRunResult
	{
		/// <summary>Whether the process was started at all; false means the tool is missing.</summary>
		public bool Started { get; init; }

		/// <summary>The process exit code, or -1 when it was not started.</summary>
		public int ExitCode { get; init; } = -1;

		public string StandardOutput { get; init; } = string.Empty;

		public string StandardError { get; init; } = string.Empty;

		/// <summary>Why the process could not be started (or run); empty when it was.</summary>
		public string ErrorText { get; init; } = string.Empty;

		/// <summary>Both streams in the order they were captured, which is what a build log is.</summary>
		public string CombinedLog
		{
			get
			{
				StringBuilder builder = new StringBuilder(StandardOutput.Length + StandardError.Length + 2);
				builder.Append(StandardOutput);
				if (StandardError.Length > 0)
				{
					builder.Append('\n').Append(StandardError);
				}
				return builder.ToString();
			}
		}
	}

	/// <summary>
	/// RUNS ONE TOOL AND CAPTURES ITS OUTPUT.
	///
	/// The arguments are a LIST, never a command-line string: a path with a space
	/// in it (the Visual Studio installation path always has one) then needs no
	/// quoting, and a caller cannot inject an argument through a path it was
	/// given. The streams are read asynchronously while the process runs, so a
	/// compiler that writes more than a pipe buffer cannot deadlock the tool.
	///
	/// Nothing throws: a missing executable is a result with the reason, because
	/// "the tool is not installed" is a state to report, not an exception to
	/// unwind through the middle of a build.
	/// </summary>
	internal static class ProcessRunner
	{
		public static ProcessRunResult Run(
			string executablePath,
			IReadOnlyList<string> argumentList,
			string workingDirectory,
			IReadOnlyDictionary<string, string>? environmentVariables = null)
		{
			if (string.IsNullOrWhiteSpace(executablePath))
			{
				return new ProcessRunResult { ErrorText = "no executable was named" };
			}

			if (!File.Exists(executablePath))
			{
				return new ProcessRunResult { ErrorText = "the executable '" + executablePath + "' does not exist" };
			}

			try
			{
				ProcessStartInfo startInfo = new ProcessStartInfo
				{
					FileName = executablePath,
					WorkingDirectory = string.IsNullOrWhiteSpace(workingDirectory)
						? Environment.CurrentDirectory
						: workingDirectory,
					RedirectStandardOutput = true,
					RedirectStandardError = true,
					UseShellExecute = false,
					CreateNoWindow = true,
				};

				foreach (string argument in argumentList)
				{
					startInfo.ArgumentList.Add(argument);
				}

				if (environmentVariables != null)
				{
					foreach (KeyValuePair<string, string> environmentVariable in environmentVariables)
					{
						startInfo.Environment[environmentVariable.Key] = environmentVariable.Value;
					}
				}

				using (Process process = new Process { StartInfo = startInfo })
				{
					if (!process.Start())
					{
						return new ProcessRunResult { ErrorText = "the executable '" + executablePath + "' could not be started" };
					}

					System.Threading.Tasks.Task<string> standardOutputTask = process.StandardOutput.ReadToEndAsync();
					System.Threading.Tasks.Task<string> standardErrorTask = process.StandardError.ReadToEndAsync();
					process.WaitForExit();

					return new ProcessRunResult
					{
						Started = true,
						ExitCode = process.ExitCode,
						StandardOutput = standardOutputTask.GetAwaiter().GetResult() ?? string.Empty,
						StandardError = standardErrorTask.GetAwaiter().GetResult() ?? string.Empty,
					};
				}
			}
			catch (Exception exception)
			{
				return new ProcessRunResult
				{
					ErrorText = "the executable '" + executablePath + "' could not be run: " + exception.Message,
				};
			}
		}
	}
}
