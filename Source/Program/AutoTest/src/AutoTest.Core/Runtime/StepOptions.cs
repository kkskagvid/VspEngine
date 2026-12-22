using System.Globalization;
using AutoTest.Core.Abstractions;
using AutoTest.Core.Model;

namespace AutoTest.Core.Runtime;

/// <summary>The options of one step, with string values rendered through the current context.</summary>
public sealed class StepOptions
{
    private readonly IReadOnlyDictionary<string, object?> _raw;
    private readonly TestExecutionContext _context;

    public StepOptions(IReadOnlyDictionary<string, object?> raw, TestExecutionContext context)
    {
        _raw = raw;
        _context = context;
    }

    public IReadOnlyCollection<string> Keys => _raw.Keys.ToArray();

    public bool Has(string key) => _raw.ContainsKey(key);

    /// <summary>Returns a view over a nested table using the same context and renderer.</summary>
    public StepOptions For(IReadOnlyDictionary<string, object?> table) => new(table, _context);

    public void RejectUnknown(params string[] allowed)
    {
        foreach (string key in _raw.Keys)
        {
            if (!allowed.Contains(key, StringComparer.Ordinal))
                throw new StepOptionException($"Unknown option '{key}'. Allowed options: {string.Join(", ", allowed)}.");
        }
    }

    public string GetString(string key, bool required = true)
    {
        string? value = GetStringOrNull(key, required);
        return value ?? string.Empty;
    }

    public string? GetStringOrNull(string key, bool required = false)
    {
        if (!_raw.TryGetValue(key, out object? raw))
        {
            if (required) throw new StepOptionException($"Option '{key}' is required.");
            return null;
        }
        if (raw is not string text)
            throw new StepOptionException($"Option '{key}' must be a string (got {Describe(raw)}).");
        return _context.Render(text);
    }

    public bool GetBool(string key, bool defaultValue = false)
    {
        if (!_raw.TryGetValue(key, out object? raw)) return defaultValue;
        if (raw is bool boolean) return boolean;
        throw new StepOptionException($"Option '{key}' must be true or false (got {Describe(raw)}).");
    }

    public int GetInt(string key, int? defaultValue = null)
    {
        if (!_raw.TryGetValue(key, out object? raw))
        {
            if (defaultValue is int fallback) return fallback;
            throw new StepOptionException($"Option '{key}' is required.");
        }
        return ConvertInt(raw, key);
    }

    public double GetDouble(string key, double? defaultValue = null)
    {
        if (!_raw.TryGetValue(key, out object? raw))
        {
            if (defaultValue is double fallback) return fallback;
            throw new StepOptionException($"Option '{key}' is required.");
        }
        return ConvertDouble(raw, key);
    }

    public long GetLong(string key, long defaultValue = 0)
    {
        if (!_raw.TryGetValue(key, out object? raw)) return defaultValue;
        if (raw is long integer) return integer;
        if (raw is int intValue) return intValue;
        throw new StepOptionException($"Option '{key}' must be an integer (got {Describe(raw)}).");
    }

    public IReadOnlyList<string> GetStringList(string key, bool required = false)
    {
        if (!_raw.TryGetValue(key, out object? raw))
        {
            if (required) throw new StepOptionException($"Option '{key}' is required.");
            return [];
        }
        if (raw is string single) return [_context.Render(single)];
        if (raw is not List<object?> list)
            throw new StepOptionException($"Option '{key}' must be a string or an array of strings (got {Describe(raw)}).");
        var result = new List<string>(list.Count);
        for (int index = 0; index < list.Count; index++)
        {
            if (list[index] is not string text)
                throw new StepOptionException($"Option '{key}[{index}]' must be a string (got {Describe(list[index])}).");
            result.Add(_context.Render(text));
        }
        return result;
    }

    public IReadOnlyList<int> GetIntList(string key, IReadOnlyList<int>? defaultValue = null)
    {
        if (!_raw.TryGetValue(key, out object? raw))
        {
            if (defaultValue is not null) return defaultValue;
            throw new StepOptionException($"Option '{key}' is required.");
        }
        if (raw is long or int) return [ConvertInt(raw, key)];
        if (raw is not List<object?> list)
            throw new StepOptionException($"Option '{key}' must be an integer or an array of integers (got {Describe(raw)}).");
        var result = new List<int>(list.Count);
        for (int index = 0; index < list.Count; index++)
            result.Add(ConvertInt(list[index], $"{key}[{index}]"));
        return result;
    }

    public IReadOnlyDictionary<string, object?>? GetTable(string key, bool required = false)
    {
        if (!_raw.TryGetValue(key, out object? raw))
        {
            if (required) throw new StepOptionException($"Option '{key}' is required.");
            return null;
        }
        if (raw is IReadOnlyDictionary<string, object?> table) return table;
        throw new StepOptionException($"Option '{key}' must be a table (got {Describe(raw)}).");
    }

    public IReadOnlyDictionary<string, string> GetStringMap(string key, bool required = false)
    {
        IReadOnlyDictionary<string, object?>? table = GetTable(key, required);
        if (table is null) return new Dictionary<string, string>(StringComparer.Ordinal);
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var pair in table)
        {
            if (pair.Value is not string value)
                throw new StepOptionException($"Option '{key}.{pair.Key}' must be a string (got {Describe(pair.Value)}).");
            result[pair.Key] = _context.Render(value);
        }
        return result;
    }

    public string ResolvePath(string path) => _context.ResolvePath(path);

    private static double ConvertDouble(object? value, string where) => value switch
    {
        long integer => integer,
        int integer => integer,
        double number when double.IsFinite(number) => number,
        float number when float.IsFinite(number) => number,
        _ => throw new StepOptionException($"Option '{where}' must be a number (got {Describe(value)})."),
    };

    private static int ConvertInt(object? value, string where) => value switch
    {
        long integer when integer is >= int.MinValue and <= int.MaxValue => (int)integer,
        int integer => integer,
        _ => throw new StepOptionException($"Option '{where}' must be a 32-bit integer (got {Describe(value)})."),
    };

    private static string Describe(object? value) => value switch
    {
        null => "null",
        string text => $"string \"{text}\"",
        bool boolean => boolean ? "true" : "false",
        IReadOnlyDictionary<string, object?> => "table",
        List<object?> => "array",
        _ => $"{value.GetType().Name} {Convert.ToString(value, CultureInfo.InvariantCulture)}",
    };
}
