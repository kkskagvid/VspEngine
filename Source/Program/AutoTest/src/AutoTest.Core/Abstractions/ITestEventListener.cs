using AutoTest.Core.Model;

namespace AutoTest.Core.Abstractions;

/// <summary>Information available when a run starts.</summary>
public sealed record RunStartedInfo(
    string RunId,
    string PlanName,
    string PlanPath,
    string RunDirectory,
    DateTimeOffset StartedAtUtc,
    SelectedPlan Selected);

public sealed record CaseStartedInfo(TestCaseDefinition Case, string StageTitle, int Index, int Total);
public sealed record CaseFinishedInfo(TestCaseResult Result, int Index, int Total);

/// <summary>Receives live lifecycle notifications. Observers must not change test results.</summary>
public interface ITestEventListener
{
    ValueTask OnRunStartedAsync(RunStartedInfo info, CancellationToken cancellationToken = default);
    ValueTask OnCaseStartedAsync(CaseStartedInfo info, CancellationToken cancellationToken = default);
    ValueTask OnCaseFinishedAsync(CaseFinishedInfo info, CancellationToken cancellationToken = default);
    ValueTask OnRunFinishedAsync(TestRunResult result, CancellationToken cancellationToken = default);
}
