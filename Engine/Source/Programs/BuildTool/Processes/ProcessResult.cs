namespace BuildTool;

internal sealed record ProcessResult(int ExitCode, string Output = "", string Error = "")
{
	public void EnsureSuccess(string executable)
	{
		if (ExitCode != 0) throw new IOException($"'{executable}' exited with code {ExitCode}. {Error}".TrimEnd());
	}
}
