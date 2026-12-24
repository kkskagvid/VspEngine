using System.Diagnostics;
using System.Text;

namespace AutoTest.Tests;

internal static class CliAllTests
{
    public static IEnumerable<TestEntry> All()
    {
        yield return new("CLI --all dry-run selects every declared stage and honours skip-stage and tag filters", AllSelection);
        yield return new("CLI --all executes enabled cases from disabled stages while a default run does not", AllRunsDisabledStages);
        yield return new("CLI --all is documented and rejected by validate and by an inline value", AllUsageErrors);
    }

    private const string PlanToml = """
        name = "All flag plan"
        [settings]
        artifacts = "out"
        reporters = []

        [[stages]]
        id = "smoke"
        title = "Smoke checks"

        [[stages]]
        id = "nightly"
        title = "Nightly checks"
        enabled = false

        [[cases]]
        id = "smoke-case"
        stage = "smoke"
        tags = ["quick"]
        [[cases.steps]]
        uses = "assert"
        actual = "x"
        expect = { equals = "x" }

        [[cases]]
        id = "nightly-case"
        stage = "nightly"
        tags = ["nightly"]
        [[cases.steps]]
        uses = "assert"
        actual = "x"
        expect = { equals = "x" }
        """;

    private static string LocateCli()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "autotest.cmd"))) directory = directory.Parent;
        string root = directory?.FullName ?? throw new Exception("Could not locate autotest.cmd above the test binary.");
        string exe = Path.Combine(root, "src", "AutoTest.Cli", "bin", "Release", "net10.0", "autotest.exe");
        AssertEx.True(File.Exists(exe), "the Release CLI executable must exist before running the --all tests");
        return exe;
    }

    private static async Task<(int ExitCode, string Stdout, string Stderr)> RunCliAsync(string exe, params string[] arguments)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = exe,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (string argument in arguments) startInfo.ArgumentList.Add(argument);
        using Process process = Process.Start(startInfo) ?? throw new InvalidOperationException("Could not start autotest.exe.");
        Task<string> stdout = process.StandardOutput.ReadToEndAsync();
        Task<string> stderr = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        return (process.ExitCode, await stdout, await stderr);
    }

    private static async Task AllSelection()
    {
        string exe = LocateCli();
        using var workspace = new TempWorkspace();
        string plan = workspace.Write("autotest.toml", PlanToml);

        var defaultRun = await RunCliAsync(exe, "run", "-c", plan, "--dry-run", "--no-color");
        AssertEx.Equal(0, defaultRun.ExitCode, defaultRun.Stderr);
        AssertEx.Contains("Dry run: 1 case(s) in 1 stage(s).", defaultRun.Stdout);
        AssertEx.Contains("smoke-case", defaultRun.Stdout);
        AssertEx.NotContains("nightly-case", defaultRun.Stdout);

        var allRun = await RunCliAsync(exe, "run", "-c", plan, "--all", "--dry-run", "--no-color");
        AssertEx.Equal(0, allRun.ExitCode, allRun.Stderr);
        AssertEx.Contains("Dry run: 2 case(s) in 2 stage(s).", allRun.Stdout);
        AssertEx.Contains("smoke-case", allRun.Stdout);
        AssertEx.Contains("nightly-case", allRun.Stdout);
        AssertEx.Contains("[nightly] Nightly checks", allRun.Stdout);

        var skipped = await RunCliAsync(exe, "run", "-c", plan, "--all", "--skip-stage", "nightly", "--dry-run", "--no-color");
        AssertEx.Equal(0, skipped.ExitCode, skipped.Stderr);
        AssertEx.Contains("Dry run: 1 case(s) in 1 stage(s).", skipped.Stdout);
        AssertEx.NotContains("nightly-case", skipped.Stdout);

        var tagged = await RunCliAsync(exe, "run", "-c", plan, "--all", "--tag", "nightly", "--dry-run", "--no-color");
        AssertEx.Equal(0, tagged.ExitCode, tagged.Stderr);
        AssertEx.Contains("Dry run: 1 case(s) in 1 stage(s).", tagged.Stdout);
        AssertEx.Contains("nightly-case", tagged.Stdout);
        AssertEx.NotContains("smoke-case", tagged.Stdout);

        var listed = await RunCliAsync(exe, "list", "-c", plan, "--all", "--no-color");
        AssertEx.Equal(0, listed.ExitCode, listed.Stderr);
        AssertEx.Contains("Selection: 2 case(s) in 2 stage(s)", listed.Stdout);
        AssertEx.Contains("nightly-case", listed.Stdout);
    }

    private static async Task AllRunsDisabledStages()
    {
        string exe = LocateCli();
        using var workspace = new TempWorkspace();
        string plan = workspace.Write("autotest.toml", PlanToml);

        var all = await RunCliAsync(exe, "run", "-c", plan, "--all", "--no-color", "--artifacts", workspace.PathOf("artifacts-all"));
        AssertEx.Equal(0, all.ExitCode, all.Stdout + all.Stderr);
        AssertEx.Contains("2 case(s) in 2 stage(s).", all.Stdout);
        AssertEx.Contains("PASS  smoke-case", all.Stdout);
        AssertEx.Contains("PASS  nightly-case", all.Stdout);
        AssertEx.Contains("[nightly] Nightly checks", all.Stdout);
        AssertEx.Contains("PASSED  2 passed", all.Stdout);

        var standard = await RunCliAsync(exe, "run", "-c", plan, "--no-color", "--artifacts", workspace.PathOf("artifacts-default"));
        AssertEx.Equal(0, standard.ExitCode, standard.Stdout + standard.Stderr);
        AssertEx.Contains("1 case(s) in 1 stage(s).", standard.Stdout);
        AssertEx.Contains("PASS  smoke-case", standard.Stdout);
        AssertEx.NotContains("nightly-case", standard.Stdout);
    }

    private static async Task AllUsageErrors()
    {
        string exe = LocateCli();
        using var workspace = new TempWorkspace();
        string plan = workspace.Write("autotest.toml", PlanToml);

        var help = await RunCliAsync(exe, "help");
        AssertEx.Equal(0, help.ExitCode, help.Stderr);
        AssertEx.Contains("--all", help.Stdout);
        AssertEx.Contains("Select every declared stage", help.Stdout);

        var validated = await RunCliAsync(exe, "validate", "-c", plan, "--all");
        AssertEx.Equal(2, validated.ExitCode, "validate refuses selection options");
        AssertEx.Contains("Selection options are not valid with validate", validated.Stderr);
        AssertEx.Contains("autotest: ", validated.Stderr);

        var inline = await RunCliAsync(exe, "run", "-c", plan, "--all=1");
        AssertEx.Equal(2, inline.ExitCode);
        AssertEx.Contains("Flag '--all' does not take a value.", inline.Stderr);
    }
}
