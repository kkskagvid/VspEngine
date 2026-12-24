using AutoTest.Core.Model;

namespace AutoTest.Core.Abstractions;

/// <summary>Writes a final, machine- or human-readable report into the run artifact directory.</summary>
public interface IReportWriter
{
    /// <summary>The name used in <c>settings.reporters</c>.</summary>
    string Name { get; }

    /// <summary>Writes the report and returns the path of its primary file.</summary>
    Task<string> WriteAsync(TestRunResult result, CancellationToken cancellationToken = default);
}

/// <summary>A plugin entry point discovered in assemblies listed under <c>settings.plugins</c>.</summary>
public interface IAutoTestExtension
{
    string Name { get; }
    void Register(Extensions.ExtensionRegistry registry);
}
