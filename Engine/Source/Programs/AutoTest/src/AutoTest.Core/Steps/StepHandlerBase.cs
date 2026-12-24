using AutoTest.Core.Abstractions;
using AutoTest.Core.Model;
using AutoTest.Core.Runtime;

namespace AutoTest.Core.Steps;

/// <summary>Shared check aggregation and artifact helpers for built-in step handlers.</summary>
public abstract class StepHandlerBase : ITestStepHandler
{
    public abstract string Kind { get; }

    public abstract Task<StepOutcome> ExecuteAsync(StepInvocation invocation, CancellationToken cancellationToken);

    protected static StepOutcome FromChecks(
        string successSummary,
        IReadOnlyList<CheckResult> checks,
        IReadOnlyDictionary<string, object?>? data = null,
        string? failureSummary = null)
    {
        CheckResult[] failed = checks.Where(check => !check.Passed).ToArray();
        if (failed.Length == 0)
            return StepOutcome.Success(successSummary, checks, data);
        string details = string.Join("; ", failed.Select(check => check.Message is null ? check.Name : $"{check.Name}: {check.Message}"));
        return StepOutcome.Failure(failureSummary ?? $"{failed.Length} of {checks.Count} check(s) failed.", checks, data, details);
    }

    protected static string WriteArtifact(StepInvocation invocation, string fileName, string content)
    {
        Directory.CreateDirectory(invocation.CaseArtifactDirectory);
        string path = Path.Combine(invocation.CaseArtifactDirectory, fileName);
        File.WriteAllText(path, content);
        return path;
    }
}
