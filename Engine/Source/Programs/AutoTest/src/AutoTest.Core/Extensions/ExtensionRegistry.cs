using AutoTest.Core.Abstractions;

namespace AutoTest.Core.Extensions;

/// <summary>Name-to-implementation registry shared by built-ins and loaded extension assemblies.</summary>
public sealed class ExtensionRegistry : IStepHandlerRegistry
{
    private readonly Dictionary<string, ITestStepHandler> _handlers = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Func<IReportWriter>> _reporters = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyCollection<string> HandlerKinds => _handlers.Keys.Order(StringComparer.OrdinalIgnoreCase).ToArray();
    public IReadOnlyCollection<string> ReporterNames => _reporters.Keys.Order(StringComparer.OrdinalIgnoreCase).ToArray();

    public void RegisterStepHandler(ITestStepHandler handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        if (string.IsNullOrWhiteSpace(handler.Kind))
            throw new ArgumentException("A step handler must declare a non-empty Kind.", nameof(handler));
        if (!_handlers.TryAdd(handler.Kind, handler))
            throw new InvalidOperationException($"Step handler kind '{handler.Kind}' is already registered.");
    }

    public void RegisterReportWriter(string name, Func<IReportWriter> factory)
    {
        ArgumentNullException.ThrowIfNull(factory);
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("A report writer needs a non-empty name.", nameof(name));
        if (!_reporters.TryAdd(name, factory))
            throw new InvalidOperationException($"Report writer '{name}' is already registered.");
    }

    public ITestStepHandler? FindHandler(string kind)
        => _handlers.TryGetValue(kind, out ITestStepHandler? handler) ? handler : null;

    public bool HasReporter(string name) => _reporters.ContainsKey(name);

    public IReportWriter CreateReportWriter(string name)
    {
        if (!_reporters.TryGetValue(name, out Func<IReportWriter>? factory))
            throw new InvalidOperationException($"Report writer '{name}' is not registered.");
        return factory();
    }
}
