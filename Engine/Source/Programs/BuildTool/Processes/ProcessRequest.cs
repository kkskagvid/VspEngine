namespace BuildTool;

internal sealed record ProcessRequest(string Executable, IReadOnlyList<string> Arguments,
	string? WorkingDirectory = null, bool CaptureOutput = false);
