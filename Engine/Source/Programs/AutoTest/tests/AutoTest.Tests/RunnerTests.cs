using System.Diagnostics;
using System.Text.Json;
using System.Xml.Linq;
using AutoTest.Core.Abstractions;
using AutoTest.Core.Extensions;
using AutoTest.Core.Model;
using AutoTest.Core.Reporting;
using AutoTest.Core.Runtime;

namespace AutoTest.Tests;

internal static class RunnerTests
{
    public static IEnumerable<TestEntry> All()
    {
        yield return new("runner writes coherent JSON, JUnit and Markdown reports", ReportsOnSuccess);
        yield return new("runner reports failing checks and still writes final reports", ReportsOnFailure);
        yield return new("fail_fast stops after the first failure and reports not-executed cases", FailFast);
        yield return new("step-level retries repeat only the failed step", StepRetries);
        yield return new("case-level retries restart the attempt and reset captured steps", CaseRetries);
        yield return new("only default-enabled stages run until another stage is selected", OptionalStagesEndToEnd);
        yield return new("a case timeout is TimedOut and caller cancellation is Canceled", TimeoutAndCancellation);
        yield return new("a report writer exception is captured without hiding test results", ReportWriterFailure);
        yield return new("case timeouts and cancellation keep completed and interrupted steps in reports", StepsSurviveTimeoutAndCancellation);
        yield return new("a step timeout remains authoritative when a handler ignores cancellation", StepTimeoutBeatsStubbornHandler);
        yield return new("report.json lists complete reportFiles and reportErrors", JsonReportIncludesCompleteReportFilesAndErrors);
        yield return new("JUnit records selected but not-executed cases as skipped", JUnitIncludesNotExecutedCases);
    }

    private static async Task ReportsOnSuccess()
    {
        using var workspace = new TempWorkspace();
        string toml = """
            name = "Report plan"
            [settings]
            artifacts = "out"
            reporters = ["json", "junit", "markdown"]
            [[stages]]
            id = "alpha"
            title = "Alpha checks"
            [[stages]]
            id = "beta"
            title = "Beta checks"
            [[cases]]
            id = "alpha.one"
            stage = "alpha"
            [[cases.steps]]
            uses = "assert"
            actual = "one"
            expect = { equals = "one" }
            [[cases]]
            id = "beta.one"
            stage = "beta"
            [[cases.steps]]
            uses = "assert"
            actual = "two"
            expect = { equals = "two" }
            """;
        TestPlan plan = TestSupport.LoadToml(workspace, toml);
        var observation = await TestSupport.RunAsync(plan);
        TestRunResult result = observation.Result;
        AssertEx.Equal(0, result.ExitCode, observation.ConsoleText);
        AssertEx.Equal(2, result.Passed);
        AssertEx.Equal(0, result.Failed);
        AssertEx.Equal(3, result.ReportFiles.Count);
        AssertEx.True(Directory.Exists(result.RunDirectory), "run directory exists");
        AssertEx.True(Directory.Exists(Path.Combine(result.RunDirectory, "cases", "alpha.one")), "case directory exists");

        string jsonPath = result.ReportFiles.Single(path => path.EndsWith("report.json", StringComparison.Ordinal));
        using (JsonDocument document = JsonDocument.Parse(File.ReadAllText(jsonPath)))
        {
            JsonElement root = document.RootElement;
            AssertEx.Equal("Report plan", root.GetProperty("planName").GetString());
            AssertEx.Equal(2, root.GetProperty("cases").GetArrayLength());
            AssertEx.Equal(2, root.GetProperty("passed").GetInt32());
            AssertEx.Equal(0, root.GetProperty("failed").GetInt32());
            AssertEx.Equal("passed", root.GetProperty("cases")[0].GetProperty("status").GetString());
            AssertEx.Equal("alpha.one", root.GetProperty("cases")[0].GetProperty("caseId").GetString());
            AssertEx.Equal(2, root.GetProperty("selected").GetProperty("stages").GetArrayLength());
        }

        string junitPath = result.ReportFiles.Single(path => path.EndsWith("junit.xml", StringComparison.Ordinal));
        XDocument junit = XDocument.Load(junitPath);
        XElement suites = junit.Root!;
        AssertEx.Equal("testsuites", suites.Name.LocalName);
        AssertEx.Equal("2", suites.Attribute("tests")!.Value);
        AssertEx.Equal("0", suites.Attribute("failures")!.Value);
        AssertEx.Equal("0", suites.Attribute("errors")!.Value);
        AssertEx.Equal(2, suites.Elements("testsuite").Count());
        AssertEx.Equal(2, suites.Descendants("testcase").Count());
        AssertEx.False(suites.Descendants("failure").Any(), "no failure elements on success");

        string markdownPath = result.ReportFiles.Single(path => path.EndsWith("report.md", StringComparison.Ordinal));
        string markdown = File.ReadAllText(markdownPath);
        AssertEx.Contains("# AutoTest report — Report plan", markdown);
        AssertEx.Contains("| alpha | alpha.one | PASS |", markdown);
        AssertEx.Contains("**Result:** PASSED", markdown);
        AssertEx.NotContains("## Failures", markdown);

        AssertEx.Contains("PASSED  2 passed, 0 failed", observation.ConsoleText);
        AssertEx.Contains("PASS  alpha.one", observation.ConsoleText);
        AssertEx.Contains("[alpha] Alpha checks", observation.ConsoleText);
        AssertEx.Contains("Report     ", observation.ConsoleText);
        AssertEx.Contains("report.json", observation.ConsoleText);
    }

