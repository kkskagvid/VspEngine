using AutoTest.Core.Extensions;
using AutoTest.Core.Model;

namespace AutoTest.Tests;

internal static class MigrationHandlerTests
{
    private const string Sha256OfAbc = "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad";

    public static IEnumerable<TestEntry> All()
    {
        yield return new("built-in registry exposes every migration handler kind", RegistryKinds);
        yield return new("every migration handler rejects an unknown option", UnknownOptionsAreRejected);
        yield return new("hash_file reports the SHA-256 and size and compares equals case-insensitively", HashFileSuccess);
        yield return new("hash_file fails an equals mismatch and treats a missing file as an assertion", HashFileFailures);
        yield return new("wait_for_file returns for an existing file and waits for a delayed file to settle", WaitForFileSuccess);
        yield return new("wait_for_file times out while the file is absent, too small or still changing", WaitForFileTimeouts);
        yield return new("wait_for_file and sleep reject invalid options", WaitAndSleepOptions);
        yield return new("sleep accepts milliseconds and duration strings", SleepSteps);
        yield return new("assert_number evaluates all six comparisons against templated step data with tolerance", AssertNumberSuccess);
        yield return new("assert_number reports every failed comparison and rejects bad input", AssertNumberFailures);
        yield return new("assert_file checks one or many files and reports missing or undersized files", AssertFileBehaviour);
        yield return new("assert_file rejects a missing path and a negative minimum size", AssertFileOptions);
        yield return new("log_block_assert finds markers in the report block above each summary", LogBlockSuccess);
        yield return new("log_block_assert does not cross into a neighbouring block or the line before it", LogBlockFailures);
        yield return new("log_block_assert validates option alignment and a missing log file", LogBlockErrors);
    }

    private static async Task<RunObservation> RunStepAsync(TempWorkspace workspace, string stepOptions)
        => await TestSupport.RunAsync(TestSupport.LoadToml(workspace, "[[cases]]\nid = \"probe\"\n[[cases.steps]]\n" + stepOptions), reports: false);

    private static void RegistryKinds()
    {
        string[] existing = ["process", "read_file", "write_file", "copy_file", "delete_path", "make_directory", "find_file", "assert", "http"];
        string[] added =
        [
            "hash_file", "wait_for_file", "sleep", "assert_number", "assert_file", "log_block_assert",
            "start_process", "wait_process", "stop_process",
        ];
        ExtensionRegistry registry = BuiltInComponents.CreateRegistry();
        foreach (string kind in existing.Concat(added))
            AssertEx.True(registry.HandlerKinds.Contains(kind, StringComparer.Ordinal), "the registry contains " + kind);
        AssertEx.Equal(existing.Length + added.Length, registry.HandlerKinds.Count, "built-in handler count");
    }

    private static async Task UnknownOptionsAreRejected()
    {
        string[] kinds = ["hash_file", "wait_for_file", "sleep", "assert_number", "assert_file", "log_block_assert", "start_process", "wait_process", "stop_process"];
        using var workspace = new TempWorkspace();
        foreach (string kind in kinds)
        {
            var observation = await RunStepAsync(workspace, "id = \"bad\"\nuses = \"" + kind + "\"\nbogus = true\n");
            AssertEx.Equal(1, observation.Result.ExitCode, kind);
            AssertEx.Equal(TestStatus.Error, observation.Result.Cases[0].Status, kind);
            AssertEx.Contains("Unknown option 'bogus'", observation.Result.Cases[0].Steps[0].Error!, kind);
        }
    }

    private static async Task HashFileSuccess()
    {
        using var workspace = new TempWorkspace();
        string dataPath = workspace.Write("data.bin", "abc");
        string toml = "[[cases]]\nid = \"hash\"\n[[cases.steps]]\nid = \"checked\"\nuses = \"hash_file\"\npath = \"data.bin\"\nequals = \"" + Sha256OfAbc.ToUpperInvariant() + "\"\n"
            + "[[cases.steps]]\nid = \"plain\"\nuses = \"hash_file\"\npath = \"data.bin\"\n";
        var observation = await TestSupport.RunAsync(TestSupport.LoadToml(workspace, toml), reports: false);
        AssertEx.Equal(0, observation.Result.ExitCode, observation.ConsoleText);
        StepResult[] steps = observation.Result.Cases[0].Steps.ToArray();
        AssertEx.Equal(2, steps.Length);
        AssertEx.Equal(Sha256OfAbc, steps[0].Data["hash"]);
        AssertEx.Equal(3L, steps[0].Data["size_bytes"]);
        AssertEx.Equal(dataPath, steps[0].Data["path"]);
        AssertEx.Equal(1, steps[0].Checks.Count, "equals comparison");
        AssertEx.True(steps[0].Checks[0].Passed, "the equals check passed");
        AssertEx.Contains("SHA-256 equals " + Sha256OfAbc.ToUpperInvariant(), steps[0].Checks[0].Name);
        AssertEx.Equal(Sha256OfAbc, steps[1].Data["hash"], "an unconditional hash_file still reports the hash");
        AssertEx.Equal(0, steps[1].Checks.Count, "no equals option means no comparison checks");
    }

