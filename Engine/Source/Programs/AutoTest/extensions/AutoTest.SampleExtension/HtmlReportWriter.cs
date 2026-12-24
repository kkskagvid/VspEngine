using System.Net;
using System.Text;
using AutoTest.Core.Abstractions;
using AutoTest.Core.Model;

namespace AutoTest.SampleExtension;

/// <summary>A tiny custom report writer proving that reports are extensible too.</summary>
public sealed class HtmlReportWriter : IReportWriter
{
    public string Name => "html";

    public async Task<string> WriteAsync(TestRunResult result, CancellationToken cancellationToken = default)
    {
        var html = new StringBuilder();
        string verdict = result.Canceled ? "CANCELED" : result.Failed == 0 ? "PASSED" : "FAILED";
        html.Append("<!doctype html><html><head><meta charset=\"utf-8\"><title>AutoTest report</title>")
            .Append("<style>body{font:15px system-ui,sans-serif;max-width:1100px;margin:2rem auto;padding:0 1rem}")
            .Append("table{border-collapse:collapse;width:100%}td,th{padding:.4rem .6rem;border-bottom:1px solid #ddd;text-align:left}")
            .Append(".PASS{color:#087a24}.FAIL,.ERROR,.TIMEOUT,.CANCELED{color:#b00020}pre{white-space:pre-wrap;background:#f6f6f6;padding:.75rem}")
            .Append(".note{padding:.5rem .75rem;background:#fff6d5;border-left:4px solid #d8a400}</style>")
            .Append("</head><body>");
        html.Append("<h1>AutoTest report — ").Append(E(result.PlanName)).Append("</h1>");
        html.Append("<p>Run <code>").Append(E(result.RunId)).Append("</code> · ")
            .Append(verdict).Append(" · ").Append(result.Passed).Append(" passed, ").Append(result.Failed).Append(" not passed, ")
            .Append(result.Selected.Cases.Count).Append(" selected · ").Append(E(result.Duration.ToString())).Append("</p>");
        if (result.Canceled) html.Append("<p class=\"note\">The run was canceled; the table only contains cases that finished.</p>");
        if (result.StoppedByFailFast) html.Append("<p class=\"note\">").Append(E(result.StopReason ?? "fail_fast stopped the run.")).Append("</p>");
        html.Append("<table><thead><tr><th>Stage</th><th>Case</th><th>Status</th><th>Duration</th><th>Attempts</th></tr></thead><tbody>");
        foreach (TestCaseResult testCase in result.Cases)
        {
            string label = StatusLabel(testCase.Status);
            html.Append("<tr><td>").Append(E(testCase.StageId)).Append("</td><td>").Append(E(testCase.CaseId)).Append("</td><td class=\"")
                .Append(label).Append("\">").Append(label)
                .Append("</td><td>").Append(E(testCase.Duration.ToString())).Append("</td><td>").Append(testCase.Attempts).Append("</td></tr>");
        }
        html.Append("</tbody></table>");
        foreach (TestCaseResult testCase in result.Cases.Where(testCase => !testCase.Passed))
        {
            html.Append("<h2>").Append(E(testCase.CaseId)).Append("</h2><pre>").Append(E(testCase.Error ?? string.Empty));
            foreach (StepResult step in testCase.Steps.Where(step => !step.Passed))
            {
                html.Append("\n\nstep ").Append(E(step.DisplayName)).Append(": ").Append(E(step.Summary));
                foreach (CheckResult check in step.FailedChecks) html.Append("\n - ").Append(E(check.Name)).Append(": ").Append(E(check.Message ?? string.Empty));
            }
            html.Append("</pre>");
        }
        var executedIds = new HashSet<string>(result.Cases.Select(testCase => testCase.CaseId), StringComparer.OrdinalIgnoreCase);
        SelectedTestCase[] notExecuted = result.Selected.Cases.Where(selected => !executedIds.Contains(selected.Case.Id)).ToArray();
        if (notExecuted.Length > 0)
        {
            html.Append("<h2>Not executed</h2><ul>");
            foreach (SelectedTestCase selected in notExecuted)
                html.Append("<li>").Append(E(selected.Stage.Id)).Append('/').Append(E(selected.Case.Id)).Append("</li>");
            html.Append("</ul>");
        }
        html.Append("</body></html>");
        string path = Path.Combine(result.RunDirectory, "report.html");
        await File.WriteAllTextAsync(path, html.ToString(), new UTF8Encoding(false), cancellationToken);
        return path;
    }

    private static string E(string value) => WebUtility.HtmlEncode(value);

    private static string StatusLabel(TestStatus status) => status switch
    {
        TestStatus.Passed => "PASS",
        TestStatus.Failed => "FAIL",
        TestStatus.TimedOut => "TIMEOUT",
        TestStatus.Error => "ERROR",
        TestStatus.Canceled => "CANCELED",
        _ => status.ToString().ToUpperInvariant(),
    };
}
