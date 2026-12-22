using AutoTest.Core.Abstractions;
using AutoTest.Core.Model;
using AutoTest.Core.Reporting;

namespace AutoTest.Core.Runtime;

/// <summary>Inputs for one run. The CLI builds this after selection and directory resolution.</summary>
public sealed record TestRunRequest(
    string ArtifactsRoot,
    string RunId,
    IReadOnlyDictionary<string, string>? VariableOverrides = null);

/// <summary>
/// Orchestrates a selected plan. It composes an <see cref="ITestCaseFactory"/>, an arbitrary set of
/// <see cref="ITestEventListener"/> observers and <see cref="IReportWriter"/> report writers, and adds
/// run-level concerns: artifact directories, fail-fast, cancellation and report generation.
/// </summary>
public sealed class TestRunner
{
    private readonly ITestCaseFactory _caseFactory;
    private readonly IReadOnlyList<ITestEventListener> _listeners;
    private readonly IReadOnlyList<IReportWriter> _reportWriters;

    public TestRunner(
        ITestCaseFactory caseFactory,
        IEnumerable<ITestEventListener> listeners,
        IEnumerable<IReportWriter> reportWriters)
    {
        _caseFactory = caseFactory;
        _listeners = listeners.ToArray();
        _reportWriters = reportWriters.ToArray();
    }

    public async Task<TestRunResult> RunAsync(
        TestPlan plan,
        SelectedPlan selected,
        TestRunRequest request,
        CancellationToken cancellationToken = default)
    {
        if (selected.Cases.Count == 0) throw new InvalidOperationException("Cannot run a plan with no selected cases.");
        ValidateRunId(request.RunId);
        string artifactsRoot = Path.GetFullPath(request.ArtifactsRoot);
        string runDirectory = Path.GetFullPath(Path.Combine(artifactsRoot, "runs", request.RunId));
        Directory.CreateDirectory(runDirectory);

        DateTimeOffset startedAt = DateTimeOffset.UtcNow;
        var startedInfo = new RunStartedInfo(request.RunId, plan.Name, plan.ConfigPath, runDirectory, startedAt, selected);
        foreach (ITestEventListener listener in _listeners)
            await listener.OnRunStartedAsync(startedInfo, cancellationToken).ConfigureAwait(false);

        var results = new List<TestCaseResult>(selected.Cases.Count);
        bool canceled = false;
        bool stoppedByFailFast = false;
        string? stopReason = null;
        int total = selected.Cases.Count;

        for (int index = 0; index < total; index++)
        {
            SelectedTestCase selectedCase = selected.Cases[index];
            TestCaseDefinition definition = selectedCase.Case;
            if (cancellationToken.IsCancellationRequested)
            {
                canceled = true;
                stopReason = "Cancellation was requested before the next case started.";
                break;
            }

            string caseDirectory = Path.Combine(runDirectory, "cases", definition.Id);
            Directory.CreateDirectory(caseDirectory);
            var context = new TestExecutionContext(
                plan,
                selectedCase.Stage,
                definition,
                request.RunId,
                runDirectory,
                caseDirectory,
                request.VariableOverrides);
            var caseStarted = new CaseStartedInfo(definition, selectedCase.Stage.Title, index + 1, total);
            foreach (ITestEventListener listener in _listeners)
                await listener.OnCaseStartedAsync(caseStarted, cancellationToken).ConfigureAwait(false);

            TestCaseResult result;
            try
            {
                ITestCase executable = _caseFactory.Create(definition);
                result = await executable.ExecuteAsync(context, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                result = new TestCaseResult(definition.Id, definition.StageId, definition.Title, TestStatus.Canceled, TimeSpan.Zero, 1, [], "The run was canceled.", caseDirectory);
            }
            catch (Exception exception)
            {
                result = new TestCaseResult(definition.Id, definition.StageId, definition.Title, TestStatus.Error, TimeSpan.Zero, 1, [], $"{exception.GetType().Name}: {exception.Message}", caseDirectory);
            }

            results.Add(result);
            var caseFinished = new CaseFinishedInfo(result, index + 1, total);
            foreach (ITestEventListener listener in _listeners)
                await listener.OnCaseFinishedAsync(caseFinished, cancellationToken).ConfigureAwait(false);

            if (result.Status == TestStatus.Canceled || cancellationToken.IsCancellationRequested)
            {
                canceled = true;
                stopReason = "The run was canceled while a case was executing.";
                break;
            }
            if (!result.Passed && plan.Settings.FailFast)
            {
                stoppedByFailFast = true;
                stopReason = $"fail_fast stopped the run after '{definition.Id}' failed.";
                break;
            }
        }

        DateTimeOffset endedAt = DateTimeOffset.UtcNow;
        var runResult = new TestRunResult
        {
            RunId = request.RunId,
            PlanName = plan.Name,
            PlanPath = plan.ConfigPath,
            StartedAtUtc = startedAt,
            EndedAtUtc = endedAt,
            RunDirectory = runDirectory,
            Cases = results,
            Selected = selected,
            Canceled = canceled,
            StoppedByFailFast = stoppedByFailFast,
            StopReason = stopReason,
        };

        foreach (IReportWriter writer in _reportWriters)
        {
            try
            {
                string path = await writer.WriteAsync(runResult, CancellationToken.None).ConfigureAwait(false);
                runResult.ReportFiles.Add(path);
            }
            catch (Exception exception)
            {
                runResult.ReportErrors.Add($"{writer.Name}: {exception.GetType().Name}: {exception.Message}");
            }
        }

        await RefreshJsonReportAsync(runResult).ConfigureAwait(false);

        foreach (ITestEventListener listener in _listeners)
            await listener.OnRunFinishedAsync(runResult, CancellationToken.None).ConfigureAwait(false);
        return runResult;
    }

    /// <summary>
    /// <c>report.json</c> is the machine-readable summary of the whole run, including the report files and
    /// report errors. Those are only known after every writer ran, so the JSON snapshot is rewritten last.
    /// </summary>
    private async Task RefreshJsonReportAsync(TestRunResult runResult)
    {
        JsonReportWriter? json = _reportWriters.OfType<JsonReportWriter>().LastOrDefault();
        if (json is null) return;
        string jsonPath = Path.GetFullPath(Path.Combine(runResult.RunDirectory, "report.json"));
        if (!runResult.ReportFiles.Any(path => string.Equals(Path.GetFullPath(path), jsonPath, StringComparison.OrdinalIgnoreCase)))
            return; // the first JSON write failed; ReportErrors already says why
        try
        {
            await json.WriteAsync(runResult, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            runResult.ReportErrors.Add($"{json.Name}: {exception.GetType().Name}: {exception.Message}");
        }
    }

    private static void ValidateRunId(string runId)
    {
        if (string.IsNullOrWhiteSpace(runId) || runId is "." or ".." || runId.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
            || runId.Contains('/') || runId.Contains('\\'))
            throw new ArgumentException($"Run id '{runId}' is not a safe directory name.", nameof(runId));
    }
}
