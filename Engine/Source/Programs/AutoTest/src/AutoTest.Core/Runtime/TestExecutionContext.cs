using System.Globalization;
using System.Text.RegularExpressions;
using AutoTest.Core.Abstractions;
using AutoTest.Core.Model;

namespace AutoTest.Core.Runtime;

/// <summary>
/// State shared by the steps of one case attempt: resolved variables, captured step data,
/// artifact locations and path resolution. Each case gets its own instance.
/// </summary>
public sealed class TestExecutionContext
{
    private static readonly Regex Placeholder = new(
        @"\{\{\s*([A-Za-z_][A-Za-z0-9_.-]*)\s*\}\}",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private readonly IReadOnlyDictionary<string, object?> _userVariables;
    private readonly IReadOnlyDictionary<string, string> _overrides;
    private readonly Dictionary<string, IReadOnlyDictionary<string, object?>> _steps = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, object?> _resolvedVariables = new(StringComparer.Ordinal);
    private readonly List<string> _resolving = [];
    private readonly List<StepResult> _attemptSteps = [];
    private readonly List<BackgroundProcess> _backgroundProcesses = [];

    public TestExecutionContext(
        TestPlan plan,
        StageDefinition stage,
        TestCaseDefinition testCase,
        string runId,
        string artifactDirectory,
        string caseArtifactDirectory,
        IReadOnlyDictionary<string, string>? overrides = null)
    {
        Plan = plan;
        Stage = stage;
        Case = testCase;
        RunId = runId;
        ArtifactDirectory = artifactDirectory;
        CaseArtifactDirectory = caseArtifactDirectory;
        _userVariables = plan.Variables;
        _overrides = overrides ?? new Dictionary<string, string>(StringComparer.Ordinal);
    }

    public TestPlan Plan { get; }
    public StageDefinition Stage { get; }
    public TestCaseDefinition Case { get; }
    public string RunId { get; }
    public string ArtifactDirectory { get; }
    public string CaseArtifactDirectory { get; }

    /// <summary>
    /// Step results already finished (or interrupted) during the current attempt. The attempt is cleared on
    /// retry, but if a case timeout or cancellation interrupts the attempt these results still reach the report.
    /// </summary>
    public IReadOnlyList<StepResult> AttemptSteps => _attemptSteps;

    /// <summary>External processes started by start_process during the current attempt.</summary>
    public IReadOnlyList<BackgroundProcess> BackgroundProcesses => _backgroundProcesses;

    public void AddBackgroundProcess(BackgroundProcess process) => _backgroundProcesses.Add(process);

    /// <summary>Stops and disposes every process the attempt left running. Called after each attempt.</summary>
    public void TerminateBackgroundProcesses()
    {
        foreach (BackgroundProcess process in _backgroundProcesses) process.Dispose();
        _backgroundProcesses.Clear();
    }

    /// <summary>Clears attempt-local data before the next attempt of the same case.</summary>
    public void BeginAttempt()
    {
        _steps.Clear();
        _resolvedVariables.Clear();
        _resolving.Clear();
        _attemptSteps.Clear();
    }

    /// <summary>Records the final result of one step so an interrupted attempt can still report it.</summary>
    public void RecordStepResult(StepResult result) => _attemptSteps.Add(result);

    /// <summary>Makes the data of a completed step available as <c>{{ steps.&lt;id&gt;.&lt;key&gt; }}</c>.</summary>
    public void RegisterStepData(string stepId, IReadOnlyDictionary<string, object?> data)
    {
        var copy = new Dictionary<string, object?>(data, StringComparer.Ordinal);
        _steps[stepId] = copy;
    }

    /// <summary>Renders every <c>{{ dotted.name }}</c> placeholder in a configuration string.</summary>
    public string Render(string template)
    {
        if (string.IsNullOrEmpty(template)) return template;
        return Placeholder.Replace(template, match => RenderValue(Resolve(match.Groups[1].Value), match.Groups[1].Value));
    }

    /// <summary>Resolves a path option against the plan directory, never against the caller's CWD.</summary>
    public string ResolvePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new TemplateException("A path option rendered to an empty value.");
        try
        {
            return Path.GetFullPath(Path.IsPathRooted(path) ? path : Path.Combine(Plan.ConfigDirectory, path));
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            throw new TemplateException($"Path '{path}' is not valid: {exception.Message}", exception);
        }
    }

