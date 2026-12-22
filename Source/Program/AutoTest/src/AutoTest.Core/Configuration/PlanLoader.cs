using System.Globalization;
using System.Text.RegularExpressions;
using AutoTest.Core.Abstractions;
using AutoTest.Core.Model;

namespace AutoTest.Core.Configuration;

/// <summary>Turns a TOML document into a validated, immutable-by-convention test plan.</summary>
public static class PlanLoader
{
    private static readonly Regex IdentifierPattern =
        new("^[A-Za-z0-9][A-Za-z0-9_.-]*$", RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private const int MaximumRetries = 1000;

    private static readonly HashSet<string> ReservedDeviceNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    public static TestPlan LoadFile(string path)
    {
        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(path);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            throw new ConfigurationException($"Invalid configuration path '{path}': {exception.Message}", exception);
        }

        if (!File.Exists(fullPath))
            throw new ConfigurationException($"Configuration file not found: {fullPath}");

        Dictionary<string, object?> root;
        try
        {
            root = TomlParser.ParseFile(fullPath);
        }
        catch (TomlParseException exception)
        {
            throw new ConfigurationException($"TOML syntax error: {exception.Message}", exception);
        }
        catch (IOException exception)
        {
            throw new ConfigurationException($"Cannot read configuration: {exception.Message}", exception);
        }

        return Load(root, fullPath);
    }

    public static TestPlan Load(IReadOnlyDictionary<string, object?> root, string configPath)
    {
        string fullPath = Path.GetFullPath(configPath);
        string configDirectory = Path.GetDirectoryName(fullPath) ?? Environment.CurrentDirectory;
        RejectUnknown(root, "top level", "name", "description", "settings", "variables", "stages", "cases");

        string name = GetOptionalString(root, "name", "test plan") ?? Path.GetFileNameWithoutExtension(fullPath);
        if (string.IsNullOrWhiteSpace(name))
            throw new ConfigurationException("Plan name must not be empty.");
        string description = GetOptionalString(root, "description", "test plan") ?? string.Empty;

        PlanSettings settings = ParseSettings(GetOptionalTable(root, "settings", "top level"));
        IReadOnlyDictionary<string, object?> variables = ParseVariables(GetOptionalTable(root, "variables", "top level"));

        object? rawStagesValue = root.GetValueOrDefault("stages");
        bool stagesWereDeclared = rawStagesValue is not null;
        var stages = new List<StageDefinition>();
        if (rawStagesValue is not null)
        {
            foreach (var (stageTable, index) in EnumerateTableArray(rawStagesValue, "stages", "Use [[stages]] when declaring a stage."))
                stages.Add(ParseStage(stageTable, index));
        }

        var stageIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (StageDefinition stage in stages)
        {
            if (!stageIds.Add(stage.Id))
                throw new ConfigurationException($"Duplicate stage id '{stage.Id}'.");
        }

        object? rawCasesValue = root.GetValueOrDefault("cases");
        if (rawCasesValue is null)
            throw new ConfigurationException("The plan declares no cases. Add at least one [[cases]] table.");

        var rawCases = new List<(int Index, IReadOnlyDictionary<string, object?> Table)>();
        foreach (var (caseTable, index) in EnumerateTableArray(rawCasesValue, "cases", "Use [[cases]] when declaring a test case."))
            rawCases.Add((index, caseTable));
        if (rawCases.Count == 0)
            throw new ConfigurationException("The plan declares no cases. Add at least one [[cases]] table.");

        bool everyCaseUsesImplicitStage = rawCases.All(pair => !pair.Table.ContainsKey("stage"));
        if (!stagesWereDeclared)
        {
            if (!everyCaseUsesImplicitStage)
            {
                string explicitStage = rawCases.First(pair => pair.Table.ContainsKey("stage")).Table["stage"]?.ToString() ?? "?";
                throw new ConfigurationException($"Case references stage '{explicitStage}', but the plan declares no [[stages]].");
            }
            stages.Add(new StageDefinition("default", "Default", "Cases that do not name a stage.", Enabled: true));
            stageIds.Add("default");
        }

        var cases = new List<TestCaseDefinition>();
        var caseIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (index, caseTable) in rawCases)
        {
            TestCaseDefinition testCase = ParseCase(caseTable, index, settings);
            if (!stageIds.Contains(testCase.StageId))
                throw new ConfigurationException($"Case '{testCase.Id}' references unknown stage '{testCase.StageId}'.");
            if (!caseIds.Add(testCase.Id))
                throw new ConfigurationException($"Duplicate case id '{testCase.Id}'.");
            cases.Add(testCase);
        }