    private static async Task HashFileFailures()
    {
        using var workspace = new TempWorkspace();
        workspace.Write("data.bin", "abc");
        var mismatch = await RunStepAsync(workspace, "id = \"mismatch\"\nuses = \"hash_file\"\npath = \"data.bin\"\nequals = \"deadbeef\"\n");
        AssertEx.Equal(1, mismatch.Result.ExitCode);
        StepResult failed = TestSupport.OnlyStep(mismatch);
        AssertEx.Equal(TestStatus.Failed, mismatch.Result.Cases[0].Status);
        AssertEx.Equal(StepFailureKind.Assertion, failed.FailureKind);
        AssertEx.Equal(1, failed.FailedChecks.Count(), "one failed equals check");
        AssertEx.Equal("SHA-256 equals deadbeef", failed.FailedChecks.Single().Name);
        AssertEx.Contains("Actual SHA-256: " + Sha256OfAbc, failed.Error!);
        AssertEx.Equal(Sha256OfAbc, failed.Data["hash"], "the actual hash is still captured");

        var missing = await RunStepAsync(workspace, "id = \"missing\"\nuses = \"hash_file\"\npath = \"absent.bin\"\n");
        AssertEx.Equal(1, missing.Result.ExitCode);
        StepResult missingStep = TestSupport.OnlyStep(missing);
        AssertEx.Equal(StepFailureKind.Assertion, missingStep.FailureKind);
        AssertEx.Equal("File not found.", missingStep.Error);
        AssertEx.Equal("file exists", missingStep.FailedChecks.Single().Name);
    }

