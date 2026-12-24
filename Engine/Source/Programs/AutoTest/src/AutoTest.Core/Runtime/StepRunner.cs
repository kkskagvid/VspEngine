using System.Diagnostics;
using AutoTest.Core.Abstractions;
using AutoTest.Core.Model;

namespace AutoTest.Core.Runtime;

/// <summary>
/// Executes steps in order with per-step retries, optional timeouts, error isolation and output capture.
/// A failure normally stops the remaining steps; <c>continue_on_error</c> opts into collecting more failures.
/// </summary>
public sealed class StepRunner : IStepRunner
{
    private readonly IStepHandlerRegistry _handlers;

    public StepRunner(IStepHandlerRegistry handlers) => _handlers = handlers;

    public async Task<IReadOnlyList<StepResult>> ExecuteAsync(TestExecutionContext context, CancellationToken cancellationToken)
    {
        foreach (StepDefinition definition in context.Case.Steps)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var stepWatch = Stopwatch.StartNew();
            StepResult result;
            try
            {
                result = await ExecuteStepAsync(context, definition, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                stepWatch.Stop();
                // The caller canceled or the case timeout fired while this step was in flight. Remember the
                // interrupted step so the report shows which step was running when the attempt ended.
                context.RecordStepResult(InterruptedStep(definition, stepWatch.Elapsed));
                throw;
            }
            context.RecordStepResult(result);
            // Data from every completed step is registered, including failing steps: a following
            // continue_on_error step can inspect failure evidence. Only the final attempt is registered.
            context.RegisterStepData(definition.Id, result.Data);
            if (!result.Passed && !definition.ContinueOnError) break;
        }
        return context.AttemptSteps;
    }

    private static StepResult InterruptedStep(StepDefinition definition, TimeSpan elapsed)
    {
        const string message = "The step was interrupted before it completed (the run was canceled or the case timed out).";
        return new StepResult(
            definition.Id,
            definition.Name,
            definition.Kind,
            Passed: false,
            Summary: "Step was interrupted by cancellation.",
            Checks: [new CheckResult("step completes", false, message)],
            Data: new Dictionary<string, object?>(StringComparer.Ordinal),
            Error: message,
            FailureKind: StepFailureKind.Canceled,
            Duration: elapsed,
            Attempts: 1);
    }

    private async Task<StepResult> ExecuteStepAsync(TestExecutionContext context, StepDefinition definition, CancellationToken cancellationToken)
    {
        int retries = definition.Retries ?? context.Plan.Settings.DefaultRetries;
        int maximumAttempts = retries >= int.MaxValue ? int.MaxValue : retries + 1;
        StepResult result = null!;
        int attempt = 0;

        while (true)
        {
            attempt++;
            cancellationToken.ThrowIfCancellationRequested();
            var invocation = new StepInvocation(context.Case, definition, context);
            var stopwatch = Stopwatch.StartNew();
            var checks = new List<CheckResult>();
            IReadOnlyDictionary<string, object?> data = new Dictionary<string, object?>(StringComparer.Ordinal);
            StepFailureKind failureKind = StepFailureKind.None;
            string summary;
            string? error = null;

            using CancellationTokenSource? timeoutSource = definition.Timeout is { } timeout
                ? CancellationTokenSource.CreateLinkedTokenSource(cancellationToken)
                : null;
            if (timeoutSource is not null) timeoutSource.CancelAfter(definition.Timeout!.Value);
            CancellationToken attemptToken = timeoutSource?.Token ?? cancellationToken;

            try
            {
                ITestStepHandler handler = _handlers.FindHandler(definition.Kind)
                    ?? throw new InvalidOperationException($"Step handler kind '{definition.Kind}' is not registered.");
                StepOutcome? outcome = await handler.ExecuteAsync(invocation, attemptToken).WaitAsync(attemptToken).ConfigureAwait(false)
                    ?? throw new InvalidOperationException($"Step handler '{definition.Kind}' returned null.");
                // A handler may finish without observing its token (synchronous file APIs, for example).
                // The timeout/cancellation stays authoritative: never turn that outcome into a pass.
                attemptToken.ThrowIfCancellationRequested();
                checks.AddRange(outcome.Checks ?? []);
                data = outcome.Data ?? data;
                summary = outcome.Summary;
                if (outcome.Passed)
                {
                    failureKind = StepFailureKind.None;
                }
                else
                {
                    failureKind = StepFailureKind.Assertion;
                    error = outcome.Error ?? outcome.Summary;
                    if (checks.Count == 0) checks.Add(new CheckResult(outcome.Summary, false, error));
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (OperationCanceledException) when (timeoutSource?.IsCancellationRequested == true)
            {
                failureKind = StepFailureKind.Timeout;
                summary = "Step timed out.";
                error = $"Step timed out after {definition.Timeout}.";
                checks.Add(new CheckResult($"step completes within {definition.Timeout}", false, error));
            }
            catch (Exception exception)
            {
                failureKind = StepFailureKind.Error;
                summary = "Step failed with an error.";
                error = $"{exception.GetType().Name}: {exception.Message}";
                checks.Add(new CheckResult("step completed without an error", false, error));
            }

            stopwatch.Stop();
            result = new StepResult(
                definition.Id,
                definition.Name,
                definition.Kind,
                failureKind == StepFailureKind.None,
                summary,
                checks,
                data,
                error,
                failureKind,
                stopwatch.Elapsed,
                attempt);

            if (result.Passed || attempt >= maximumAttempts) break;
            if (cancellationToken.IsCancellationRequested) break;
        }

        return result;
    }
}