    private static async Task ReportsOnFailure()
    {
        using var workspace = new TempWorkspace();
        string toml = """
            name = "Failing plan"
            [settings]
            artifacts = "out"
            [[stages]]
            id = "s"
            [[cases]]
            id = "bad"
            stage = "s"
            [[cases.steps]]
            id = "compare"
            uses = "assert"
            actual = "left"
            expect = { equals = "right" }
            """;
        var observation = await TestSupport.RunAsync(TestSupport.LoadToml(workspace, toml));
        TestRunResult result = observation.Result;
        AssertEx.Equal(1, result.ExitCode);
        AssertEx.Equal(1, result.Failed);
        AssertEx.Equal(TestStatus.Failed, result.Cases[0].Status);
        AssertEx.Contains("FAIL  bad", observation.ConsoleText);
        AssertEx.Contains("actual equals the expected text", observation.ConsoleText);

        using (JsonDocument document = JsonDocument.Parse(File.ReadAllText(Path.Combine(result.RunDirectory, "report.json"))))
        {
            JsonElement root = document.RootElement;
            AssertEx.Equal(1, root.GetProperty("failed").GetInt32());
            AssertEx.Equal(1, root.GetProperty("exitCode").GetInt32());
            AssertEx.Equal("failed", root.GetProperty("cases")[0].GetProperty("status").GetString());
            AssertEx.Equal("compare", root.GetProperty("cases")[0].GetProperty("steps")[0].GetProperty("stepId").GetString());
        }

        XDocument junit = XDocument.Load(Path.Combine(result.RunDirectory, "junit.xml"));
        AssertEx.Equal("1", junit.Root!.Attribute("failures")!.Value);
        AssertEx.Equal("0", junit.Root!.Attribute("errors")!.Value);
        XElement failure = junit.Descendants("failure").Single();
        AssertEx.Contains("actual equals the expected text", failure.Value);
        XElement testCase = junit.Descendants("testcase").Single();
        AssertEx.Equal("bad", testCase.Attribute("name")!.Value);

        string markdown = File.ReadAllText(Path.Combine(result.RunDirectory, "report.md"));
        AssertEx.Contains("## Failures", markdown);
        AssertEx.Contains("**Result:** FAILED", markdown);
        AssertEx.Contains("**FAIL** actual equals the expected text", markdown);
    }

