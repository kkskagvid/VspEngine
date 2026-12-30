using System.Diagnostics;

namespace BuildTool;

internal sealed class ProcessRunner : IProcessRunner
{
	public ProcessResult Run(ProcessRequest request)
	{
		var start = new ProcessStartInfo(request.Executable)
		{
			UseShellExecute = false,
			CreateNoWindow = request.CaptureOutput,
			RedirectStandardOutput = request.CaptureOutput,
			RedirectStandardError = request.CaptureOutput
		};
		if (request.WorkingDirectory != null) start.WorkingDirectory = request.WorkingDirectory;
		if (request.ToolDirectory != null)
			start.Environment["PATH"] = request.ToolDirectory + Path.PathSeparator + start.Environment["PATH"];
		foreach (string argument in request.Arguments) start.ArgumentList.Add(argument);
		using var process = Process.Start(start) ?? throw new IOException($"Could not start '{request.Executable}'.");
		if (request.BuildLog != null)
		{
			string? arguments = request.Verbose ? string.Join(' ', request.Arguments.Select(a => a.Contains(' ') ? $"\"{a}\"" : a))
				: request.Arguments.LastOrDefault();
			request.BuildLog.WriteLine($"BuildTool compile -> {Path.GetFileName(request.Executable)} [{process.Id}] {arguments}");
		}

		// Drain both pipes while the child runs, including large compiler diagnostics.
		var output = request.CaptureOutput ? process.StandardOutput.ReadToEndAsync() : null;
		var error = request.CaptureOutput ? process.StandardError.ReadToEndAsync() : null;
		process.WaitForExit();
		return new ProcessResult(process.ExitCode, output?.GetAwaiter().GetResult() ?? "", error?.GetAwaiter().GetResult() ?? "");
	}
}
