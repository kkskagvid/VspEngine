using System.Net;
using System.Net.Sockets;
using System.Text;
using AutoTest.Core.Model;
using AutoTest.Core.Runtime;
using AutoTest.Core.Steps;

namespace AutoTest.Tests;

internal static class StepHandlerTests
{
    public static IEnumerable<TestEntry> All()
    {
        yield return new("process step captures stdout, stderr, exit code and artifacts", ProcessSuccess);
        yield return new("process step checks expected exit codes and reports mismatch", ProcessExitCodes);
        yield return new("process step evaluates every stdout and stderr expectation", ProcessExpectationFailure);
        yield return new("process start failure is an error and a slow child times out", ProcessFailures);
        yield return new("process step passes environment, stdin and working directory", ProcessInputsAndContext);
        yield return new("file steps write, read, assert and allow a missing optional file", FileHappyPath);
        yield return new("file discovery sorts and selects deterministically", FileDiscovery);
        yield return new("find_file includes empty directories when asked and reports is_directory and directory", FindFileDirectories);
        yield return new("file mutation steps copy, create and delete paths", FileMutationsAndRefusal);
        yield return new("read_file missing a required file is an assertion failure", ReadFileMissing);
        yield return new("continue_on_error collects more failures without hiding them", ContinueOnError);
        yield return new("unknown step options are surfaced as an errored step", UnknownOptions);
        yield return new("http step reads a local response and checks its status and body", HttpStep);
        yield return new("process step decodes configured legacy Windows encodings", ProcessEncodingOption);
        yield return new("process step times out while a large stdin write is backpressured", ProcessStdinBackpressureTimeout);
        yield return new("process step times out when a grandchild keeps stdout open", ProcessGrandchildPipeTimeout);
        yield return new("grandchild processes are terminated and release their locks after step timeout", ProcessGrandchildCleanup);
        yield return new("file steps honor cancellation before copying, deleting, creating and searching", FileCancellation);
        yield return new("failed step data stays readable after continue_on_error", FailedStepDataIsRegistered);
    }

    private static TestPlan PlanWithStep(TempWorkspace workspace, string stepOptions, string settings = "")
    {
        string toml = settings + "[[cases]]\nid = \"probe\"\n[[cases.steps]]\n" + stepOptions;
        return TestSupport.LoadToml(workspace, toml);
    }

    private static async Task<RunObservation> RunStepAsync(TempWorkspace workspace, string stepOptions, string settings = "", CancellationToken cancellationToken = default)
    {
        TestPlan plan = PlanWithStep(workspace, stepOptions, settings);
        return await TestSupport.RunAsync(plan, reports: false, cancellationToken: cancellationToken);
    }

    private static async Task ProcessSuccess()
    {
        using var workspace = new TempWorkspace();
        string step = "id = \"echo\"\nname = \"Echo child\"\nuses = \"process\"\n" + TestSupport.ChildArgs("--child-echo", "hello", "world") + "\n" + """
            expected_exit_codes = [0]
            stdout = { contains = ["echo:hello|world"], matches = ["^echo:hello[|]world"] }
            stderr = { contains = ["stderr:child"] }
            """;
        var observation = await RunStepAsync(workspace, step);
        TestRunResult result = observation.Result;
        AssertEx.Equal(0, result.ExitCode, observation.ConsoleText);
        StepResult stepResult = TestSupport.OnlyStep(observation);
        AssertEx.True(stepResult.Passed, "process step passed");
        AssertEx.Equal(4, stepResult.Checks.Count, "exit + two stdout + one stderr checks");
        AssertEx.Equal(0, Convert.ToInt32(stepResult.Data["exit_code"]));
        AssertEx.Equal("echo:hello|world", ((string)stepResult.Data["stdout"]!).Trim());
        AssertEx.Equal("stderr:child", ((string)stepResult.Data["stderr"]!).Trim());
        string stdoutFile = (string)stepResult.Data["stdout_file"]!;
        string stderrFile = (string)stepResult.Data["stderr_file"]!;
        AssertEx.True(File.Exists(stdoutFile), "stdout artifact exists");
        AssertEx.Equal((string)stepResult.Data["stdout"]!, File.ReadAllText(stdoutFile));
        AssertEx.True(File.Exists(stderrFile), "stderr artifact exists");
        AssertEx.Equal("probe", result.Cases[0].CaseId);
        AssertEx.Equal("Echo child", stepResult.DisplayName);
        AssertEx.Contains("PASS  probe", observation.ConsoleText);
    }

