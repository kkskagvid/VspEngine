using System.Diagnostics;
using AutoTest.Core.Abstractions;
using AutoTest.Core.Model;
using AutoTest.Core.Runtime;

namespace AutoTest.Core.Runtime;

/// <summary>
/// Template-method base for test cases: timeout, retries, exception-to-status mapping, attempt reset and
/// result construction live here. Subclasses only implement one attempt. Retry composition stays transparent
/// to concrete cases.
/// </summary>
public abstract class TestCaseBase : ITestCase
{
    protected TestCaseBase(TestCaseDefinition definition)
    {
        Definition = definition;
    }

    public TestCaseDefinition Definition { get; }
    public abstract string Kind { get; }

    public async Task<TestCaseResult> ExecuteAsync(TestExecutionContext context, CancellationToken cancellationToken)
    {
        var total = Stopwatch.StartNew();
        int maximumAttempts = Definition.Retries >= int.MaxValue ? int.MaxValue : Definition.Retries + 1;
        CaseAttemptOutcome outcome = new(TestStatus.Error, [], "The case did not run.");
        int attemptsMade = 0;
        int attempt = 0;

        while (true)
        {
            attempt++;
            attemptsMade = attempt;
            context.BeginAttempt();
            using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutSource.CancelAfter(Definition.Timeout);
            try
            {
                outcome = await ExecuteAttemptAsync(context, timeoutSource.Token).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                timeoutSource.Token.ThrowIfCancellationRequested();
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                outcome = new CaseAttemptOutcome(TestStatus.Canceled, context.AttemptSteps.ToArray(), "The run was canceled.");
            }
            catch (OperationCanceledException) when (timeoutSource.IsCancellationRequested)
            {
                outcome = new CaseAttemptOutcome(
                    TestStatus.TimedOut,
                    StepsAfterCaseTimeout(context.AttemptSteps, Definition.Timeout),
                    $"Test case timed out after {Definition.Timeout}.");
            }
            catch (Exception exception)
            {
                outcome = new CaseAttemptOutcome(TestStatus.Error, context.AttemptSteps.ToArray(), $"Unhandled {exception.GetType().Name}: {exception.Message}");
            }
            finally
            {
                context.TerminateBackgroundProcesses();
            }

            if (outcome.Status == TestStatus.Passed || cancellationToken.IsCancellationRequested || outcome.Status == TestStatus.Canceled)
                break;
            if (attempt >= maximumAttempts) break;
        }

        total.Stop();
        return new TestCaseResult(
            Definition.Id,
            Definition.StageId,
            Definition.Title,
            outcome.Status,
            total.Elapsed,
            attemptsMade,
            outcome.Steps,
            outcome.Error,
            context.CaseArtifactDirectory);
    }

    /// <summary>
    /// A step interrupted by the case timeout is recorded as Canceled by the step runner (it cannot tell a
    /// caller cancellation from the outer timeout). When the timeout is the cause, report it as Timeout.
    /// </summary>
    private static IReadOnlyList<StepResult> StepsAfterCaseTimeout(IReadOnlyList<StepResult> steps, TimeSpan timeout)
    {
        if (steps.Count == 0) return steps;
        StepResult[] copy = steps.ToArray();
        StepResult last = copy[^1];
        if (last.FailureKind != StepFailureKind.Canceled) return copy;
        string error = $"Step did not complete before the case timeout ({timeout}).";
        copy[^1] = last with
        {
            FailureKind = StepFailureKind.Timeout,
            Summary = "Step timed out with the case.",
            Error = error,
            Checks = [new CheckResult("step completes before the case timeout", false, error)],
        };
        return copy;
    }

    /// <summary>Runs one attempt. The token is already linked to the per-case timeout.</summary>
    protected abstract Task<CaseAttemptOutcome> ExecuteAttemptAsync(TestExecutionContext context, CancellationToken cancellationToken);
}
