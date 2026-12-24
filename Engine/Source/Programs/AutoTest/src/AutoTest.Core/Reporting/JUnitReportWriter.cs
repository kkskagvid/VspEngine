using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using AutoTest.Core.Abstractions;
using AutoTest.Core.Model;

namespace AutoTest.Core.Reporting;

/// <summary>
/// Writes a JUnit XML report with one suite per selected stage. Selected cases that never ran
/// (fail_fast or cancellation) are emitted as skipped test cases instead of being dropped.
/// </summary>
public sealed class JUnitReportWriter : IReportWriter
{
    public string Name => "junit";

    public Task<string> WriteAsync(TestRunResult result, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var executedIds = new HashSet<string>(result.Cases.Select(testCase => testCase.CaseId), StringComparer.OrdinalIgnoreCase);
        SelectedTestCase[] notExecuted = result.Selected.Cases
            .Where(selected => !executedIds.Contains(selected.Case.Id))
            .ToArray();
        string skipMessage = NotExecutedMessage(result);

        XElement root = new("testsuites",
            new XAttribute("name", result.PlanName),
            new XAttribute("tests", result.Cases.Count + notExecuted.Length),
            new XAttribute("failures", result.Cases.Count(testCase => testCase.Status == TestStatus.Failed)),
            new XAttribute("errors", result.Cases.Count(testCase => testCase.Status is TestStatus.Error or TestStatus.TimedOut or TestStatus.Canceled)),
            new XAttribute("skipped", notExecuted.Length),
            new XAttribute("time", Seconds(result.Duration)));

        foreach (StageDefinition stage in result.Selected.Stages)
        {
            TestCaseResult[] cases = result.Cases.Where(testCase => string.Equals(testCase.StageId, stage.Id, StringComparison.OrdinalIgnoreCase)).ToArray();
            SelectedTestCase[] skipped = notExecuted.Where(selected => string.Equals(selected.Stage.Id, stage.Id, StringComparison.OrdinalIgnoreCase)).ToArray();
            if (cases.Length == 0 && skipped.Length == 0) continue;
            var suite = new XElement("testsuite",
                new XAttribute("name", $"{stage.Id} - {stage.Title}"),
                new XAttribute("tests", cases.Length + skipped.Length),
                new XAttribute("failures", cases.Count(testCase => testCase.Status == TestStatus.Failed)),
                new XAttribute("errors", cases.Count(testCase => testCase.Status is TestStatus.Error or TestStatus.TimedOut or TestStatus.Canceled)),
                new XAttribute("skipped", skipped.Length),
                new XAttribute("time", Seconds(cases.Aggregate(TimeSpan.Zero, (sum, testCase) => sum + testCase.Duration))),
                new XAttribute("timestamp", result.StartedAtUtc.ToString("O", CultureInfo.InvariantCulture)));

            foreach (TestCaseResult testCase in cases)
            {
                var testCaseElement = new XElement("testcase",
                    new XAttribute("name", testCase.CaseId),
                    new XAttribute("classname", stage.Id),
                    new XAttribute("time", Seconds(testCase.Duration)),
                    new XAttribute("attempts", testCase.Attempts));
                if (testCase.Status == TestStatus.Failed)
                {
                    testCaseElement.Add(new XElement("failure",
                        new XAttribute("type", testCase.Status.ToString()),
                        new XAttribute("message", Sanitize(FirstLine(testCase.Error ?? "Assertion failed."), 500)),
                        Sanitize(BuildDetail(testCase))));
                }
                else if (!testCase.Passed)
                {
                    testCaseElement.Add(new XElement("error",
                        new XAttribute("type", testCase.Status.ToString()),
                        new XAttribute("message", Sanitize(FirstLine(testCase.Error ?? testCase.Status.ToString()), 500)),
                        Sanitize(BuildDetail(testCase))));
                }
                testCaseElement.Add(new XElement("system-out", Sanitize(StepSummary(testCase))));
                suite.Add(testCaseElement);
            }
            foreach (SelectedTestCase selected in skipped)
            {
                suite.Add(new XElement("testcase",
                    new XAttribute("name", selected.Case.Id),
                    new XAttribute("classname", stage.Id),
                    new XAttribute("time", "0.000"),
                    new XAttribute("attempts", 0),
                    new XElement("skipped", new XAttribute("message", Sanitize(skipMessage, 500)))));
            }
            root.Add(suite);
        }

        var document = new XDocument(new XDeclaration("1.0", "utf-8", null), root);
        string path = Path.Combine(result.RunDirectory, "junit.xml");
        using (var writer = XmlWriter.Create(path, new XmlWriterSettings { Indent = true, Encoding = new UTF8Encoding(false) }))
            document.Save(writer);
        return Task.FromResult(path);
    }

    private static string NotExecutedMessage(TestRunResult result)
    {
        string reason = result.Canceled ? "the run was canceled"
            : result.StoppedByFailFast ? "fail_fast stopped the run"
            : "the case was selected but did not run";
        if (string.IsNullOrWhiteSpace(result.StopReason)) return $"Not executed ({reason}).";
        string detail = result.StopReason.StartsWith(reason, StringComparison.OrdinalIgnoreCase)
            ? result.StopReason
            : $"{reason}: {result.StopReason}";
        return $"Not executed ({detail}).";
    }

    private static string BuildDetail(TestCaseResult result)
    {
        var builder = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(result.Error)) builder.AppendLine(result.Error);
        foreach (StepResult step in result.Steps.Where(step => !step.Passed))
        {
            builder.Append("step ").Append(step.DisplayName).Append(" [").Append(step.Kind).Append("]: ").AppendLine(step.Summary);
            foreach (CheckResult check in step.FailedChecks)
                builder.Append("  - ").Append(check.Name).Append(check.Message is null ? string.Empty : ": " + check.Message).AppendLine();
            foreach (string key in new[] { "stdout_file", "stderr_file" })
            {
                if (step.Data.TryGetValue(key, out object? value) && value is string path) builder.Append("  artifact: ").AppendLine(path);
            }
        }
        return builder.ToString();
    }

    private static string StepSummary(TestCaseResult result)
        => string.Join(Environment.NewLine, result.Steps.Select(step => $"[{(step.Passed ? "PASS" : "FAIL")}] {step.DisplayName} [{step.Kind}] {step.Summary}"));

    private static string Seconds(TimeSpan value) => value.TotalSeconds.ToString("0.000", CultureInfo.InvariantCulture);

    private static string FirstLine(string value)
        => value.Replace("\r", string.Empty, StringComparison.Ordinal).Split('\n', 2)[0].Trim();

    private static string Sanitize(string value) => Sanitize(value, int.MaxValue);

    private static string Sanitize(string value, int maximumLength)
    {
        var builder = new StringBuilder(Math.Min(value.Length, maximumLength));
        for (int index = 0; index < value.Length && builder.Length < maximumLength; index++)
        {
            char current = value[index];
            if (char.IsHighSurrogate(current) && index + 1 < value.Length && char.IsLowSurrogate(value[index + 1]))
            {
                builder.Append(current).Append(value[++index]);
            }
            else if (char.IsSurrogate(current))
            {
                builder.Append('\uFFFD');
            }
            else if (current is '\t' or '\n' or '\r' || (current >= 0x20 && current != 0xFFFE && current != 0xFFFF))
            {
                builder.Append(current);
            }
            else
            {
                builder.Append(' ');
            }
        }
        return builder.ToString();
    }
}