    private static async Task ProcessExitCodes()
    {
        using var workspace = new TempWorkspace();
        string accepted = "id = \"exit7\"\nuses = \"process\"\n" + TestSupport.ChildArgs("--child-exit", "7") + "\nexpected_exit_codes = [7, 8]\nstdout = { contains = [\"exiting:7\"] }\n";
        var ok = await RunStepAsync(workspace, accepted);
        AssertEx.Equal(0, ok.Result.ExitCode, ok.ConsoleText);
        AssertEx.Equal(7, Convert.ToInt32(ok.Result.Cases[0].Steps[0].Data["exit_code"]));

        string rejected = "id = \"exit7\"\nuses = \"process\"\n" + TestSupport.ChildArgs("--child-exit", "7") + "\n";
        var bad = await RunStepAsync(workspace, rejected);
        AssertEx.Equal(1, bad.Result.ExitCode);
        AssertEx.Equal(TestStatus.Failed, bad.Result.Cases[0].Status);
        StepResult failed = bad.Result.Cases[0].Steps[0];
        AssertEx.Equal(StepFailureKind.Assertion, failed.FailureKind);
        AssertEx.Contains("code 7", failed.Error!);
        AssertEx.Equal(1, failed.FailedChecks.Count());
        AssertEx.Contains("exit code is one of [0]", failed.FailedChecks.First().Name);
        AssertEx.Contains("FAIL  probe", bad.ConsoleText);
        AssertEx.Contains("artifact: ", bad.ConsoleText);
    }

    private static async Task ProcessExpectationFailure()
    {
        using var workspace = new TempWorkspace();
        string step = "id = \"echo\"\nuses = \"process\"\n" + TestSupport.ChildArgs("--child-echo", "actual") + "\n" + """
            stdout = { contains = ["absent"], not_contains = ["echo:"], matches = ["^nope$"], not_matches = ["actual"] }
            """;
        var observation = await RunStepAsync(workspace, step);
        AssertEx.Equal(1, observation.Result.ExitCode);
        StepResult failed = observation.Result.Cases[0].Steps[0];
        AssertEx.Equal(4, failed.FailedChecks.Count(), "all four failing expectations are retained");
        AssertEx.Equal(5, failed.Checks.Count, "four failed text checks plus passing exit check");
        AssertEx.True(failed.Checks.Any(check => check.Passed && check.Name.StartsWith("exit code", StringComparison.Ordinal)), "exit check passed");
        AssertEx.Contains("Expected substring was not found", failed.FailedChecks.ElementAt(0).Message!);
        AssertEx.Contains("Forbidden substring was found", failed.FailedChecks.ElementAt(1).Message!);
        AssertEx.Contains("did not match", failed.FailedChecks.ElementAt(2).Message!);
        AssertEx.Contains("Forbidden regular expression matched", failed.FailedChecks.ElementAt(3).Message!);
        AssertEx.True(File.Exists((string)failed.Data["stdout_file"]!), "stdout still saved on assertion failure");
    }

    private static async Task ProcessFailures()
    {
        using var workspace = new TempWorkspace();
        string missing = "id = \"missing\"\nuses = \"process\"\ncommand = \"autotest-no-such-executable-92EF\"\n";
        var startFailure = await RunStepAsync(workspace, missing);
        AssertEx.Equal(1, startFailure.Result.ExitCode);
        AssertEx.Equal(TestStatus.Error, startFailure.Result.Cases[0].Status);
        StepResult missingStep = startFailure.Result.Cases[0].Steps[0];
        AssertEx.Equal(StepFailureKind.Error, missingStep.FailureKind);
        AssertEx.Contains("Could not start", missingStep.Error!);

        string slow = "id = \"slow\"\nuses = \"process\"\ntimeout = \"150ms\"\n" + TestSupport.ChildArgs("--child-sleep", "10000") + "\n";
        var started = System.Diagnostics.Stopwatch.StartNew();
        var timeout = await RunStepAsync(workspace, slow);
        started.Stop();
        AssertEx.True(started.Elapsed < TimeSpan.FromSeconds(6), $"timeout returned promptly ({started.Elapsed})");
        AssertEx.Equal(1, timeout.Result.ExitCode);
        AssertEx.Equal(TestStatus.TimedOut, timeout.Result.Cases[0].Status);
        AssertEx.Equal(StepFailureKind.Timeout, timeout.Result.Cases[0].Steps[0].FailureKind);
        AssertEx.Contains("timed out", timeout.Result.Cases[0].Steps[0].Error!);
    }