    private static async Task FailFast()
    {
        using var workspace = new TempWorkspace();
        string toml = """
            name = "Fail fast"
            [settings]
            fail_fast = true
            [[cases]]
            id = "first"
            [[cases.steps]]
            uses = "assert"
            actual = "no"
            expect = { equals = "yes" }
            [[cases]]
            id = "second"
            [[cases.steps]]
            uses = "assert"
            actual = "x"
            expect = { equals = "x" }
            """;
        var observation = await TestSupport.RunAsync(TestSupport.LoadToml(workspace, toml));
        TestRunResult result = observation.Result;
        AssertEx.Equal(1, result.ExitCode);
        AssertEx.Equal(1, result.Cases.Count, "only the failing case ran");
        AssertEx.Equal(2, result.Selected.Cases.Count, "both cases were selected");
        AssertEx.True(result.StoppedByFailFast, "fail-fast flag");
        AssertEx.Contains("first", result.StopReason!);
        AssertEx.Equal("first", result.Cases[0].CaseId);
        AssertEx.Contains("fail_fast stopped", observation.ConsoleText);
        string markdown = File.ReadAllText(Path.Combine(result.RunDirectory, "report.md"));
        AssertEx.Contains("## Not executed", markdown);
        AssertEx.Contains("second", markdown);
    }

    private static async Task StepRetries()
    {
        using var workspace = new TempWorkspace();
        string toml = """
            [settings]
            default_retries = 1
            [[cases]]
            id = "retry"
            retries = 0
            [[cases.steps]]
            id = "flaky"
            uses = "flaky"
            retries = 2
            """;
        TestPlan plan = TestSupport.LoadToml(workspace, toml);
        var handler = new SequencedHandler("flaky", failuresBeforeSuccess: 2);
        ExtensionRegistry registry = BuiltInComponents.CreateRegistry();
        registry.RegisterStepHandler(handler);
        var observation = await TestSupport.RunAsync(plan, registry: registry, reports: false);
        AssertEx.Equal(0, observation.Result.ExitCode, observation.ConsoleText);
        StepResult step = TestSupport.OnlyStep(observation);
        AssertEx.Equal(3, handler.Calls);
        AssertEx.Equal(3, step.Attempts);
        AssertEx.Equal(1, observation.Result.Cases[0].Attempts, "case itself did not retry");

        string defaultToml = "[settings]\ndefault_retries = 1\n[[cases]]\nid = \"retry\"\nretries = 0\n[[cases.steps]]\nid = \"flaky\"\nuses = \"flaky\"\n";
        workspace.Write("autotest.toml", defaultToml);
        TestPlan defaultPlan = PlanLoaderFrom(workspace);
        var failing = new SequencedHandler("flaky", failuresBeforeSuccess: 99);
        ExtensionRegistry defaultRegistry = BuiltInComponents.CreateRegistry();
        defaultRegistry.RegisterStepHandler(failing);
        var exhausted = await TestSupport.RunAsync(defaultPlan, registry: defaultRegistry, reports: false);
        AssertEx.Equal(1, exhausted.Result.ExitCode);
        AssertEx.Equal(2, failing.Calls, "default_retries applied when step has no retries");
        AssertEx.Equal(2, TestSupport.OnlyStep(exhausted).Attempts);
    }

    private static TestPlan PlanLoaderFrom(TempWorkspace workspace)
        => AutoTest.Core.Configuration.PlanLoader.LoadFile(workspace.PathOf("autotest.toml"));

