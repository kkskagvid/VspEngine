using System.Reflection;
using AutoTest.Core.Abstractions;
using AutoTest.Core.Configuration;
using AutoTest.Core.Extensions;
using AutoTest.Core.Model;
using AutoTest.Core.Reporting;
using AutoTest.Core.Runtime;

namespace AutoTest.Tests;

internal static class AssertEx
{
    public static void True(bool condition, string message)
    {
        if (!condition) throw new Exception("Assertion failed: " + message);
    }

    public static void False(bool condition, string message) => True(!condition, message);

    public static void Equal<T>(T expected, T actual, string? context = null)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new Exception($"Assertion failed{(context is null ? string.Empty : " (" + context + ")")}: expected <{expected}> but was <{actual}>.");
    }

    public static void Contains(string expectedSubstring, string actual, string? context = null)
    {
        if (!actual.Contains(expectedSubstring, StringComparison.Ordinal))
            throw new Exception($"Assertion failed{(context is null ? string.Empty : " (" + context + ")")}: expected substring <{expectedSubstring}> in <{actual}>.");
    }

    public static void NotContains(string forbiddenSubstring, string actual, string? context = null)
    {
        if (actual.Contains(forbiddenSubstring, StringComparison.Ordinal))
            throw new Exception($"Assertion failed{(context is null ? string.Empty : " (" + context + ")")}: did not expect substring <{forbiddenSubstring}> in <{actual}>.");
    }

    public static T Throws<T>(Action action, string? context = null) where T : Exception
    {
        try
        {
            action();
        }
        catch (T exception)
        {
            return exception;
        }
        throw new Exception($"Assertion failed{(context is null ? string.Empty : " (" + context + ")")}: expected {typeof(T).Name} to be thrown.");
    }

    public static async Task<T> ThrowsAsync<T>(Func<Task> action, string? context = null) where T : Exception
    {
        try
        {
            await action();
        }
        catch (T exception)
        {
            return exception;
        }
        throw new Exception($"Assertion failed{(context is null ? string.Empty : " (" + context + ")")}: expected {typeof(T).Name} to be thrown.");
    }
}

internal sealed class TempWorkspace : IDisposable
{
    public TempWorkspace()
    {
        Root = Path.Combine(AppContext.BaseDirectory, ".test-work", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Root);
    }

    public string Root { get; }
    public string PathOf(string relative) => Path.Combine(Root, relative.Replace('/', Path.DirectorySeparatorChar));

    public string Write(string relative, string content)
    {
        string path = PathOf(relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content, new System.Text.UTF8Encoding(false));
        return path;
    }

    public void Dispose()
    {
        try { Directory.Delete(Root, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}

internal sealed record RunObservation(TestRunResult Result, string ConsoleText);

internal static class TestSupport
{
    public static string Q(string value)
        => "\"" + value.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal)
            .Replace("\r", "\\r", StringComparison.Ordinal)
            .Replace("\n", "\\n", StringComparison.Ordinal)
            .Replace("\t", "\\t", StringComparison.Ordinal) + "\"";

    public static (string Command, string[] PrefixArgs) SelfCommand()
    {
        string process = Environment.ProcessPath ?? throw new InvalidOperationException("Environment.ProcessPath is unavailable.");
        string assembly = Assembly.GetExecutingAssembly().Location;
        if (string.Equals(Path.GetFileNameWithoutExtension(process), "dotnet", StringComparison.OrdinalIgnoreCase))
            return (process, [assembly]);
        return (process, []);
    }

    public static string TomlArgs(params string[] args)
        => string.Join(", ", SelfCommand().PrefixArgs.Concat(args).Select(Q));

    public static string ChildArgs(params string[] args) => "command = " + Q(SelfCommand().Command) + "\nargs = [" + TomlArgs(args) + "]";

    public static TestPlan LoadToml(TempWorkspace workspace, string toml, string fileName = "autotest.toml")
        => PlanLoader.LoadFile(workspace.Write(fileName, toml));

    public static async Task<RunObservation> RunAsync(
        TestPlan plan,
        TestSelectionRequest? selection = null,
        ExtensionRegistry? registry = null,
        IReadOnlyDictionary<string, string>? overrides = null,
        bool reports = true,
        CancellationToken cancellationToken = default)
    {
        registry ??= BuiltInComponents.CreateRegistry();
        PluginLoader.LoadForPlan(plan, registry);
        PlanValidator.Validate(plan, registry);
        SelectedPlan selected = TestSelector.Select(plan, selection);
        IReportWriter[] writers = reports ? plan.Settings.Reporters.Select(registry.CreateReportWriter).ToArray() : [];
        var output = new StringWriter();
        var listener = new ConsoleEventListener(output, color: false);
        var runner = new TestRunner(new TestCaseFactory(new StepRunner(registry)), [listener], writers);
        string runId = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture) + "-" + Guid.NewGuid().ToString("N")[..8];
        string artifactsRoot = Path.Combine(plan.ConfigDirectory, plan.Settings.ArtifactsDirectory);
        TestRunResult result = await runner.RunAsync(plan, selected, new TestRunRequest(artifactsRoot, runId, overrides), cancellationToken);
        return new RunObservation(result, output.ToString());
    }

    public static StepResult OnlyStep(RunObservation observation)
    {
        AssertEx.Equal(1, observation.Result.Cases.Count, "executed case count");
        AssertEx.Equal(1, observation.Result.Cases[0].Steps.Count, "executed step count");
        return observation.Result.Cases[0].Steps[0];
    }

    public static string StepName(string stepId)
    {
        string? prefix = Environment.GetEnvironmentVariable("AUTOTEST_TEST_STEP_PREFIX");
        return prefix is null ? stepId : prefix + stepId;
    }
}
