namespace BuildTool;

internal sealed record ProcessRequest(string Executable, IReadOnlyList<string> Arguments,
	string? WorkingDirectory = null, bool CaptureOutput = false, TextWriter? BuildLog = null, bool Verbose = false,
	string? ToolDirectory = null);
