using System.Globalization;
using System.Text;
using AutoTest.Core.Abstractions;
using AutoTest.Core.Model;

namespace AutoTest.Core.Reporting;

/// <summary>Writes a compact review report: status table first, failure evidence below it.</summary>
public sealed class MarkdownReportWriter : IReportWriter
{
    public string Name => "markdown";

    public async Task<string> WriteAsync(TestRunResult result, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var text = new StringBuilder();
        text.Append("# AutoTest report — ").AppendLine(EscapeInline(result.PlanName));
        text.AppendLine();
        text.Append("- **Plan file:** `").Append(result.PlanPath.Replace("`", "\\`", StringComparison.Ordinal)).AppendLine("`");
        text.Append("- **Run:** `").Append(result.RunId).AppendLine("`");
        text.Append("- **Started (UTC):** ").Append(result.StartedAtUtc.ToString("O", CultureInfo.InvariantCulture)).AppendLine();
        text.Append("- **Duration:** ").AppendLine(ConsoleEventListener.FormatDuration(result.Duration));
        text.Append("- **Result:** ").Append(result.Canceled ? "CANCELED" : result.Failed == 0 ? "PASSED" : "FAILED").AppendLine();
        text.Append("- **Cases:** ").Append(result.Passed).Append(" passed, ").Append(result.Failed).Append(" not passed, ").Append(result.Selected.Cases.Count).AppendLine(" selected");
        text.Append("- **Artifacts:** `").Append(result.RunDirectory.Replace("`", "\\`", StringComparison.Ordinal)).AppendLine("`");
        text.AppendLine();
        if (result.Canceled) text.AppendLine("> The run was canceled; the table only contains cases that finished.");
        if (result.StoppedByFailFast) text.Append("> ").AppendLine((result.StopReason ?? "fail_fast stopped the run.").Replace("\n", " ", StringComparison.Ordinal));
        if (result.Canceled || result.StoppedByFailFast) text.AppendLine();

        text.AppendLine("| Stage | Case | Status | Duration | Attempts | Steps |");
        text.AppendLine("|---|---|---|---:|---:|---:|");
        foreach (TestCaseResult testCase in result.Cases)
        {
            text.Append("| ").Append(Cell(testCase.StageId)).Append(" | ").Append(Cell(testCase.CaseId))
                .Append(" | ").Append(StatusLabel(testCase.Status))
                .Append(" | ").Append(ConsoleEventListener.FormatDuration(testCase.Duration))
                .Append(" | ").Append(testCase.Attempts)
                .Append(" | ").Append(testCase.Steps.Count(step => step.Passed)).Append("/").Append(testCase.Steps.Count).AppendLine(" |");
        }
        text.AppendLine();

        TestCaseResult[] failed = result.Cases.Where(testCase => !testCase.Passed).ToArray();
        if (failed.Length > 0)
        {
            text.AppendLine("## Failures");
            text.AppendLine();
            foreach (TestCaseResult testCase in failed)
            {
                text.Append("### `").Append(testCase.CaseId).Append("` — ").Append(StatusLabel(testCase.Status)).AppendLine();
                text.AppendLine();
                text.Append("- **Title:** ").AppendLine(EscapeInline(testCase.Title));
                text.Append("- **Stage:** `").Append(testCase.StageId).AppendLine("`");
                if (!string.IsNullOrWhiteSpace(testCase.Error)) text.Append("- **Error:** ").AppendLine(EscapeInline(testCase.Error));
                text.Append("- **Artifacts:** `").Append(testCase.ArtifactDirectory.Replace("`", "\\`", StringComparison.Ordinal)).AppendLine("`");
                text.AppendLine();
                foreach (StepResult step in testCase.Steps.Where(step => !step.Passed))
                {
                    text.Append("- Step `").Append(step.StepId).Append("` (`").Append(step.Kind).Append("`) — ").AppendLine(EscapeInline(step.Summary));
                    foreach (CheckResult check in step.FailedChecks)
                    {
                        text.Append("  - **FAIL** ").Append(EscapeInline(check.Name));
                        if (check.Message is not null) text.Append(": ").Append(EscapeInline(check.Message));
                        text.AppendLine();
                    }
                    foreach (string key in new[] { "stdout_file", "stderr_file" })
                    {
                        if (step.Data.TryGetValue(key, out object? value) && value is string artifactPath)
                            text.Append("  - ").Append(key).Append(": `").Append(artifactPath.Replace("`", "\\`", StringComparison.Ordinal)).AppendLine("`");
                    }
                }
                text.AppendLine();
            }
        }

        var executedIds = new HashSet<string>(result.Cases.Select(testCase => testCase.CaseId), StringComparer.OrdinalIgnoreCase);
        SelectedTestCase[] notExecuted = result.Selected.Cases.Where(selected => !executedIds.Contains(selected.Case.Id)).ToArray();
        if (notExecuted.Length > 0)
        {
            text.AppendLine("## Not executed");
            text.AppendLine();
            foreach (SelectedTestCase selected in notExecuted)
                text.Append("- `").Append(selected.Stage.Id).Append("/").Append(selected.Case.Id).AppendLine("`");
            text.AppendLine();
        }

        if (result.ReportErrors.Count > 0)
        {
            text.AppendLine("## Report errors");
            text.AppendLine();
            foreach (string error in result.ReportErrors) text.Append("- ").AppendLine(EscapeInline(error));
            text.AppendLine();
        }

        string path = Path.Combine(result.RunDirectory, "report.md");
        await File.WriteAllTextAsync(path, text.ToString(), new UTF8Encoding(false), cancellationToken);
        return path;
    }

    private static string StatusLabel(TestStatus status) => status switch
    {
        TestStatus.Passed => "PASS",
        TestStatus.Failed => "FAIL",
        TestStatus.TimedOut => "TIMEOUT",
        TestStatus.Error => "ERROR",
        TestStatus.Canceled => "CANCELED",
        _ => status.ToString().ToUpperInvariant(),
    };

    private static string Cell(string text) => EscapeInline(text).Replace("|", "\\|", StringComparison.Ordinal);

    private static string EscapeInline(string text) => text.Replace("\r\n", " ", StringComparison.Ordinal).Replace("\n", " ", StringComparison.Ordinal).Replace("\r", " ", StringComparison.Ordinal);
}