        return new TestPlan(name, description, fullPath, configDirectory, settings, variables, stages, cases);
    }

    private static PlanSettings ParseSettings(IReadOnlyDictionary<string, object?>? table)
    {
        if (table is null) return new PlanSettings();
        RejectUnknown(table, "settings", "artifacts", "fail_fast", "default_timeout", "default_retries", "plugins", "reporters");

        var defaults = new PlanSettings();
        string artifacts = GetOptionalString(table, "artifacts", "settings") ?? defaults.ArtifactsDirectory;
        if (string.IsNullOrWhiteSpace(artifacts))
            throw new ConfigurationException("settings.artifacts must not be empty.");
        bool failFast = GetOptionalBool(table, "fail_fast", "settings") ?? defaults.FailFast;
        TimeSpan defaultTimeout = table.TryGetValue("default_timeout", out object? timeoutValue)
            ? ParseDuration(timeoutValue, "settings.default_timeout", allowZero: false)
            : defaults.DefaultTimeout;
        int defaultRetries = table.TryGetValue("default_retries", out object? retryValue)
            ? GetNonNegativeInt(retryValue, "settings.default_retries")
            : defaults.DefaultRetries;
        IReadOnlyList<string> plugins = GetStringList(table, "plugins", "settings") ?? defaults.Plugins;
        IReadOnlyList<string> reporters = GetStringList(table, "reporters", "settings") ?? defaults.Reporters;
        if (reporters.Any(string.IsNullOrWhiteSpace))
            throw new ConfigurationException("settings.reporters must not contain an empty name.");
        if (reporters.Distinct(StringComparer.OrdinalIgnoreCase).Count() != reporters.Count)
            throw new ConfigurationException("settings.reporters must not contain duplicate names.");
        if (plugins.Any(string.IsNullOrWhiteSpace))
            throw new ConfigurationException("settings.plugins must not contain an empty path.");

        return new PlanSettings
        {
            ArtifactsDirectory = artifacts,
            FailFast = failFast,
            DefaultTimeout = defaultTimeout,
            DefaultRetries = defaultRetries,
            Plugins = plugins,
            Reporters = reporters,
        };
    }

    private static IReadOnlyDictionary<string, object?> ParseVariables(IReadOnlyDictionary<string, object?>? table)
    {
        if (table is null) return new Dictionary<string, object?>(StringComparer.Ordinal);
        string[] reserved = ["configDir", "configPath", "configName", "planName", "runId", "artifactDir", "caseDir", "caseId", "caseTitle", "stageId", "stageTitle", "env", "steps"];
        foreach (string key in table.Keys)
        {
            if (reserved.Contains(key, StringComparer.OrdinalIgnoreCase))
                throw new ConfigurationException($"Variable '{key}' is reserved by AutoTest; choose another name.");
        }
        return new Dictionary<string, object?>(table, StringComparer.Ordinal);
    }

    private static StageDefinition ParseStage(IReadOnlyDictionary<string, object?> table, int index)
    {
        string where = $"stages[{index}]";
        RejectUnknown(table, where, "id", "title", "description", "enabled");
        string id = GetRequiredString(table, "id", where);
        ValidateIdentifier(id, "stage", where);
        string title = GetOptionalString(table, "title", where) ?? id;
        string description = GetOptionalString(table, "description", where) ?? string.Empty;
        bool enabled = GetOptionalBool(table, "enabled", where) ?? true;
        return new StageDefinition(id, title, description, enabled);
    }

    private static TestCaseDefinition ParseCase(IReadOnlyDictionary<string, object?> table, int index, PlanSettings settings)
    {
        string where = $"cases[{index}]";
        RejectUnknown(table, where, "id", "stage", "title", "description", "enabled", "tags", "timeout", "retries", "steps");
        string id = GetRequiredString(table, "id", where);
        ValidateIdentifier(id, "case", where);
        string stageId = GetOptionalString(table, "stage", where) ?? "default";
        ValidateIdentifier(stageId, "stage", where);
        string title = GetOptionalString(table, "title", where) ?? id;
        string description = GetOptionalString(table, "description", where) ?? string.Empty;
        bool enabled = GetOptionalBool(table, "enabled", where) ?? true;
        IReadOnlyList<string> tags = GetStringList(table, "tags", where) ?? [];
        if (tags.Any(string.IsNullOrWhiteSpace))
            throw new ConfigurationException($"{where}: tags must not contain an empty value.");
        TimeSpan timeout = table.TryGetValue("timeout", out object? timeoutValue)
            ? ParseDuration(timeoutValue, $"{where}.timeout", allowZero: false)
            : settings.DefaultTimeout;
        int retries = table.TryGetValue("retries", out object? retryValue)
            ? GetNonNegativeInt(retryValue, $"{where}.retries")
            : settings.DefaultRetries;

        if (!table.TryGetValue("steps", out object? rawSteps) || rawSteps is null)
            throw new ConfigurationException($"Case '{id}' has no steps. Declare at least one [[cases.steps]] table.");
        var steps = new List<StepDefinition>();
        var stepIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int stepIndex = 0;
        foreach (var (stepTable, _) in EnumerateTableArray(rawSteps, $"{where}.steps", $"Case '{id}' must declare steps with [[cases.steps]]."))
        {
            StepDefinition step = ParseStep(stepTable, id, stepIndex);
            stepIndex++;
            if (!stepIds.Add(step.Id))
                throw new ConfigurationException($"Case '{id}' declares step id '{step.Id}' more than once.");
            steps.Add(step);
        }

        if (steps.Count == 0)
            throw new ConfigurationException($"Case '{id}' has no steps. Declare at least one [[cases.steps]] table.");

        return new TestCaseDefinition(id, stageId, title, description, enabled, tags, timeout, retries, steps);
    }

    private static StepDefinition ParseStep(IReadOnlyDictionary<string, object?> table, string caseId, int index)
    {
        string where = $"case '{caseId}' step[{index}]";
        string id = GetOptionalString(table, "id", where) ?? $"step-{index + 1}";
        ValidateIdentifier(id, "step", where);
        string kind = GetRequiredString(table, "uses", where);
        if (!Regex.IsMatch(kind, "^[A-Za-z0-9][A-Za-z0-9_-]*$", RegexOptions.CultureInvariant))
            throw new ConfigurationException($"{where}: uses='{kind}' is not a valid handler kind.");
        string name = GetOptionalString(table, "name", where) ?? id;
        TimeSpan? timeout = table.TryGetValue("timeout", out object? timeoutValue)
            ? ParseDuration(timeoutValue, $"{where}.timeout", allowZero: false)
            : null;
        int? retries = table.TryGetValue("retries", out object? retryValue)
            ? GetNonNegativeInt(retryValue, $"{where}.retries")
            : null;
        bool continueOnError = GetOptionalBool(table, "continue_on_error", where) ?? false;

        string[] reserved = ["id", "name", "uses", "timeout", "retries", "continue_on_error"];
        var options = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var pair in table)
        {
            if (!reserved.Contains(pair.Key, StringComparer.Ordinal)) options[pair.Key] = pair.Value;
        }
        return new StepDefinition(id, name, kind, timeout, retries, continueOnError, options);
    }

    private static void ValidateIdentifier(string value, string kind, string where)
    {
        if (!IdentifierPattern.IsMatch(value))
            throw new ConfigurationException($"{where}: {kind} id '{value}' must match [A-Za-z0-9][A-Za-z0-9_.-]*.");
        // Case ids become directory names and step ids become artifact file names. Windows silently strips
        // trailing dots and treats names such as NUL or COM1 (also with an extension) as devices.
        if (value.EndsWith('.'))
            throw new ConfigurationException($"{where}: {kind} id '{value}' must not end with '.'; Windows strips trailing dots from directory and file names.");
        string stem = value.Split('.')[0];
        if (ReservedDeviceNames.Contains(stem))
            throw new ConfigurationException($"{where}: {kind} id '{value}' uses the reserved Windows device name '{stem}'; choose another id.");
    }

    private static IEnumerable<(IReadOnlyDictionary<string, object?> Table, int Index)> EnumerateTableArray(object? value, string where, string hint)
    {
        if (value is not List<object?> list)
            throw new ConfigurationException($"{where} must be an array of tables. {hint}");
        for (int index = 0; index < list.Count; index++)
        {
            if (list[index] is not Dictionary<string, object?> table)
                throw new ConfigurationException($"{where}[{index}] must be a table. {hint}");
            yield return (table, index);
        }
    }

    private static IReadOnlyDictionary<string, object?>? GetOptionalTable(IReadOnlyDictionary<string, object?> table, string key, string where)
    {
        if (!table.TryGetValue(key, out object? value) || value is null) return null;
        if (value is Dictionary<string, object?> child) return child;
        throw new ConfigurationException($"{where}.{key} must be a table.");
    }

    private static string GetRequiredString(IReadOnlyDictionary<string, object?> table, string key, string where)
        => GetOptionalString(table, key, where) is { Length: > 0 } value
            ? value
            : throw new ConfigurationException($"{where}.{key} is required and must be a non-empty string.");

    private static string? GetOptionalString(IReadOnlyDictionary<string, object?> table, string key, string where)
    {
        if (!table.TryGetValue(key, out object? value)) return null;
        if (value is string text) return text;
        throw new ConfigurationException($"{where}.{key} must be a string (got {Describe(value)}).");
    }

    private static bool? GetOptionalBool(IReadOnlyDictionary<string, object?> table, string key, string where)
    {
        if (!table.TryGetValue(key, out object? value)) return null;
        if (value is bool boolean) return boolean;
        throw new ConfigurationException($"{where}.{key} must be true or false (got {Describe(value)}).");
    }

    private static IReadOnlyList<string>? GetStringList(IReadOnlyDictionary<string, object?> table, string key, string where)
    {
        if (!table.TryGetValue(key, out object? value)) return null;
        if (value is not List<object?> list)
            throw new ConfigurationException($"{where}.{key} must be an array of strings (got {Describe(value)}).");
        var result = new List<string>(list.Count);
        for (int index = 0; index < list.Count; index++)
        {
            if (list[index] is string text) result.Add(text);
            else throw new ConfigurationException($"{where}.{key}[{index}] must be a string (got {Describe(list[index])}).");
        }
        return result;
    }

    private static int GetNonNegativeInt(object? value, string where)
    {
        if (value is long integer && integer is >= 0 and <= MaximumRetries) return (int)integer;
        throw new ConfigurationException($"{where} must be a non-negative integer no greater than {MaximumRetries} (got {Describe(value)}).");
    }

    private static TimeSpan ParseDuration(object? value, string where, bool allowZero)
    {
        double seconds;
        if (value is string text)
        {
            string trimmed = text.Trim().ToLowerInvariant();
            if (trimmed.Length == 0) throw InvalidDuration();
            // A bare number in a string means seconds, exactly like a bare numeric TOML value. Letting it
            // reach TimeSpan.TryParse would silently read "30" as 30 days.
            if (double.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out double plainSeconds))
                seconds = plainSeconds;
            else if (TimeSpan.TryParse(trimmed, CultureInfo.InvariantCulture, out TimeSpan parsed))
                return ValidateDuration(parsed, allowZero, where);
            else
            {
                string[] suffixes = ["ms", "s", "m", "h", "d"];
                string? suffix = suffixes.FirstOrDefault(candidate => trimmed.EndsWith(candidate, StringComparison.Ordinal));
                if (suffix is null || !double.TryParse(trimmed[..^suffix.Length], NumberStyles.Float, CultureInfo.InvariantCulture, out double amount))
                    throw InvalidDuration();
                seconds = suffix switch
                {
                    "ms" => amount / 1000.0,
                    "s" => amount,
                    "m" => amount * 60.0,
                    "h" => amount * 3600.0,
                    _ => amount * 86400.0,
                };
            }
        }
        else if (value is long integerSeconds)
        {
            seconds = integerSeconds;
        }
        else if (value is double floatSeconds && double.IsFinite(floatSeconds))
        {
            seconds = floatSeconds;
        }
        else
        {
            throw InvalidDuration();
        }

        if (!double.IsFinite(seconds) || seconds > TimeSpan.MaxValue.TotalSeconds || seconds < TimeSpan.MinValue.TotalSeconds)
            throw InvalidDuration();
        return ValidateDuration(TimeSpan.FromSeconds(seconds), allowZero, where);

        ConfigurationException InvalidDuration()
            => new($"{where} must be a duration such as '30s', '2m', '500ms' or a number of seconds (got {Describe(value)}).");
    }

    private static TimeSpan ValidateDuration(TimeSpan value, bool allowZero, string where)
    {
        if (value < TimeSpan.Zero || (!allowZero && value == TimeSpan.Zero))
            throw new ConfigurationException($"{where} must be {(allowZero ? "non-negative" : "positive")} (got {value}).");
        if (value > TimeSpan.FromMilliseconds(uint.MaxValue - 1))
            throw new ConfigurationException($"{where} must not exceed {TimeSpan.FromMilliseconds(uint.MaxValue - 1)} (got {value}).");
        return value;
    }

    private static void RejectUnknown(IReadOnlyDictionary<string, object?> table, string where, params string[] allowed)
    {
        foreach (string key in table.Keys)
        {
            if (!allowed.Contains(key, StringComparer.Ordinal))
                throw new ConfigurationException($"Unknown key '{key}' in {where}. Allowed keys: {string.Join(", ", allowed)}.");
        }
    }

    private static string Describe(object? value) => value switch
    {
        null => "null",
        string text => $"string \"{text}\"",
        bool boolean => boolean ? "true" : "false",
        Dictionary<string, object?> => "table",
        List<object?> => "array",
        _ => $"{value.GetType().Name} {value.ToString()}",
    };
}
