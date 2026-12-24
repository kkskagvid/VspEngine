using AutoTest.Core.Abstractions;
using AutoTest.Core.Model;
using AutoTest.Core.Runtime;

namespace AutoTest.Core.Steps;

/// <summary>Applies the shared text expectations to any rendered value, usually a previous step output.</summary>
public sealed class AssertStepHandler : StepHandlerBase
{
    public override string Kind => "assert";

    public override Task<StepOutcome> ExecuteAsync(StepInvocation invocation, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        StepOptions options = invocation.Options;
        options.RejectUnknown("actual", "expect", "label");
        string actual = options.GetString("actual");
        string label = options.GetStringOrNull("label") ?? "actual";
        TextExpectation expectation = TextExpectation.Parse(options, "expect", label)
            ?? throw new StepOptionException("Option 'expect' is required and must contain text expectations.");
        IReadOnlyList<CheckResult> checks = expectation.Evaluate(actual);
        return Task.FromResult(FromChecks($"{checks.Count} assertion(s) passed.", checks, new Dictionary<string, object?> { ["actual"] = actual }));
    }
}