    private static async Task CaseRetries()
    {
        using var workspace = new TempWorkspace();
        string toml = """
            [[cases]]
            id = "case-retry"
            retries = 1
            [[cases.steps]]
            id = "flaky"
            uses = "flaky"
            retries = 0
            """;
        TestPlan plan = TestSupport.LoadToml(workspace, toml);
        var handler = new SequencedHandler("flaky", failuresBeforeSuccess: 1);
        ExtensionRegistry registry = BuiltInComponents.CreateRegistry();
        registry.RegisterStepHandler(handler);
        var observation = await TestSupport.RunAsync(plan, registry: registry, reports: false);
        AssertEx.Equal(0, observation.Result.ExitCode, observation.ConsoleText);
        AssertEx.Equal(2, handler.Calls);
        AssertEx.Equal(2, observation.Result.Cases[0].Attempts);
        AssertEx.Equal(1, TestSupport.OnlyStep(observation).Attempts);
    }

    private static async Task OptionalStagesEndToEnd()
    {
        using var workspace = new TempWorkspace();
        string toml = """
            [[stages]]
            id = "fast"
            [[stages]]
            id = "heavy"
            enabled = false
            [[cases]]
            id = "fast.ok"
            stage = "fast"
            [[cases.steps]]
            uses = "assert"
            actual = "x"
            expect = { equals = "x" }
            [[cases]]
            id = "heavy.fails"
            stage = "heavy"
            [[cases.steps]]
            uses = "assert"
            actual = "x"
            expect = { equals = "never" }
            """;
        TestPlan plan = TestSupport.LoadToml(workspace, toml);
        var defaults = await TestSupport.RunAsync(plan, reports: false);
        AssertEx.Equal(0, defaults.Result.ExitCode, defaults.ConsoleText);
        AssertEx.Equal("fast.ok", defaults.Result.Cases.Single().CaseId);
        var heavy = await TestSupport.RunAsync(plan, new TestSelectionRequest { Stages = ["heavy"] }, reports: false);
        AssertEx.Equal(1, heavy.Result.ExitCode);
        AssertEx.Equal("heavy.fails", heavy.Result.Cases.Single().CaseId);
    }