    private object? Resolve(string identifier)
    {
        switch (identifier)
        {
            case "configDir": return Plan.ConfigDirectory;
            case "configPath": return Plan.ConfigPath;
            case "configName": return Path.GetFileName(Plan.ConfigPath);
            case "planName": return Plan.Name;
            case "runId": return RunId;
            case "artifactDir": return ArtifactDirectory;
            case "caseDir": return CaseArtifactDirectory;
            case "caseId": return Case.Id;
            case "caseTitle": return Case.Title;
            case "stageId": return Stage.Id;
            case "stageTitle": return Stage.Title;
        }

        string[] path = identifier.Split('.');
        if (path[0] == "env")
        {
            if (path.Length != 2) throw new TemplateException($"Use env.NAME for an environment variable, not '{{{{{identifier}}}}}'.");
            string? environmentValue = Environment.GetEnvironmentVariable(path[1]);
            if (environmentValue is null)
                throw new TemplateException($"Environment variable '{path[1]}' is not set; it is referenced as '{{{{{identifier}}}}}'.");
            return environmentValue;
        }

        if (path[0] == "steps")
        {
            if (path.Length < 3) throw new TemplateException($"Use steps.STEP.KEY for step data, not '{{{{{identifier}}}}}'.");
            if (!_steps.TryGetValue(path[1], out IReadOnlyDictionary<string, object?>? data)
                || !TryDescend(data, path.AsSpan(2), out object? stepValue))
                throw new TemplateException($"Step data '{identifier}' is not available. It must come from an earlier, completed step.");
            return stepValue;
        }

        if (_overrides.TryGetValue(identifier, out string? overridden)) return overridden;
        if (!_userVariables.TryGetValue(path[0], out object? raw))
            throw new TemplateException($"Unknown variable '{{{{{identifier}}}}}'. Declare it under [variables] or pass --set.");
        object? resolvedRoot = ResolveUserVariable(path[0], raw);
        if (path.Length == 1) return resolvedRoot;
        if (!TryDescend(resolvedRoot, path.AsSpan(1), out object? nested))
            throw new TemplateException($"Variable '{{{{{identifier}}}}}' does not exist in the value of '{path[0]}'.");
        return nested;
    }

    private object? ResolveUserVariable(string name, object? raw)
    {
        if (_resolvedVariables.TryGetValue(name, out object? cached)) return cached;
        int cycleStart = _resolving.FindIndex(item => string.Equals(item, name, StringComparison.Ordinal));
        if (cycleStart >= 0)
        {
            var cycle = _resolving.Skip(cycleStart).Append(name);
            throw new TemplateException($"Variable reference cycle: {string.Join(" -> ", cycle)}.");
        }

        _resolving.Add(name);
        try
        {
            object? resolved = ResolveRawValue(raw);
            _resolvedVariables[name] = resolved;
            return resolved;
        }
        finally
        {
            _resolving.RemoveAt(_resolving.Count - 1);
        }
    }

    private object? ResolveRawValue(object? raw) => raw switch
    {
        string text => Render(text),
        Dictionary<string, object?> table => ResolveTable(table),
        List<object?> list => list.Select(ResolveRawValue).ToList(),
        _ => raw,
    };

    private Dictionary<string, object?> ResolveTable(Dictionary<string, object?> table)
    {
        var resolved = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var pair in table) resolved[pair.Key] = ResolveRawValue(pair.Value);
        return resolved;
    }

    private static bool TryDescend(object? current, ReadOnlySpan<string> parts, out object? value)
    {
        value = current;
        foreach (string part in parts)
        {
            if (value is IReadOnlyDictionary<string, object?> table)
            {
                if (!table.TryGetValue(part, out value)) return false;
            }
            else if (value is List<object?> list && int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out int index)
                     && index >= 0 && index < list.Count)
            {
                value = list[index];
            }
            else
            {
                value = null;
                return false;
            }
        }
        return true;
    }

    private static string RenderValue(object? value, string identifier) => value switch
    {
        null => string.Empty,
        string text => text,
        bool boolean => boolean ? "true" : "false",
        long integer => integer.ToString(CultureInfo.InvariantCulture),
        int integer => integer.ToString(CultureInfo.InvariantCulture),
        double number => number.ToString("R", CultureInfo.InvariantCulture),
        float number => number.ToString("R", CultureInfo.InvariantCulture),
        _ => throw new TemplateException($"Variable '{{{{{identifier}}}}}' is not a scalar and cannot be interpolated directly. Reference one of its fields instead."),
    };
}