    private static async Task ProcessInputsAndContext()
    {
        using var workspace = new TempWorkspace();
        Directory.CreateDirectory(workspace.PathOf("work"));
        string expectedCwd = workspace.PathOf("work");
        var builder = new StringBuilder();
        builder.AppendLine("[[cases]]");
        builder.AppendLine("id = \"probe\"");
        builder.AppendLine("[[cases.steps]]");
        builder.AppendLine("id = \"env\"");
        builder.AppendLine("uses = \"process\"");
        builder.AppendLine(TestSupport.ChildArgs("--child-env", "AUTOTEST_CHILD_VALUE"));
        builder.AppendLine("env = { AUTOTEST_CHILD_VALUE = \"value-from-plan\" }");
        builder.AppendLine("stdout = { contains = [\"AUTOTEST_CHILD_VALUE=value-from-plan\"] }");
        builder.AppendLine("[[cases.steps]]");
        builder.AppendLine("id = \"stdin\"");
        builder.AppendLine("uses = \"process\"");
        builder.AppendLine(TestSupport.ChildArgs("--child-cat"));
        builder.AppendLine("stdin = \"hello stdin\"");
        builder.AppendLine("stdout = { equals = \"cat:hello stdin\" }");
        builder.AppendLine("[[cases.steps]]");
        builder.AppendLine("id = \"cwd\"");
        builder.AppendLine("uses = \"process\"");
        builder.AppendLine("working_directory = \"work\"");
        builder.AppendLine(TestSupport.ChildArgs("--child-cwd"));
        TestPlan plan = TestSupport.LoadToml(workspace, builder.ToString());
        var observation = await TestSupport.RunAsync(plan, reports: false);
        AssertEx.Equal(0, observation.Result.ExitCode, observation.ConsoleText);
        StepResult[] steps = observation.Result.Cases[0].Steps.ToArray();
        AssertEx.Equal(3, steps.Length);
        AssertEx.Equal("AUTOTEST_CHILD_VALUE=value-from-plan", ((string)steps[0].Data["stdout"]!).Trim());
        AssertEx.Equal("cat:hello stdin", ((string)steps[1].Data["stdout"]!).Trim());
        AssertEx.Equal(Path.GetFullPath(expectedCwd), ((string)steps[2].Data["stdout"]!).Trim());
    }

    private static async Task FileHappyPath()
    {
        using var workspace = new TempWorkspace();
        string toml = """
            [[cases]]
            id = "files"
            [[cases.steps]]
            id = "write"
            uses = "write_file"
            path = "tmp/a.txt"
            content = "first line\nsecond line\n"
            [[cases.steps]]
            id = "read"
            uses = "read_file"
            path = "tmp/a.txt"
            content = { contains = ["first line"], matches = ["second line"] }
            [[cases.steps]]
            id = "exact"
            uses = "assert"
            actual = "{{ steps.read.content }}"
            label = "file text"
            expect = { equals = "first line\nsecond line\n" }
            [[cases.steps]]
            id = "missing"
            uses = "read_file"
            path = "tmp/not-there.txt"
            required = false
            """;
        var observation = await TestSupport.RunAsync(TestSupport.LoadToml(workspace, toml), reports: false);
        AssertEx.Equal(0, observation.Result.ExitCode, observation.ConsoleText);
        StepResult[] steps = observation.Result.Cases[0].Steps.ToArray();
        AssertEx.Equal(4, steps.Length);
        AssertEx.Equal("first line\nsecond line\n", steps[1].Data["content"]);
        AssertEx.Equal(3, steps[1].Checks.Count, "file exists + two content expectations");
        AssertEx.Equal(false, steps[3].Data["exists"]);
        AssertEx.Equal(true, File.Exists(workspace.PathOf("tmp/a.txt")));
    }

