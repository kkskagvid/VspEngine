using AutoTest.Core.Model;
using AutoTest.Core.Runtime;

namespace AutoTest.Core.Abstractions;

/// <summary>An executable test case. Configuration normally creates one through <c>StepTestCase</c>.</summary>
public interface ITestCase
{
    TestCaseDefinition Definition { get; }
    string Kind { get; }
    Task<TestCaseResult> ExecuteAsync(TestExecutionContext context, CancellationToken cancellationToken);
}

/// <summary>Executes the ordered steps of one case attempt. Composed into every <c>StepTestCase</c>.</summary>
public interface IStepRunner
{
    Task<IReadOnlyList<StepResult>> ExecuteAsync(TestExecutionContext context, CancellationToken cancellationToken);
}

/// <summary>Creates an executable case from its definition. Replace it to support custom case types.</summary>
public interface ITestCaseFactory
{
    ITestCase Create(TestCaseDefinition definition);
}
