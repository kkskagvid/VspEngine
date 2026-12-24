using System.Text.RegularExpressions;
using AutoTest.Core.Abstractions;
using AutoTest.Core.Model;

namespace AutoTest.Core.Runtime;

/// <summary>
/// Reusable declarative checks over text. Used for process stdout/stderr, file content and
/// extension handlers, so every consumer gets identical semantics and failure descriptions.
/// </summary>
public sealed class TextExpectation
{
    private static readonly TimeSpan RegexTimeout = TimeSpan.FromSeconds(2);
    private readonly string _subject;
    private IReadOnlyList<string> _contains = [];
    private IReadOnlyList<string> _notContains = [];
    private IReadOnlyList<Regex> _matches = [];
    private IReadOnlyList<Regex> _notMatches = [];
    private string? _equals;
    private string? _notEquals;

    private TextExpectation(string subject) => _subject = subject;

    /// <summary>Reads an inline table such as <c>stdout = { contains = ["done"], matches = ["frame [0-9]+"] }</c>.</summary>
    public static TextExpectation? Parse(StepOptions parent, string key, string subject)
    {
        IReadOnlyDictionary<string, object?>? table = parent.GetTable(key);
        if (table is null) return null;
        StepOptions options = parent.For(table);
        options.RejectUnknown("contains", "not_contains", "matches", "not_matches", "equals", "not_equals");

        List<Regex> matches = Compile(options.GetStringList("matches"), $"{key}.matches");
        List<Regex> notMatches = Compile(options.GetStringList("not_matches"), $"{key}.not_matches");
        var expectation = new TextExpectation(subject)
        {
            _contains = options.GetStringList("contains"),
            _notContains = options.GetStringList("not_contains"),
            _matches = matches,
            _notMatches = notMatches,
            _equals = options.GetStringOrNull("equals"),
            _notEquals = options.GetStringOrNull("not_equals"),
        };
        if (!expectation.HasCriteria)
            throw new StepOptionException($"Option '{key}' declares no checks; add contains, not_contains, matches, not_matches, equals or not_equals.");
        return expectation;
    }

    public bool HasCriteria => _contains.Count > 0 || _notContains.Count > 0 || _matches.Count > 0
        || _notMatches.Count > 0 || _equals is not null || _notEquals is not null;

    private static List<Regex> Compile(IReadOnlyList<string> patterns, string where)
    {
        var compiled = new List<Regex>(patterns.Count);
        foreach (string pattern in patterns)
        {
            try
            {
                compiled.Add(new Regex(pattern, RegexOptions.CultureInvariant, RegexTimeout));
            }
            catch (ArgumentException exception)
            {
                throw new StepOptionException($"{where} contains an invalid regular expression '{pattern}': {exception.Message}", exception);
            }
        }
        return compiled;
    }

    /// <summary>Returns one <see cref="CheckResult"/> per expectation and never short-circuits.</summary>
    public IReadOnlyList<CheckResult> Evaluate(string text)
    {
        var checks = new List<CheckResult>();
        foreach (string expected in _contains)
        {
            bool passed = text.Contains(expected, StringComparison.Ordinal);
            checks.Add(new CheckResult($"{_subject} contains {Quote(expected)}", passed, passed ? null : "Expected substring was not found."));
        }
        foreach (string expected in _notContains)
        {
            bool passed = !text.Contains(expected, StringComparison.Ordinal);
            checks.Add(new CheckResult($"{_subject} does not contain {Quote(expected)}", passed, passed ? null : "Forbidden substring was found."));
        }
        foreach (Regex regex in _matches)
        {
            bool passed = regex.IsMatch(text);
            checks.Add(new CheckResult($"{_subject} matches /{regex}/", passed, passed ? null : "Regular expression did not match."));
        }
        foreach (Regex regex in _notMatches)
        {
            bool passed = !regex.IsMatch(text);
            checks.Add(new CheckResult($"{_subject} does not match /{regex}/", passed, passed ? null : "Forbidden regular expression matched."));
        }
        if (_equals is not null)
        {
            bool passed = string.Equals(text, _equals, StringComparison.Ordinal);
            checks.Add(new CheckResult($"{_subject} equals the expected text", passed, passed ? null : $"Expected {_equals.Length} character(s), got {text.Length}."));
        }
        if (_notEquals is not null)
        {
            bool passed = !string.Equals(text, _notEquals, StringComparison.Ordinal);
            checks.Add(new CheckResult($"{_subject} differs from the forbidden text", passed, passed ? null : "Text was equal to the forbidden value."));
        }
        return checks;
    }

    public static string Quote(string value)
    {
        string abbreviated = value.Length <= 80 ? value : value[..77] + "...";
        return "\"" + abbreviated.Replace("\r", "\\r", StringComparison.Ordinal).Replace("\n", "\\n", StringComparison.Ordinal) + "\"";
    }
}
