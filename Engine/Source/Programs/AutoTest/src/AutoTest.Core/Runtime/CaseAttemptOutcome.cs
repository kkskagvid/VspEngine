using AutoTest.Core.Model;

namespace AutoTest.Core.Runtime;

/// <summary>Result of one attempt, before the template method adds timing and retry information.</summary>
public sealed record CaseAttemptOutcome(
    TestStatus Status,
    IReadOnlyList<StepResult> Steps,
    string? Error);
