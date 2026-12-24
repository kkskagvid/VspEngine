namespace AutoTest.Core.Model;

public enum StepFailureKind
{
    None,
    Assertion,
    Timeout,
    Error,
    Canceled,
}

public enum TestStatus
{
    Passed,
    Failed,
    TimedOut,
    Error,
    Canceled,
}

/// <summary>One observable assertion made by a step.</summary>
public sealed record CheckResult(string Name, bool Passed, string? Message = null);

/// <summary>What an <c>ITestStepHandler</c> returns. Timing and retries belong to the runner.</summary>
public sealed record StepOutcome(
    bool Passed,
    string Summary,
    IReadOnlyList<CheckResult> Checks,
    IReadOnlyDictionary<string, object?>? Data = null,
    string? Error = null)
{
    public static StepOutcome Success(string summary, IReadOnlyList<CheckResult>? checks = null, IReadOnlyDictionary<string, object?>? data = null)
        => new(true, summary, checks ?? [], data);

    public static StepOutcome Failure(string summary, IReadOnlyList<CheckResult> checks, IReadOnlyDictionary<string, object?>? data = null, string? error = null)
        => new(false, summary, checks, data, error ?? summary);
}

public sealed record StepResult(
    string StepId,
    string DisplayName,
    string Kind,
    bool Passed,
    string Summary,
    IReadOnlyList<CheckResult> Checks,
    IReadOnlyDictionary<string, object?> Data,
    string? Error,
    StepFailureKind FailureKind,
    TimeSpan Duration,
    int Attempts)
{
    public IEnumerable<CheckResult> FailedChecks => Checks.Where(check => !check.Passed);
}

public sealed record TestCaseResult(
    string CaseId,
    string StageId,
    string Title,
    TestStatus Status,
    TimeSpan Duration,
    int Attempts,
    IReadOnlyList<StepResult> Steps,
    string? Error,
    string ArtifactDirectory)
{
    public bool Passed => Status == TestStatus.Passed;
}

/// <summary>Result of one run, including the material needed by every report writer.</summary>
public sealed class TestRunResult
{
    public required string RunId { get; init; }
    public required string PlanName { get; init; }
    public required string PlanPath { get; init; }
    public required DateTimeOffset StartedAtUtc { get; init; }
    public required DateTimeOffset EndedAtUtc { get; init; }
    public required string RunDirectory { get; init; }
    public required IReadOnlyList<TestCaseResult> Cases { get; init; }
    public required SelectedPlan Selected { get; init; }
    public bool Canceled { get; init; }
    public bool StoppedByFailFast { get; init; }
    public string? StopReason { get; init; }
    public List<string> ReportFiles { get; } = [];
    public List<string> ReportErrors { get; } = [];

    public TimeSpan Duration => EndedAtUtc - StartedAtUtc;
    public int Passed => Cases.Count(result => result.Passed);
    public int Failed => Cases.Count - Passed;
    public int ExitCode => Canceled ? 130 : Failed == 0 ? 0 : 1;
}
