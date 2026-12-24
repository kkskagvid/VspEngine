using AutoTest.Core.Abstractions;
using AutoTest.Core.Model;
using AutoTest.Core.Runtime;

namespace AutoTest.Core.Runtime;

/// <summary>Default case type: delegates its ordered work to a composed <see cref="IStepRunner"/>.</summary>
public sealed class StepTestCase : TestCaseBase
{
    private readonly IStepRunner _stepRunner;

    public StepTestCase(TestCaseDefinition definition, IStepRunner stepRunner) : base(definition)
    {
        _stepRunner = stepRunner;
    }

    public override string Kind => "steps";

    protected override async Task<CaseAttemptOutcome> ExecuteAttemptAsync(TestExecutionContext context, CancellationToken cancellationToken)
    {
        IReadOnlyList<StepResult> steps = await _stepRunner.ExecuteAsync(context, cancellationToken).ConfigureAwait(false);
        StepResult[] failed = steps.Where(step => !step.Passed).ToArray();
        if (failed.Length == 0)
            return new CaseAttemptOutcome(TestStatus.Passed, steps, null);

        TestStatus status = failed.Any(step => step.FailureKind == StepFailureKind.Error) ? TestStatus.Error
            : failed.Any(step => step.FailureKind == StepFailureKind.Timeout) ? TestStatus.TimedOut
            : failed.Any(step => step.FailureKind == StepFailureKind.Canceled) ? TestStatus.Canceled
            : TestStatus.Failed;
        string error = string.Join("; ", failed.Select(step => $"'{step.DisplayName}': {step.Error ?? step.Summary}"));
        return new CaseAttemptOutcome(status, steps, error);
    }
}

/// <summary>Default factory. Swap it in an embedding host to plug in other <see cref="ITestCase"/> subclasses.</summary>
public sealed class TestCaseFactory : ITestCaseFactory
{
    private readonly IStepRunner _stepRunner;

    public TestCaseFactory(IStepRunner stepRunner) => _stepRunner = stepRunner;

    public ITestCase Create(TestCaseDefinition definition) => new StepTestCase(definition, _stepRunner);
}