    private static async Task TimeoutAndCancellation()
    {
        using var workspace = new TempWorkspace();
        string timeoutToml = "[[cases]]\nid = \"slow-case\"\ntimeout = \"150ms\"\n[[cases.steps]]\nuses = \"process\"\n" + TestSupport.ChildArgs("--child-sleep", "10000") + "\n";
        TestPlan timeoutPlan = TestSupport.LoadToml(workspace, timeoutToml, "timeout.toml");
        var timeoutWatch = System.Diagnostics.Stopwatch.StartNew();
        var timeout = await TestSupport.RunAsync(timeoutPlan, reports: false);
        timeoutWatch.Stop();
        AssertEx.True(timeoutWatch.Elapsed < TimeSpan.FromSeconds(6), $"case timeout returned promptly ({timeoutWatch.Elapsed})");
        AssertEx.Equal(1, timeout.Result.ExitCode);
        AssertEx.Equal(TestStatus.TimedOut, timeout.Result.Cases[0].Status);
        AssertEx.Contains("timed out", timeout.Result.Cases[0].Error!);

        string cancelToml = "[[cases]]\nid = \"slow-cancel\"\ntimeout = \"30s\"\n[[cases.steps]]\nuses = \"process\"\n" + TestSupport.ChildArgs("--child-sleep", "10000") + "\n";
        TestPlan cancelPlan = TestSupport.LoadToml(workspace, cancelToml, "cancel.toml");
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(250));
        var cancelWatch = System.Diagnostics.Stopwatch.StartNew();
        var canceled = await TestSupport.RunAsync(cancelPlan, reports: false, cancellationToken: cancellation.Token);
        cancelWatch.Stop();
        AssertEx.True(cancelWatch.Elapsed < TimeSpan.FromSeconds(6), $"cancellation returned promptly ({cancelWatch.Elapsed})");
        AssertEx.True(canceled.Result.Canceled, "run is marked canceled");
        AssertEx.Equal(130, canceled.Result.ExitCode);
        AssertEx.Equal(TestStatus.Canceled, canceled.Result.Cases.Single().Status);
        AssertEx.Contains("CANCELED", canceled.ConsoleText);
    }

    private static async Task ReportWriterFailure()
    {
        using var workspace = new TempWorkspace();
        string toml = """
            [[cases]]
            id = "ok"
            [[cases.steps]]
            uses = "assert"
            actual = "x"
            expect = { equals = "x" }
            """;
        TestPlan plan = TestSupport.LoadToml(workspace, toml);
        ExtensionRegistry registry = BuiltInComponents.CreateRegistry();
        SelectedPlan selected = TestSelector.Select(plan);
        var runner = new TestRunner(
            new TestCaseFactory(new StepRunner(registry)),
            [new ConsoleEventListener(TextWriter.Null, color: false)],
            [new ThrowingReportWriter()]);
        TestRunResult result = await runner.RunAsync(plan, selected, new TestRunRequest(Path.Combine(workspace.Root, "out"), "writer-failure"));
        AssertEx.Equal(0, result.ExitCode, "test itself passed");
        AssertEx.Equal(1, result.ReportErrors.Count);
        AssertEx.Contains("broken: IOException: boom", result.ReportErrors[0]);
    }

    private static async Task StepsSurviveTimeoutAndCancellation()
    {
        using var workspace = new TempWorkspace();
        string Plan(string name, string caseTimeout) =>
            "name = \"" + name + "\"\n[settings]\nartifacts = \"out\"\nreporters = [\"json\", \"markdown\"]\n"
            + "[[cases]]\nid = \"" + name + "\"\ntimeout = \"" + caseTimeout + "\"\n"
            + "[[cases.steps]]\nid = \"first\"\nuses = \"assert\"\nactual = \"kept\"\nexpect = { equals = \"kept\" }\n"
            + "[[cases.steps]]\nid = \"second\"\nuses = \"process\"\n" + TestSupport.ChildArgs("--child-sleep", "10000") + "\n"
            + "[[cases.steps]]\nid = \"third\"\nuses = \"assert\"\nactual = \"x\"\nexpect = { equals = \"x\" }\n";

        TestPlan timeoutPlan = TestSupport.LoadToml(workspace, Plan("case-timeout-steps", "400ms"), "timeout.toml");
        var timeoutWatch = Stopwatch.StartNew();
        var timeout = await TestSupport.RunAsync(timeoutPlan);
        timeoutWatch.Stop();
        AssertEx.True(timeoutWatch.Elapsed < TimeSpan.FromSeconds(5), $"case timeout returned promptly ({timeoutWatch.Elapsed})");
        TestCaseResult timedOutCase = timeout.Result.Cases.Single();
        AssertEx.Equal(TestStatus.TimedOut, timedOutCase.Status);
        AssertEx.Equal(2, timedOutCase.Steps.Count, "completed step plus the interrupted step survive");
        AssertEx.Equal("first", timedOutCase.Steps[0].StepId);
        AssertEx.True(timedOutCase.Steps[0].Passed, "the completed first step is kept");
        AssertEx.Equal("second", timedOutCase.Steps[1].StepId);
        AssertEx.Equal(StepFailureKind.Timeout, timedOutCase.Steps[1].FailureKind);
        AssertEx.Equal(1, timedOutCase.Steps.Count(step => step.Passed));
        using (JsonDocument document = JsonDocument.Parse(File.ReadAllText(Path.Combine(timeout.Result.RunDirectory, "report.json"))))
        {
            JsonElement testCase = document.RootElement.GetProperty("cases")[0];
            AssertEx.Equal(2, testCase.GetProperty("steps").GetArrayLength(), "report.json keeps both steps");
            AssertEx.Equal("timeout", testCase.GetProperty("steps")[1].GetProperty("failureKind").GetString());
        }
        string timeoutMarkdown = File.ReadAllText(Path.Combine(timeout.Result.RunDirectory, "report.md"));
        AssertEx.Contains("| 1/2 |", timeoutMarkdown);
        AssertEx.Contains("Step `second`", timeoutMarkdown);

        TestPlan cancelPlan = TestSupport.LoadToml(workspace, Plan("case-cancel-steps", "30s"), "cancel.toml");
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
        var cancelWatch = Stopwatch.StartNew();
        var canceled = await TestSupport.RunAsync(cancelPlan, cancellationToken: cancellation.Token);
        cancelWatch.Stop();
        AssertEx.True(cancelWatch.Elapsed < TimeSpan.FromSeconds(5), $"cancellation returned promptly ({cancelWatch.Elapsed})");
        AssertEx.True(canceled.Result.Canceled, "the run is marked canceled");
        TestCaseResult canceledCase = canceled.Result.Cases.Single();
        AssertEx.Equal(TestStatus.Canceled, canceledCase.Status);
        AssertEx.Equal(2, canceledCase.Steps.Count, "completed step plus the interrupted step survive cancellation");
        AssertEx.Equal("first", canceledCase.Steps[0].StepId);
        AssertEx.True(canceledCase.Steps[0].Passed, "the completed first step is kept");
        AssertEx.Equal("second", canceledCase.Steps[1].StepId);
        AssertEx.Equal(StepFailureKind.Canceled, canceledCase.Steps[1].FailureKind);
        using (JsonDocument document = JsonDocument.Parse(File.ReadAllText(Path.Combine(canceled.Result.RunDirectory, "report.json"))))
        {
            JsonElement testCase = document.RootElement.GetProperty("cases")[0];
            AssertEx.Equal(2, testCase.GetProperty("steps").GetArrayLength(), "report.json keeps both steps after cancellation");
            AssertEx.Equal("canceled", testCase.GetProperty("steps")[1].GetProperty("failureKind").GetString());
        }
        string cancelMarkdown = File.ReadAllText(Path.Combine(canceled.Result.RunDirectory, "report.md"));
        AssertEx.Contains("| 1/2 |", cancelMarkdown);
    }

    private static async Task StepTimeoutBeatsStubbornHandler()
    {
        using var workspace = new TempWorkspace();
        string toml = """
            [[cases]]
            id = "async-ignores-token"
            [[cases.steps]]
            id = "async"
            uses = "stubborn-async"
            timeout = "150ms"
            [[cases]]
            id = "sync-ignores-token"
            [[cases.steps]]
            id = "sync"
            uses = "stubborn-sync"
            timeout = "100ms"
            """;
        TestPlan plan = TestSupport.LoadToml(workspace, toml);
        ExtensionRegistry registry = BuiltInComponents.CreateRegistry();
        registry.RegisterStepHandler(new StubbornHandler("stubborn-async", asyncDelay: true));
        registry.RegisterStepHandler(new StubbornHandler("stubborn-sync", asyncDelay: false));
        var watch = Stopwatch.StartNew();
        var observation = await TestSupport.RunAsync(plan, registry: registry, reports: false);
        watch.Stop();
        AssertEx.True(watch.Elapsed < TimeSpan.FromSeconds(3), $"stubborn handlers did not delay the run ({watch.Elapsed})");
        AssertEx.Equal(TestStatus.TimedOut, observation.Result.Cases[0].Status, "async handler timed out");
        AssertEx.Equal(StepFailureKind.Timeout, observation.Result.Cases[0].Steps[0].FailureKind);
        AssertEx.Equal(TestStatus.TimedOut, observation.Result.Cases[1].Status, "sync handler cannot report success after its timeout");
        AssertEx.Equal(StepFailureKind.Timeout, observation.Result.Cases[1].Steps[0].FailureKind);
    }

    private static async Task JsonReportIncludesCompleteReportFilesAndErrors()
    {
        using var workspace = new TempWorkspace();
        string toml = """
            name = "Complete JSON"
            [settings]
            artifacts = "out"
            reporters = ["json", "junit", "markdown"]
            [[cases]]
            id = "ok"
            [[cases.steps]]
            uses = "assert"
            actual = "x"
            expect = { equals = "x" }
            """;
        var ok = await TestSupport.RunAsync(TestSupport.LoadToml(workspace, toml));
        AssertEx.Equal(3, ok.Result.ReportFiles.Count);
        using (JsonDocument document = JsonDocument.Parse(File.ReadAllText(Path.Combine(ok.Result.RunDirectory, "report.json"))))
        {
            JsonElement root = document.RootElement;
            string[] files = root.GetProperty("reportFiles").EnumerateArray().Select(item => item.GetString()!).ToArray();
            AssertEx.Equal(3, files.Length);
            AssertEx.True(files[0].EndsWith("report.json", StringComparison.Ordinal), "report.json lists itself");
            AssertEx.True(files[1].EndsWith("junit.xml", StringComparison.Ordinal), "junit report is listed");
            AssertEx.True(files[2].EndsWith("report.md", StringComparison.Ordinal), "markdown report is listed");
            AssertEx.Equal(0, root.GetProperty("reportErrors").GetArrayLength());
        }

        string brokenToml = """
            name = "Broken writer"
            [settings]
            artifacts = "out"
            reporters = ["json", "broken", "markdown"]
            [[cases]]
            id = "ok"
            [[cases.steps]]
            uses = "assert"
            actual = "x"
            expect = { equals = "x" }
            """;
        TestPlan brokenPlan = TestSupport.LoadToml(workspace, brokenToml, "broken.toml");
        ExtensionRegistry registry = BuiltInComponents.CreateRegistry();
        registry.RegisterReportWriter("broken", () => new ThrowingReportWriter());
        var broken = await TestSupport.RunAsync(brokenPlan, registry: registry);
        AssertEx.Equal(1, broken.Result.ReportErrors.Count);
        using (JsonDocument document = JsonDocument.Parse(File.ReadAllText(Path.Combine(broken.Result.RunDirectory, "report.json"))))
        {
            JsonElement root = document.RootElement;
            AssertEx.Equal(1, root.GetProperty("reportErrors").GetArrayLength(), "report.json records the writer failure");
            AssertEx.Contains("broken: IOException: boom", root.GetProperty("reportErrors")[0].GetString()!);
            AssertEx.Equal(2, root.GetProperty("reportFiles").GetArrayLength(), "only the two successful reports are listed");
        }
    }

    private static async Task JUnitIncludesNotExecutedCases()
    {
        using var workspace = new TempWorkspace();
        string failFast = """
            name = "Skip fail fast"
            [settings]
            fail_fast = true
            artifacts = "out"
            reporters = ["json", "junit", "markdown"]
            [[stages]]
            id = "s"
            [[cases]]
            id = "first"
            stage = "s"
            [[cases.steps]]
            uses = "assert"
            actual = "no"
            expect = { equals = "yes" }
            [[cases]]
            id = "second"
            stage = "s"
            [[cases.steps]]
            uses = "assert"
            actual = "x"
            expect = { equals = "x" }
            """;
        var failFastRun = await TestSupport.RunAsync(TestSupport.LoadToml(workspace, failFast, "failfast.toml"));
        XElement root = XDocument.Load(Path.Combine(failFastRun.Result.RunDirectory, "junit.xml")).Root!;
        AssertEx.Equal("2", root.Attribute("tests")!.Value);
        AssertEx.Equal("1", root.Attribute("failures")!.Value);
        AssertEx.Equal("0", root.Attribute("errors")!.Value);
        AssertEx.Equal("1", root.Attribute("skipped")!.Value);
        XElement suite = root.Elements("testsuite").Single();
        AssertEx.Equal("2", suite.Attribute("tests")!.Value);
        AssertEx.Equal("1", suite.Attribute("skipped")!.Value);
        XElement skippedCase = suite.Elements("testcase").Single(testCase => testCase.Attribute("name")!.Value == "second");
        XElement skippedElement = skippedCase.Element("skipped")!;
        AssertEx.Contains("fail_fast", skippedElement.Attribute("message")!.Value);
        AssertEx.Equal("0", skippedCase.Attribute("attempts")!.Value);

        string cancel = """
            name = "Skip canceled"
            [settings]
            artifacts = "out"
            reporters = ["json", "junit"]
            [[cases]]
            id = "one"
            [[cases.steps]]
            uses = "assert"
            actual = "x"
            expect = { equals = "x" }
            [[cases]]
            id = "two"
            [[cases.steps]]
            uses = "assert"
            actual = "x"
            expect = { equals = "x" }
            """;
        TestPlan cancelPlan = TestSupport.LoadToml(workspace, cancel, "cancel.toml");
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        var canceledRun = await TestSupport.RunAsync(cancelPlan, cancellationToken: canceled.Token);
        AssertEx.True(canceledRun.Result.Canceled, "the run is canceled");
        AssertEx.Equal(0, canceledRun.Result.Cases.Count, "no case was executed");
        XElement cancelRoot = XDocument.Load(Path.Combine(canceledRun.Result.RunDirectory, "junit.xml")).Root!;
        AssertEx.Equal("2", cancelRoot.Attribute("tests")!.Value);
        AssertEx.Equal("2", cancelRoot.Attribute("skipped")!.Value);
        AssertEx.Equal("0", cancelRoot.Attribute("errors")!.Value);
        XElement[] skippedCases = cancelRoot.Descendants("testcase").ToArray();
        AssertEx.Equal(2, skippedCases.Length);
        AssertEx.True(skippedCases.All(testCase => testCase.Element("skipped") is not null), "every selected case is skipped");
        AssertEx.True(skippedCases.All(testCase => testCase.Element("skipped")!.Attribute("message")!.Value.Contains("canceled", StringComparison.OrdinalIgnoreCase)), "the skip reason mentions cancellation");
    }

    private sealed class StubbornHandler : ITestStepHandler
    {
        private readonly bool _asyncDelay;

        public StubbornHandler(string kind, bool asyncDelay)
        {
            Kind = kind;
            _asyncDelay = asyncDelay;
        }

        public string Kind { get; }

        public Task<StepOutcome> ExecuteAsync(StepInvocation invocation, CancellationToken cancellationToken)
        {
            if (_asyncDelay) return DelayIgnoringTokenAsync();
            Thread.Sleep(400);
            return Task.FromResult(StepOutcome.Success("late success"));
        }

        private static async Task<StepOutcome> DelayIgnoringTokenAsync()
        {
            await Task.Delay(2000);
            return StepOutcome.Success("late success");
        }
    }

    private sealed class SequencedHandler : ITestStepHandler
    {
        private readonly int _failuresBeforeSuccess;
        private int _calls;

        public SequencedHandler(string kind, int failuresBeforeSuccess)
        {
            Kind = kind;
            _failuresBeforeSuccess = failuresBeforeSuccess;
        }

        public string Kind { get; }
        public int Calls => _calls;

        public Task<StepOutcome> ExecuteAsync(StepInvocation invocation, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            _calls++;
            if (_calls <= _failuresBeforeSuccess)
            {
                return Task.FromResult(StepOutcome.Failure("transient failure", [new CheckResult("eventually succeeds", false, "injected failure")], new Dictionary<string, object?> { ["call"] = _calls }));
            }
            return Task.FromResult(StepOutcome.Success("succeeded", data: new Dictionary<string, object?> { ["call"] = _calls }));
        }
    }

    private sealed class ThrowingReportWriter : IReportWriter
    {
        public string Name => "broken";
        public Task<string> WriteAsync(TestRunResult result, CancellationToken cancellationToken = default)
            => throw new IOException("boom");
    }
}
