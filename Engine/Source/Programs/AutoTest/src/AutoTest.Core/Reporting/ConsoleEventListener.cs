using System.Globalization;
using AutoTest.Core.Abstractions;
using AutoTest.Core.Model;

namespace AutoTest.Core.Reporting;

/// <summary>Human-readable live output. It observes; it never changes a result.</summary>
public sealed class ConsoleEventListener : ITestEventListener
{
    private const string Reset = "\u001b[0m";
    private const string Bold = "\u001b[1m";
    private const string Dim = "\u001b[2m";
    private const string Red = "\u001b[31m";
    private const string Green = "\u001b[32m";
    private const string Yellow = "\u001b[33m";
    private const string Cyan = "\u001b[36m";

    private readonly TextWriter _writer;
    private readonly bool _color;
    private string? _lastStageId;

    public ConsoleEventListener(TextWriter writer, bool color)
    {
        _writer = writer;
        _color = color;
    }

    public ValueTask OnRunStartedAsync(RunStartedInfo info, CancellationToken cancellationToken = default)
    {
        _writer.WriteLine();
        _writer.WriteLine($"{Paint(Bold, "AutoTest")}  {info.PlanName}");
        _writer.WriteLine($"Run        {info.RunId}");
        _writer.WriteLine($"Artifacts  {info.RunDirectory}");
        _writer.WriteLine($"{info.Selected.Cases.Count} case(s) in {info.Selected.Stages.Count} stage(s).");
        return ValueTask.CompletedTask;
    }

    public ValueTask OnCaseStartedAsync(CaseStartedInfo info, CancellationToken cancellationToken = default)
    {
        if (!string.Equals(_lastStageId, info.Case.StageId, StringComparison.OrdinalIgnoreCase))
        {
            _lastStageId = info.Case.StageId;
            _writer.WriteLine();
            _writer.WriteLine(Paint(Cyan + Bold, $"[{info.Case.StageId}] {info.StageTitle}"));
        }
        _writer.WriteLine($"  RUN   {info.Case.Id}");
        return ValueTask.CompletedTask;
    }

    public ValueTask OnCaseFinishedAsync(CaseFinishedInfo info, CancellationToken cancellationToken = default)
    {
        TestCaseResult result = info.Result;
        string duration = FormatDuration(result.Duration);
        string attempts = result.Attempts > 1 ? $", {result.Attempts} attempts" : string.Empty;
        if (result.Passed)
        {
            _writer.WriteLine($"  {Paint(Green + Bold, "PASS")}  {result.CaseId}  {Paint(Dim, $"({duration}{attempts})")}");
            return ValueTask.CompletedTask;
        }

        string label = result.Status switch
        {
            TestStatus.TimedOut => "TIME",
            TestStatus.Error => "ERR ",
            TestStatus.Canceled => "STOP",
            _ => "FAIL",
        };
        _writer.WriteLine($"  {Paint(Red + Bold, label)}  {result.CaseId}  {Paint(Dim, $"({duration}{attempts})")}");
        if (!string.IsNullOrWhiteSpace(result.Error))
            _writer.WriteLine($"        {Paint(Red, SingleLine(result.Error))}");

        foreach (StepResult step in result.Steps.Where(step => !step.Passed))
        {
            _writer.WriteLine($"        step {step.DisplayName} [{step.Kind}] — {SingleLine(step.Summary)}");
            foreach (CheckResult check in step.FailedChecks)
            {
                string detail = check.Message is null ? check.Name : $"{check.Name}: {SingleLine(check.Message)}";
                _writer.WriteLine($"          - {detail}");
            }
            foreach (string artifact in DisplayArtifacts(step))
                _writer.WriteLine($"          {Paint(Dim, "artifact: " + artifact)}");
        }
        return ValueTask.CompletedTask;
    }

    public ValueTask OnRunFinishedAsync(TestRunResult result, CancellationToken cancellationToken = default)
    {
        TestCaseResult[] executed = result.Cases.ToArray();
        int passed = executed.Count(testCase => testCase.Status == TestStatus.Passed);
        int failed = executed.Count(testCase => testCase.Status == TestStatus.Failed);
        int errored = executed.Count(testCase => testCase.Status == TestStatus.Error);
        int timedOut = executed.Count(testCase => testCase.Status == TestStatus.TimedOut);
        int canceled = executed.Count(testCase => testCase.Status == TestStatus.Canceled);

        _writer.WriteLine();
        string verdict = result.Canceled ? Paint(Yellow + Bold, "CANCELED")
            : result.Failed == 0 ? Paint(Green + Bold, "PASSED") : Paint(Red + Bold, "FAILED");
        _writer.WriteLine($"{verdict}  {passed} passed, {failed} failed, {errored} error, {timedOut} timed out, {canceled} canceled  ({FormatDuration(result.Duration)})");
        if (result.Canceled) _writer.WriteLine("The run was canceled; not every selected case executed.");
        if (result.StoppedByFailFast) _writer.WriteLine(result.StopReason ?? "fail_fast stopped the run.");
        _writer.WriteLine($"Artifacts  {result.RunDirectory}");
        foreach (string report in result.ReportFiles) _writer.WriteLine($"Report     {report}");
        foreach (string reportError in result.ReportErrors) _writer.WriteLine(Paint(Yellow, $"Report error: {reportError}"));
        _writer.Flush();
        return ValueTask.CompletedTask;
    }

    public static string FormatDuration(TimeSpan duration)
    {
        if (duration.TotalSeconds >= 60) return $"{(int)duration.TotalMinutes}m {duration.Seconds}.{duration.Milliseconds:000}s";
        if (duration.TotalSeconds >= 1) return string.Create(CultureInfo.InvariantCulture, $"{duration.TotalSeconds:0.00}s");
        return string.Create(CultureInfo.InvariantCulture, $"{duration.TotalMilliseconds:0} ms");
    }

    private static IEnumerable<string> DisplayArtifacts(StepResult step)
    {
        foreach (string key in new[] { "stdout_file", "stderr_file" })
        {
            if (step.Data.TryGetValue(key, out object? value) && value is string path && path.Length > 0)
                yield return path;
        }
    }

    private static string SingleLine(string text)
        => text.Replace("\r\n", " ", StringComparison.Ordinal).Replace('\n', ' ').Replace('\r', ' ').Trim();

    private string Paint(string code, string text) => _color ? code + text + Reset : text;
}