    private static async Task WaitForFileSuccess()
    {
        using var workspace = new TempWorkspace();
        string existingPath = workspace.Write("ready.txt", "hello");
        var existing = await RunStepAsync(workspace, "id = \"existing\"\nuses = \"wait_for_file\"\npath = \"ready.txt\"\n");
        AssertEx.Equal(0, existing.Result.ExitCode, existing.ConsoleText);
        StepResult existingStep = TestSupport.OnlyStep(existing);
        AssertEx.Equal(5L, existingStep.Data["size_bytes"]);
        AssertEx.Equal(existingPath, existingStep.Data["path"]);

        string delayedPath = workspace.PathOf("delayed.txt");
        Task writer = Task.Run(async () =>
        {
            await Task.Delay(120);
            File.WriteAllText(delayedPath, "ready");
        });
        try
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var delayed = await RunStepAsync(workspace, "id = \"wait\"\nuses = \"wait_for_file\"\npath = \"delayed.txt\"\nminimum_size_bytes = 5\nstable_ms = 60\npoll_interval_ms = 20\ntimeout = \"5s\"\n");
            watch.Stop();
            AssertEx.Equal(0, delayed.Result.ExitCode, delayed.ConsoleText);
            StepResult waited = TestSupport.OnlyStep(delayed);
            AssertEx.Equal(5L, waited.Data["size_bytes"]);
            AssertEx.True(Convert.ToInt64(waited.Data["waited_ms"]) >= 100, "the step actually waited for the delayed file");
            AssertEx.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"the delayed wait returned promptly ({watch.Elapsed})");
        }
        finally
        {
            await writer;
        }
    }

    private static async Task WaitForFileTimeouts()
    {
        using var workspace = new TempWorkspace();
        workspace.Write("small.txt", "abc");
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var absent = await RunStepAsync(workspace, "id = \"absent\"\nuses = \"wait_for_file\"\npath = \"never.txt\"\ntimeout = \"200ms\"\n");
        watch.Stop();
        AssertEx.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"an absent wait times out promptly ({watch.Elapsed})");
        AssertEx.Equal(TestStatus.TimedOut, absent.Result.Cases[0].Status);
        AssertEx.Equal(StepFailureKind.Timeout, TestSupport.OnlyStep(absent).FailureKind);

        var undersized = await RunStepAsync(workspace, "id = \"small\"\nuses = \"wait_for_file\"\npath = \"small.txt\"\nminimum_size_bytes = 10\ntimeout = \"200ms\"\n");
        AssertEx.Equal(TestStatus.TimedOut, undersized.Result.Cases[0].Status, undersized.ConsoleText);

        var unstable = await RunStepAsync(workspace, "id = \"unstable\"\nuses = \"wait_for_file\"\npath = \"small.txt\"\nstable_ms = 60000\ntimeout = \"200ms\"\n");
        AssertEx.Equal(TestStatus.TimedOut, unstable.Result.Cases[0].Status, "a file that never stays stable times out");
    }

    private static async Task WaitAndSleepOptions()
    {
        using var workspace = new TempWorkspace();
        var poll = await RunStepAsync(workspace, "id = \"poll\"\nuses = \"wait_for_file\"\npath = \"never.txt\"\npoll_interval_ms = 0\n");
        AssertEx.Equal(TestStatus.Error, poll.Result.Cases[0].Status);
        AssertEx.Contains("poll_interval_ms", TestSupport.OnlyStep(poll).Error!);

        var stable = await RunStepAsync(workspace, "id = \"stable\"\nuses = \"wait_for_file\"\npath = \"never.txt\"\nstable_ms = -1\n");
        AssertEx.Equal(TestStatus.Error, stable.Result.Cases[0].Status);
        AssertEx.Contains("stable_ms", TestSupport.OnlyStep(stable).Error!);
    }

    private static async Task SleepSteps()
    {
        using var workspace = new TempWorkspace();
        string toml = "[[cases]]\nid = \"sleep\"\n[[cases.steps]]\nid = \"ms\"\nuses = \"sleep\"\nmilliseconds = 25\n"
            + "[[cases.steps]]\nid = \"millis-duration\"\nuses = \"sleep\"\nduration = \"40ms\"\n"
            + "[[cases.steps]]\nid = \"seconds-duration\"\nuses = \"sleep\"\nduration = \"0.03s\"\n"
            + "[[cases.steps]]\nid = \"zero\"\nuses = \"sleep\"\nmilliseconds = 0\n";
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var observation = await TestSupport.RunAsync(TestSupport.LoadToml(workspace, toml), reports: false);
        watch.Stop();
        AssertEx.Equal(0, observation.Result.ExitCode, observation.ConsoleText);
        StepResult[] steps = observation.Result.Cases[0].Steps.ToArray();
        AssertEx.Equal(4, steps.Length);
        AssertEx.Equal(25, steps[0].Data["milliseconds"]);
        AssertEx.Equal(40, steps[1].Data["milliseconds"]);
        AssertEx.Equal(30, steps[2].Data["milliseconds"]);
        AssertEx.Equal(0, steps[3].Data["milliseconds"]);
        AssertEx.True(watch.ElapsedMilliseconds >= 60, $"sleep waited at least the configured time ({watch.ElapsedMilliseconds} ms)");

        var negative = await RunStepAsync(workspace, "id = \"negative\"\nuses = \"sleep\"\nmilliseconds = -1\n");
        AssertEx.Equal(TestStatus.Error, negative.Result.Cases[0].Status);
        AssertEx.Contains("must not be negative", TestSupport.OnlyStep(negative).Error!);
        var garbage = await RunStepAsync(workspace, "id = \"garbage\"\nuses = \"sleep\"\nduration = \"soon\"\n");
        AssertEx.Equal(TestStatus.Error, garbage.Result.Cases[0].Status);
        AssertEx.Contains("must look like", TestSupport.OnlyStep(garbage).Error!);
        var unitless = await RunStepAsync(workspace, "id = \"unitless\"\nuses = \"sleep\"\nduration = \"10\"\n");
        AssertEx.Equal(TestStatus.Error, unitless.Result.Cases[0].Status);
    }

    private static async Task AssertNumberSuccess()
    {
        using var workspace = new TempWorkspace();
        workspace.Write("data.bin", "abc");
        string toml = "[[cases]]\nid = \"numbers\"\n[[cases.steps]]\nid = \"h\"\nuses = \"hash_file\"\npath = \"data.bin\"\n"
            + "[[cases.steps]]\nid = \"size\"\nuses = \"assert_number\"\nactual = \"{{ steps.h.size_bytes }}\"\nlabel = \"byte size\"\nequals = 3\nnot_equals = 2\ngreater_than = 2\ngreater_or_equal = 3\nless_than = 4\nless_or_equal = 3\n"
            + "[[cases.steps]]\nid = \"tolerant\"\nuses = \"assert_number\"\nactual = \"1.05\"\ntolerance = 0.1\nequals = 1.0\ngreater_or_equal = 0.95\nless_or_equal = 1.15\n";
        var observation = await TestSupport.RunAsync(TestSupport.LoadToml(workspace, toml), reports: false);
        AssertEx.Equal(0, observation.Result.ExitCode, observation.ConsoleText);
        StepResult[] steps = observation.Result.Cases[0].Steps.ToArray();
        AssertEx.Equal(3, steps.Length);
        AssertEx.Equal(6, steps[1].Checks.Count, "all six comparison operators were evaluated");
        AssertEx.True(steps[1].Checks.All(check => check.Passed), "all six comparisons passed");
        AssertEx.Equal("byte size > 2", steps[1].Checks[2].Name);
        AssertEx.Equal("byte size <= 3", steps[1].Checks[5].Name);
        AssertEx.Equal(3.0, steps[1].Data["actual"]);
        AssertEx.Equal("3", steps[1].Data["actual_text"]);
        AssertEx.Equal(3, steps[2].Checks.Count, "the tolerance comparisons");
        AssertEx.Equal("actual equals 1", steps[2].Checks[0].Name);
    }

    private static async Task AssertNumberFailures()
    {
        using var workspace = new TempWorkspace();
        var observation = await RunStepAsync(workspace, "id = \"bad\"\nuses = \"assert_number\"\nactual = \"5\"\nlabel = \"health\"\nequals = 4\nnot_equals = 5\ngreater_than = 6\ngreater_or_equal = 6\nless_than = 4\nless_or_equal = 4\n");
        AssertEx.Equal(1, observation.Result.ExitCode);
        StepResult failed = TestSupport.OnlyStep(observation);
        AssertEx.Equal(TestStatus.Failed, observation.Result.Cases[0].Status);
        AssertEx.Equal(StepFailureKind.Assertion, failed.FailureKind);
        AssertEx.Equal(6, failed.FailedChecks.Count(), "every failing comparison is retained");
        AssertEx.Equal("health equals 4", failed.FailedChecks.ElementAt(0).Name);
        AssertEx.Contains("Actual value was 5", failed.FailedChecks.ElementAt(0).Message!);
        AssertEx.Contains("Actual value was 5", failed.Error!);
        AssertEx.Equal(5.0, failed.Data["actual"]);

        var notNumber = await RunStepAsync(workspace, "id = \"text\"\nuses = \"assert_number\"\nactual = \"abc\"\nequals = 1\n");
        AssertEx.Equal(TestStatus.Error, notNumber.Result.Cases[0].Status);
        AssertEx.Contains("not a finite number", TestSupport.OnlyStep(notNumber).Error!);
        var nan = await RunStepAsync(workspace, "id = \"nan\"\nuses = \"assert_number\"\nactual = \"NaN\"\nequals = 1\n");
        AssertEx.Equal(TestStatus.Error, nan.Result.Cases[0].Status);
        AssertEx.Contains("not a finite number", TestSupport.OnlyStep(nan).Error!);
        var noExpectation = await RunStepAsync(workspace, "id = \"none\"\nuses = \"assert_number\"\nactual = \"5\"\n");
        AssertEx.Equal(TestStatus.Error, noExpectation.Result.Cases[0].Status);
        AssertEx.Contains("needs one of", TestSupport.OnlyStep(noExpectation).Error!);
        var negativeTolerance = await RunStepAsync(workspace, "id = \"tol\"\nuses = \"assert_number\"\nactual = \"5\"\nequals = 5\ntolerance = -0.1\n");
        AssertEx.Equal(TestStatus.Error, negativeTolerance.Result.Cases[0].Status);
        AssertEx.Contains("must not be negative", TestSupport.OnlyStep(negativeTolerance).Error!);
    }

    private static async Task AssertFileBehaviour()
    {
        using var workspace = new TempWorkspace();
        workspace.Write("a.txt", "12345");
        workspace.Write("b.txt", "0123456789");
        string passToml = "[[cases]]\nid = \"files\"\n[[cases.steps]]\nid = \"present\"\nuses = \"assert_file\"\npath = \"a.txt\"\npaths = [\"b.txt\"]\nmin_size_bytes = 5\n";
        var present = await TestSupport.RunAsync(TestSupport.LoadToml(workspace, passToml, "present.toml"), reports: false);
        AssertEx.Equal(0, present.Result.ExitCode, present.ConsoleText);
        StepResult presentStep = TestSupport.OnlyStep(present);
        AssertEx.Equal(2, presentStep.Checks.Count, "one check per configured file");
        AssertEx.Equal("file is at least 5 byte(s): a.txt", presentStep.Checks[0].Name);
        AssertEx.Equal("file is at least 5 byte(s): b.txt", presentStep.Checks[1].Name);
        AssertEx.Equal(2, presentStep.Data["count"]);

        var missing = await RunStepAsync(workspace, "id = \"missing\"\nuses = \"assert_file\"\npath = \"nope.txt\"\n");
        AssertEx.Equal(1, missing.Result.ExitCode);
        StepResult missingStep = TestSupport.OnlyStep(missing);
        AssertEx.Equal(StepFailureKind.Assertion, missingStep.FailureKind);
        AssertEx.Equal("file exists: nope.txt", missingStep.FailedChecks.Single().Name);
        AssertEx.Contains("nope.txt", missingStep.Error!);

        var small = await RunStepAsync(workspace, "id = \"small\"\nuses = \"assert_file\"\npath = \"a.txt\"\nmin_size_bytes = 6\n");
        AssertEx.Equal(1, small.Result.ExitCode);
        StepResult smallStep = TestSupport.OnlyStep(small);
        AssertEx.Equal("file is at least 6 byte(s): a.txt", smallStep.FailedChecks.Single().Name);
        AssertEx.Contains("is 5 byte(s)", smallStep.FailedChecks.Single().Message!);

        var partial = await RunStepAsync(workspace, "id = \"partial\"\nuses = \"assert_file\"\npaths = [\"a.txt\", \"gone.txt\"]\n");
        AssertEx.Equal(1, partial.Result.ExitCode);
        StepResult partialStep = TestSupport.OnlyStep(partial);
        AssertEx.Equal(2, partialStep.Checks.Count, "both configured files are checked");
        AssertEx.Equal(1, partialStep.FailedChecks.Count(), "only the missing file fails");
        AssertEx.Equal("file exists: gone.txt", partialStep.FailedChecks.Single().Name);
    }

    private static async Task AssertFileOptions()
    {
        using var workspace = new TempWorkspace();
        var noPath = await RunStepAsync(workspace, "id = \"none\"\nuses = \"assert_file\"\nmin_size_bytes = 1\n");
        AssertEx.Equal(TestStatus.Error, noPath.Result.Cases[0].Status);
        AssertEx.Contains("Option 'path' or 'paths' is required.", TestSupport.OnlyStep(noPath).Error!);
        var negative = await RunStepAsync(workspace, "id = \"negative\"\nuses = \"assert_file\"\npath = \"a.txt\"\nmin_size_bytes = -1\n");
        AssertEx.Equal(TestStatus.Error, negative.Result.Cases[0].Status);
        AssertEx.Contains("must not be negative", TestSupport.OnlyStep(negative).Error!);
    }

    private const string ShaderLog = """
        [1/2] Shaders
          compiled a
          compiled b
        PASS: 2 shaders compiled
        [2/2] Shaders
          compiled c
        PASS: 1 shader compiled
        """;

    private static async Task LogBlockSuccess()
    {
        using var workspace = new TempWorkspace();
        workspace.Write("build.log", ShaderLog);
        string toml = "[[cases]]\nid = \"log\"\n[[cases.steps]]\nid = \"blocks\"\nuses = \"log_block_assert\"\npath = \"build.log\"\n"
            + "labels = [\"shader batch 1\", \"shader batch 2\", \"indented marker\"]\n"
            + "markers = ['\\[1/2\\] Shaders', '\\[2/2\\] Shaders', 'compiled b']\n"
            + "summaries = ['^PASS: 2 shaders compiled$', '^PASS: 1 shader compiled$', '^PASS: 2 shaders compiled$']\n";
        var observation = await TestSupport.RunAsync(TestSupport.LoadToml(workspace, toml), reports: false);
        AssertEx.Equal(0, observation.Result.ExitCode, observation.ConsoleText);
        StepResult step = TestSupport.OnlyStep(observation);
        AssertEx.Equal(3, step.Checks.Count);
        AssertEx.Equal("shader batch 1", step.Checks[0].Name);
        AssertEx.Equal("shader batch 2", step.Checks[1].Name);
        AssertEx.Equal("indented marker", step.Checks[2].Name);
        AssertEx.Equal(3, step.Data["checked"]);
        AssertEx.Equal(workspace.PathOf("build.log"), step.Data["path"]);

        string unlabeledToml = "[[cases]]\nid = \"log\"\n[[cases.steps]]\nid = \"blocks\"\nuses = \"log_block_assert\"\npath = \"build.log\"\n"
            + "markers = ['\\[2/2\\] Shaders']\nsummaries = ['^PASS: 1 shader compiled$']\n";
        var unlabeled = await TestSupport.RunAsync(TestSupport.LoadToml(workspace, unlabeledToml, "unlabeled.toml"), reports: false);
        AssertEx.Equal(0, unlabeled.Result.ExitCode, unlabeled.ConsoleText);
        AssertEx.Equal("report block 1", TestSupport.OnlyStep(unlabeled).Checks[0].Name);
    }

    private static async Task LogBlockFailures()
    {
        using var workspace = new TempWorkspace();
        workspace.Write("build.log", ShaderLog);
        workspace.Write("boundary.log", "SHADERS BEGIN\nunrelated text\n  detail\nPASS: boundary summary\n");
        string toml = "[[cases]]\nid = \"cross\"\n[[cases.steps]]\nid = \"blocks\"\nuses = \"log_block_assert\"\npath = \"build.log\"\n"
            + "labels = [\"cross block\"]\nmarkers = ['\\[1/2\\] Shaders']\nsummaries = ['^PASS: 1 shader compiled$']\n";
        var cross = await TestSupport.RunAsync(TestSupport.LoadToml(workspace, toml, "cross.toml"), reports: false);
        AssertEx.Equal(1, cross.Result.ExitCode);
        StepResult crossStep = TestSupport.OnlyStep(cross);
        AssertEx.Equal(StepFailureKind.Assertion, crossStep.FailureKind);
        AssertEx.Equal("cross block", crossStep.FailedChecks.Single().Name);
        AssertEx.Contains("No report block with marker", crossStep.FailedChecks.Single().Message!);
        AssertEx.Contains("No report block with marker", crossStep.Error!);

        string boundaryToml = "[[cases]]\nid = \"boundary\"\n[[cases.steps]]\nid = \"blocks\"\nuses = \"log_block_assert\"\npath = \"boundary.log\"\n"
            + "markers = ['SHADERS BEGIN']\nsummaries = ['^PASS: boundary summary$']\n";
        var boundary = await TestSupport.RunAsync(TestSupport.LoadToml(workspace, boundaryToml, "boundary.toml"), reports: false);
        AssertEx.Equal(1, boundary.Result.ExitCode);
        AssertEx.Equal("report block 1", TestSupport.OnlyStep(boundary).FailedChecks.Single().Name, "unlabeled failures use the default label");
    }

    private static async Task LogBlockErrors()
    {
        using var workspace = new TempWorkspace();
        workspace.Write("build.log", ShaderLog);
        var counts = await RunStepAsync(workspace, "id = \"counts\"\nuses = \"log_block_assert\"\npath = \"build.log\"\nmarkers = ['a', 'b']\nsummaries = ['a']\n");
        AssertEx.Equal(TestStatus.Error, counts.Result.Cases[0].Status);
        AssertEx.Contains("must have the same length", TestSupport.OnlyStep(counts).Error!);

        var labels = await RunStepAsync(workspace, "id = \"labels\"\nuses = \"log_block_assert\"\npath = \"build.log\"\nlabels = ['one']\nmarkers = ['a', 'b']\nsummaries = ['a', 'b']\n");
        AssertEx.Equal(TestStatus.Error, labels.Result.Cases[0].Status);
        AssertEx.Contains("Option 'labels' must be omitted", TestSupport.OnlyStep(labels).Error!);

        var missing = await RunStepAsync(workspace, "id = \"missing\"\nuses = \"log_block_assert\"\npath = \"absent.log\"\nmarkers = ['a']\nsummaries = ['a']\n");
        AssertEx.Equal(1, missing.Result.ExitCode);
        StepResult missingStep = TestSupport.OnlyStep(missing);
        AssertEx.Equal(StepFailureKind.Assertion, missingStep.FailureKind);
        AssertEx.Equal("log file exists", missingStep.FailedChecks.Single().Name);
    }
}