    private static async Task FileDiscovery()
    {
        using var workspace = new TempWorkspace();
        string older = workspace.Write("files/old.log", "old");
        string newer = workspace.Write("files/new.log", "new");
        workspace.Write("files/note.txt", "not a log");
        string deep = workspace.Write("files/nested/deep.log", "deep");
        File.SetLastWriteTimeUtc(older, new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        File.SetLastWriteTimeUtc(newer, new DateTime(2021, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        File.SetLastWriteTimeUtc(deep, new DateTime(2019, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        var builder = new StringBuilder();
        builder.AppendLine("[[cases]]");
        builder.AppendLine("id = \"find\"");
        builder.AppendLine("[[cases.steps]]");
        builder.AppendLine("id = \"newest\"");
        builder.AppendLine("uses = \"find_file\"");
        builder.AppendLine("directory = \"files\"");
        builder.AppendLine("pattern = \"*.log\"");
        builder.AppendLine("sort = \"modified_desc\"");
        builder.AppendLine("[[cases.steps]]");
        builder.AppendLine("id = \"named\"");
        builder.AppendLine("uses = \"find_file\"");
        builder.AppendLine("directory = \"files\"");
        builder.AppendLine("pattern = \"*.log\"");
        builder.AppendLine("sort = \"name_desc\"");
        builder.AppendLine("[[cases.steps]]");
        builder.AppendLine("id = \"none\"");
        builder.AppendLine("uses = \"find_file\"");
        builder.AppendLine("directory = \"files\"");
        builder.AppendLine("pattern = \"*.md\"");
        builder.AppendLine("required = false");
        var observation = await TestSupport.RunAsync(TestSupport.LoadToml(workspace, builder.ToString()), reports: false);
        AssertEx.Equal(0, observation.Result.ExitCode, observation.ConsoleText);
        StepResult[] steps = observation.Result.Cases[0].Steps.ToArray();
        AssertEx.Equal(3, steps[0].Data["count"]);
        AssertEx.Equal(Path.GetFullPath(newer), steps[0].Data["path"]);
        AssertEx.Equal("new.log", steps[0].Data["name"]);
        AssertEx.Equal("new.log", steps[0].Data["relative_path"]);
        AssertEx.Equal("old.log", steps[1].Data["name"]);
        AssertEx.Equal(0, steps[2].Data["count"]);
        AssertEx.Equal(string.Empty, steps[2].Data["path"]);
        AssertEx.True(steps[2].Passed, "required=false allows zero matches");
    }

    private static async Task FindFileDirectories()
    {
        using var workspace = new TempWorkspace();
        Directory.CreateDirectory(workspace.PathOf("tree/empty-dir"));
        Directory.CreateDirectory(workspace.PathOf("tree/sub/child-dir"));
        workspace.Write("tree/other.log", "x");
        workspace.Write("tree/sub/a.log", "y");
        var builder = new StringBuilder();
        builder.AppendLine("[[cases]]");
        builder.AppendLine("id = \"dirs\"");
        builder.AppendLine("[[cases.steps]]");
        builder.AppendLine("id = \"withdirs\"");
        builder.AppendLine("uses = \"find_file\"");
        builder.AppendLine("directory = \"tree\"");
        builder.AppendLine("pattern = \"*-dir\"");
        builder.AppendLine("include_directories = true");
        builder.AppendLine("sort = \"name_asc\"");
        builder.AppendLine("[[cases.steps]]");
        builder.AppendLine("id = \"filesonly\"");
        builder.AppendLine("uses = \"find_file\"");
        builder.AppendLine("directory = \"tree\"");
        builder.AppendLine("pattern = \"*-dir\"");
        builder.AppendLine("include_directories = false");
        builder.AppendLine("required = false");
        builder.AppendLine("[[cases.steps]]");
        builder.AppendLine("id = \"emptydir\"");
        builder.AppendLine("uses = \"find_file\"");
        builder.AppendLine("directory = \"tree\"");
        builder.AppendLine("pattern = \"empty-dir\"");
        builder.AppendLine("include_directories = true");
        var observation = await TestSupport.RunAsync(TestSupport.LoadToml(workspace, builder.ToString()), reports: false);
        AssertEx.Equal(0, observation.Result.ExitCode, observation.ConsoleText);
        StepResult[] steps = observation.Result.Cases[0].Steps.ToArray();
        AssertEx.Equal(3, steps.Length);
        AssertEx.Equal(2, steps[0].Data["count"]);
        AssertEx.Equal("child-dir", steps[0].Data["name"]);
        AssertEx.Equal("sub/child-dir", steps[0].Data["relative_path"]);
        AssertEx.Equal(true, steps[0].Data["is_directory"]);
        AssertEx.Equal(workspace.PathOf("tree/sub"), steps[0].Data["directory"]);
        AssertEx.Equal(workspace.PathOf("tree/sub/child-dir"), steps[0].Data["path"]);
        AssertEx.Equal(2, ((List<object?>)steps[0].Data["paths"]!).Count, "both directories are listed in paths");
        AssertEx.Equal(0, steps[1].Data["count"], "directories are excluded unless include_directories is set");
        AssertEx.Equal(false, steps[1].Data["is_directory"]);
        AssertEx.Equal(string.Empty, steps[1].Data["path"]);
        AssertEx.Equal(1, steps[2].Data["count"]);
        AssertEx.Equal("empty-dir", steps[2].Data["name"]);
        AssertEx.Equal(true, steps[2].Data["is_directory"]);
        AssertEx.Equal(workspace.PathOf("tree"), steps[2].Data["directory"]);
        AssertEx.Equal(workspace.PathOf("tree/empty-dir"), steps[2].Data["path"]);
        AssertEx.True(Directory.Exists((string)steps[2].Data["path"]!), "the matched optional directory exists");
        AssertEx.Equal(0, Directory.GetFileSystemEntries(workspace.PathOf("tree/empty-dir")).Length, "the matched directory is empty");
    }

    private static async Task FileMutationsAndRefusal()
    {
        using var workspace = new TempWorkspace();
        workspace.Write("fixture.txt", "copied content");
        string toml = """
            [[cases]]
            id = "mutations"
            [[cases.steps]]
            uses = "make_directory"
            path = "prepared/work"
            [[cases.steps]]
            uses = "write_file"
            path = "prepared/work/a.txt"
            content = "a"
            [[cases.steps]]
            uses = "copy_file"
            source = "fixture.txt"
            destination = "prepared/copy.txt"
            [[cases.steps]]
            uses = "delete_path"
            path = "prepared/work"
            recursive = true
            [[cases.steps]]
            uses = "read_file"
            path = "prepared/work/a.txt"
            required = false
            [[cases.steps]]
            uses = "read_file"
            path = "prepared/copy.txt"
            content = { equals = "copied content" }
            """;
        var observation = await TestSupport.RunAsync(TestSupport.LoadToml(workspace, toml), reports: false);
        AssertEx.Equal(0, observation.Result.ExitCode, observation.ConsoleText);
        AssertEx.False(Directory.Exists(workspace.PathOf("prepared/work")), "recursive directory delete");
        AssertEx.Equal("copied content", File.ReadAllText(workspace.PathOf("prepared/copy.txt")));

        workspace.Write("present.txt", "keep me");
        string refused = "[[cases]]\nid=\"refuse\"\n[[cases.steps]]\nuses=\"write_file\"\npath=\"present.txt\"\ncontent=\"new\"\noverwrite=false\n";
        var refusedRun = await TestSupport.RunAsync(TestSupport.LoadToml(workspace, refused), reports: false);
        AssertEx.Equal(1, refusedRun.Result.ExitCode);
        AssertEx.Contains("Refusing to overwrite", refusedRun.Result.Cases[0].Error!);
        AssertEx.Equal("keep me", File.ReadAllText(workspace.PathOf("present.txt")));
    }

    private static async Task ReadFileMissing()
    {
        using var workspace = new TempWorkspace();
        var observation = await RunStepAsync(workspace, "id=\"missing\"\nuses=\"read_file\"\npath=\"no-such.txt\"\n");
        AssertEx.Equal(1, observation.Result.ExitCode);
        StepResult step = TestSupport.OnlyStep(observation);
        AssertEx.Equal(StepFailureKind.Assertion, step.FailureKind);
        AssertEx.Contains("File not found", step.Error!);
        AssertEx.Equal("file exists", step.FailedChecks.Single().Name);
        AssertEx.Equal(false, step.Data["exists"]);
    }

    private static async Task ContinueOnError()
    {
        using var workspace = new TempWorkspace();
        string toml = """
            [[cases]]
            id = "collect"
            [[cases.steps]]
            id = "first"
            uses = "assert"
            actual = "no"
            expect = { equals = "yes" }
            continue_on_error = true
            [[cases.steps]]
            id = "second"
            uses = "assert"
            actual = "x"
            expect = { equals = "x" }
            [[cases.steps]]
            id = "third"
            uses = "assert"
            actual = "left"
            expect = { contains = ["right"] }
            continue_on_error = true
            [[cases.steps]]
            id = "fourth"
            uses = "assert"
            actual = "after"
            expect = { equals = "after" }
            """;
        var observation = await TestSupport.RunAsync(TestSupport.LoadToml(workspace, toml), reports: false);
        AssertEx.Equal(1, observation.Result.ExitCode);
        StepResult[] steps = observation.Result.Cases[0].Steps.ToArray();
        AssertEx.Equal(4, steps.Length, "continues only through opted-in failures");
        AssertEx.Equal("first,third", string.Join(",", steps.Where(step => !step.Passed).Select(step => step.StepId)));
        AssertEx.Equal("second,fourth", string.Join(",", steps.Where(step => step.Passed).Select(step => step.StepId)));
        AssertEx.Contains("first", observation.Result.Cases[0].Error!);
        AssertEx.Contains("third", observation.Result.Cases[0].Error!);
    }

    private static async Task UnknownOptions()
    {
        using var workspace = new TempWorkspace();
        string toml = """
            [[cases]]
            id = "typo"
            [[cases.steps]]
            uses = "assert"
            actual = "x"
            extra = true
            expect = { equals = "x" }
            """;
        var observation = await TestSupport.RunAsync(TestSupport.LoadToml(workspace, toml), reports: false);
        AssertEx.Equal(1, observation.Result.ExitCode);
        AssertEx.Equal(TestStatus.Error, observation.Result.Cases[0].Status);
        AssertEx.Equal(StepFailureKind.Error, observation.Result.Cases[0].Steps[0].FailureKind);
        AssertEx.Contains("Unknown option 'extra'", observation.Result.Cases[0].Steps[0].Error!);
    }

    private static async Task HttpStep()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        Task server = Task.Run(async () =>
        {
            using TcpClient client = await listener.AcceptTcpClientAsync();
            await using NetworkStream stream = client.GetStream();
            var buffer = new byte[4096];
            int received = await stream.ReadAsync(buffer);
            AssertEx.True(received > 0, "HTTP test server received the request");
            byte[] response = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: text/plain\r\nContent-Length: 11\r\nConnection: close\r\n\r\nhello world");
            await stream.WriteAsync(response);
        });
        try
        {
            using var workspace = new TempWorkspace();
            string step = "id = \"health\"\nuses = \"http\"\nurl = \"http://127.0.0.1:" + port + "/health\"\nexpected_status = [200]\nresponse = { contains = [\"hello world\"] }\n";
            var observation = await RunStepAsync(workspace, step);
            AssertEx.Equal(0, observation.Result.ExitCode, observation.ConsoleText);
            StepResult result = TestSupport.OnlyStep(observation);
            AssertEx.Equal(200, Convert.ToInt32(result.Data["status_code"]));
            AssertEx.Equal("hello world", result.Data["body"]);
            await server;
        }
        finally
        {
            listener.Stop();
        }
    }

    private static async Task ProcessEncodingOption()
    {
        using var workspace = new TempWorkspace();
        // GBK bytes for 你好.
        string gbkStep = "id = \"gbk\"\nuses = \"process\"\n" + TestSupport.ChildArgs("--child-bytes", "C4E3BAC3") + "\nencoding = \"gbk\"\nstdout = { contains = [\"你好\"] }\n";
        var gbk = await RunStepAsync(workspace, gbkStep);
        AssertEx.Equal(0, gbk.Result.ExitCode, gbk.ConsoleText);
        AssertEx.Equal("你好", ((string)TestSupport.OnlyStep(gbk).Data["stdout"]!).Trim());

        string codePageStep = "id = \"cp936\"\nuses = \"process\"\n" + TestSupport.ChildArgs("--child-bytes", "C4E3BAC3") + "\nencoding = \"936\"\nstdout = { contains = [\"你好\"] }\n";
        var codePage = await RunStepAsync(workspace, codePageStep);
        AssertEx.Equal(0, codePage.Result.ExitCode, codePage.ConsoleText);

        // The default remains UTF-8, so legacy bytes decode with replacement characters unless configured.
        string defaultStep = "id = \"utf8\"\nuses = \"process\"\n" + TestSupport.ChildArgs("--child-bytes", "C4E3BAC3") + "\nstdout = { contains = [\"你好\"] }\n";
        var lossy = await RunStepAsync(workspace, defaultStep);
        AssertEx.Equal(1, lossy.Result.ExitCode);
        AssertEx.Contains("\uFFFD", (string)TestSupport.OnlyStep(lossy).Data["stdout"]!);

        string utf8Step = "id = \"utf8\"\nuses = \"process\"\n" + TestSupport.ChildArgs("--child-bytes", "E4BDA0E5A5BD") + "\nstdout = { contains = [\"你好\"] }\n";
        var utf8 = await RunStepAsync(workspace, utf8Step);
        AssertEx.Equal(0, utf8.Result.ExitCode, utf8.ConsoleText);

        string unknownStep = "id = \"bad\"\nuses = \"process\"\n" + TestSupport.ChildArgs("--child-echo", "x") + "\nencoding = \"no-such-encoding\"\n";
        var invalid = await RunStepAsync(workspace, unknownStep);
        AssertEx.Equal(TestStatus.Error, invalid.Result.Cases[0].Status);
        AssertEx.Contains("not a known encoding", TestSupport.OnlyStep(invalid).Error!);
    }

    private static async Task ProcessStdinBackpressureTimeout()
    {
        using var workspace = new TempWorkspace();
        string stdin = new string('A', 200_000);
        string step = "id = \"spawn\"\nuses = \"process\"\ntimeout = \"300ms\"\n" + TestSupport.ChildArgs("--child-sleep", "8000") + "\nstdin = " + TestSupport.Q(stdin) + "\n";
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var observation = await RunStepAsync(workspace, step);
        watch.Stop();
        AssertEx.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"stdin backpressure returned promptly ({watch.Elapsed})");
        AssertEx.Equal(1, observation.Result.ExitCode);
        AssertEx.Equal(TestStatus.TimedOut, observation.Result.Cases[0].Status);
        AssertEx.Equal(StepFailureKind.Timeout, TestSupport.OnlyStep(observation).FailureKind);
    }

    private static async Task ProcessGrandchildPipeTimeout()
    {
        using var workspace = new TempWorkspace();
        (string command, string[] prefixArgs) = TestSupport.SelfCommand();
        string childCommand = string.Join(" ", new[] { command }.Concat(prefixArgs).Concat(["--child-sleep", "6000"]).Select(value => "\"" + value + "\""));
        workspace.Write("holder.cmd", "@echo off\r\nstart \"\" /b " + childCommand + "\r\nexit /b 0\r\n");
        string step = "id = \"spawn\"\nuses = \"process\"\ntimeout = \"300ms\"\ncommand = \"cmd.exe\"\nargs = [\"/c\", \"holder.cmd\"]\n";
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var observation = await RunStepAsync(workspace, step, "[settings]\nartifacts = \"out\"\nreporters = []\n");
        watch.Stop();
        AssertEx.True(watch.Elapsed < TimeSpan.FromSeconds(3.5), $"grandchild-held stdout returned promptly ({watch.Elapsed})");
        AssertEx.Equal(1, observation.Result.ExitCode, observation.ConsoleText);
        AssertEx.Equal(TestStatus.TimedOut, observation.Result.Cases[0].Status);
        AssertEx.Equal(StepFailureKind.Timeout, TestSupport.OnlyStep(observation).FailureKind);
    }

    private static async Task FileCancellation()
    {
        using var workspace = new TempWorkspace();
        workspace.Write("fixture.txt", "copied content");
        workspace.Write("tree/nested.txt", "nested");
        TestPlan plan = TestSupport.LoadToml(workspace, "[[cases]]\nid = \"cancelled\"\n[[cases.steps]]\nuses = \"assert\"\nactual = \"x\"\nexpect = { equals = \"x\" }\n");
        SelectedPlan selected = TestSelector.Select(plan);
        var context = new TestExecutionContext(plan, selected.Stages[0], plan.Cases[0], "run", workspace.PathOf("case"), workspace.PathOf("case"));
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        StepInvocation Invocation(string kind, Dictionary<string, object?> options)
            => new(plan.Cases[0], new StepDefinition("step", "step", kind, null, null, false, options), context);

        await AssertEx.ThrowsAsync<OperationCanceledException>(() => new CopyFileStepHandler().ExecuteAsync(
            Invocation("copy_file", new() { ["source"] = "fixture.txt", ["destination"] = "copied.txt" }), cancellation.Token));
        AssertEx.False(File.Exists(workspace.PathOf("copied.txt")), "canceled copy must not create a destination file");
        await AssertEx.ThrowsAsync<OperationCanceledException>(() => new DeletePathStepHandler().ExecuteAsync(
            Invocation("delete_path", new() { ["path"] = "tree", ["recursive"] = true }), cancellation.Token));
        AssertEx.True(Directory.Exists(workspace.PathOf("tree")), "canceled delete must not remove the directory");
        await AssertEx.ThrowsAsync<OperationCanceledException>(() => new FindFileStepHandler().ExecuteAsync(
            Invocation("find_file", new() { ["directory"] = ".", ["pattern"] = "*.txt" }), cancellation.Token));
        await AssertEx.ThrowsAsync<OperationCanceledException>(() => new MakeDirectoryStepHandler().ExecuteAsync(
            Invocation("make_directory", new() { ["path"] = "newdir" }), cancellation.Token));
        AssertEx.False(Directory.Exists(workspace.PathOf("newdir")), "canceled make_directory must not create the directory");
    }

    private static async Task ProcessGrandchildCleanup()
    {
        using var workspace = new TempWorkspace();
        string pidFile = workspace.PathOf("grandchild.pid");
        string lockFile = workspace.PathOf("grandchild.lock");
        (string command, string[] prefixArgs) = TestSupport.SelfCommand();
        string childCommand = string.Join(" ", new[] { command }.Concat(prefixArgs)
            .Concat(["--child-hold", pidFile, lockFile, "30000"])
            .Select(value => "\"" + value + "\""));
        workspace.Write("holder.cmd", "@echo off\r\nstart \"\" /b " + childCommand + "\r\nexit /b 0\r\n");
        string step = "id = \"spawn\"\nuses = \"process\"\ntimeout = \"1s\"\ncommand = \"cmd.exe\"\nargs = [\"/c\", \"holder.cmd\"]\n";
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var observation = await RunStepAsync(workspace, step, "[settings]\nartifacts = \"out\"\nreporters = []\n");
        watch.Stop();
        AssertEx.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"grandchild cleanup returned promptly ({watch.Elapsed})");
        AssertEx.Equal(1, observation.Result.ExitCode, observation.ConsoleText);
        AssertEx.Equal(TestStatus.TimedOut, observation.Result.Cases[0].Status);
        AssertEx.Equal(StepFailureKind.Timeout, TestSupport.OnlyStep(observation).FailureKind);
        AssertEx.True(File.Exists(pidFile), "the grandchild recorded its pid before the timeout");
        int grandchildPid = int.Parse(File.ReadAllText(pidFile).Trim(), System.Globalization.CultureInfo.InvariantCulture);
        try
        {
            AssertEx.True(WaitFor(() => !IsProcessAlive(grandchildPid), TimeSpan.FromSeconds(5)),
                $"grandchild pid {grandchildPid} must be terminated when the step times out");
            AssertEx.True(WaitFor(() => CanOpenExclusively(lockFile), TimeSpan.FromSeconds(3)),
                "the grandchild's exclusive file handle must be released after the timeout");
        }
        finally
        {
            try
            {
                using System.Diagnostics.Process leftover = System.Diagnostics.Process.GetProcessById(grandchildPid);
                if (!leftover.HasExited) leftover.Kill(entireProcessTree: true);
            }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception) { }
        }
    }

    private static bool IsProcessAlive(int pid)
    {
        try
        {
            using System.Diagnostics.Process process = System.Diagnostics.Process.GetProcessById(pid);
            return !process.HasExited;
        }
        catch (ArgumentException) { return false; }
        catch (InvalidOperationException) { return false; }
    }

    private static bool CanOpenExclusively(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            return true;
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    private static bool WaitFor(Func<bool> condition, TimeSpan timeout)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        while (watch.Elapsed < timeout)
        {
            if (condition()) return true;
            Thread.Sleep(50);
        }
        return condition();
    }

    private static async Task FailedStepDataIsRegistered()
    {
        using var workspace = new TempWorkspace();
        string failingStep = "id = \"bad\"\nuses = \"process\"\n" + TestSupport.ChildArgs("--child-exit", "7") + "\nexpected_exit_codes = [0]\ncontinue_on_error = true\n";
        string readingStep = "id = \"after\"\nuses = \"assert\"\nactual = \"{{ steps.bad.exit_code }}:{{ steps.bad.stdout }}\"\nexpect = { contains = [\"7:exiting:7\"] }\n";
        var observation = await RunStepAsync(workspace, failingStep + "[[cases.steps]]\n" + readingStep);
        AssertEx.Equal(1, observation.Result.ExitCode);
        StepResult[] steps = observation.Result.Cases[0].Steps.ToArray();
        AssertEx.Equal(2, steps.Length);
        AssertEx.Equal(StepFailureKind.Assertion, steps[0].FailureKind);
        AssertEx.True(steps[0].Data.ContainsKey("exit_code"), "the failed step kept its data");
        AssertEx.True(steps[1].Passed, "the following step read the failed step's data");
        AssertEx.Contains("7:exiting:7", (string)steps[1].Data["actual"]!);
    }
}
