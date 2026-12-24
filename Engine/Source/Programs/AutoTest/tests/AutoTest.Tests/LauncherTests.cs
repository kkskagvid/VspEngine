using System.Diagnostics;

namespace AutoTest.Tests;

internal static class LauncherTests
{
    public static IEnumerable<TestEntry> All()
    {
        yield return new("autotest.cmd propagates failing and passing plan exit codes", CmdLauncherExitCodes);
    }

    private static async Task<int> RunLauncherAsync(string script, string planPath)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = "cmd.exe",
            Arguments = "/d /s /c \"\"" + script + "\" run \"" + planPath + "\" --no-color\"",
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        using Process process = Process.Start(startInfo) ?? throw new InvalidOperationException("Could not start cmd.exe.");
        Task<string> stdout = process.StandardOutput.ReadToEndAsync();
        Task<string> stderr = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        _ = await stdout;
        _ = await stderr;
        return process.ExitCode;
    }

    private static async Task CmdLauncherExitCodes()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "autotest.cmd"))) directory = directory.Parent;
        string root = directory?.FullName ?? throw new Exception("Could not locate autotest.cmd above the test binary.");
        string script = Path.Combine(root, "autotest.cmd");
        string exe = Path.Combine(root, "src", "AutoTest.Cli", "bin", "Release", "net10.0", "autotest.exe");
        AssertEx.True(File.Exists(exe), "the Release CLI executable must exist before running the launcher test");

        using var workspace = new TempWorkspace();
        workspace.Write("fail.toml", "[settings]\nreporters = []\n[[cases]]\nid = \"f\"\n[[cases.steps]]\nuses = \"assert\"\nactual = \"no\"\nexpect = { equals = \"yes\" }\n");
        workspace.Write("pass.toml", "[settings]\nreporters = []\n[[cases]]\nid = \"p\"\n[[cases.steps]]\nuses = \"assert\"\nactual = \"x\"\nexpect = { equals = \"x\" }\n");
        int failed = await RunLauncherAsync(script, workspace.PathOf("fail.toml"));
        AssertEx.Equal(1, failed, "autotest.cmd must return the failing plan's exit code");
        int passed = await RunLauncherAsync(script, workspace.PathOf("pass.toml"));
        AssertEx.Equal(0, passed, "autotest.cmd must return zero for a passing plan");
    }
}
