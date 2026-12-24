using AutoTest.Core.Model;
using AutoTest.Core.Runtime;

namespace AutoTest.Core.Abstractions;

/// <summary>
/// The primary extension point. A handler owns one <c>uses = "..."</c> kind and may read any
/// option from the step table. Implementations are registered in an <see cref="Extensions.ExtensionRegistry"/>
/// directly or through an extension assembly.
/// </summary>
public interface ITestStepHandler
{
    /// <summary>The value used by <c>uses</c>, for example <c>process</c> or <c>json_assert</c>.</summary>
    string Kind { get; }

    /// <summary>Run one attempt. Retries, per-step timeout and result metadata are handled by the runner.</summary>
    Task<StepOutcome> ExecuteAsync(StepInvocation invocation, CancellationToken cancellationToken);
}

public interface IStepHandlerRegistry
{
    /// <summary>Case-insensitive lookup. Returns null when the kind is not registered.</summary>
    ITestStepHandler? FindHandler(string kind);

    IReadOnlyCollection<string> HandlerKinds { get; }
}
