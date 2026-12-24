using System.Globalization;
using System.Text.Json;
using AutoTest.Core.Abstractions;
using AutoTest.Core.Model;
using AutoTest.Core.Runtime;
using AutoTest.Core.Steps;

namespace AutoTest.SampleExtension;

/// <summary>Example third-party handler: asserts a value inside a JSON document.</summary>
public sealed class JsonAssertStepHandler : StepHandlerBase
{
    public override string Kind => "json_assert";

    public override async Task<StepOutcome> ExecuteAsync(StepInvocation invocation, CancellationToken cancellationToken)
    {
        StepOptions options = invocation.Options;
        options.RejectUnknown("path", "property", "equals", "not_equals");
        string path = options.ResolvePath(options.GetString("path"));
        string property = options.GetStringOrNull("property") ?? string.Empty;
        string? expected = options.GetStringOrNull("equals");
        string? forbidden = options.GetStringOrNull("not_equals");
        if (!File.Exists(path))
        {
            return StepOutcome.Failure("JSON file not found.", [new CheckResult("JSON file exists", false, path)]);
        }

        JsonDocument document;
        try
        {
            await using FileStream stream = File.OpenRead(path);
            document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        }
        catch (JsonException exception)
        {
            throw new InvalidOperationException($"'{path}' is not valid JSON: {exception.Message}", exception);
        }

        using (document)
        {
            var data = new Dictionary<string, object?>(StringComparer.Ordinal) { ["path"] = path, ["property"] = property };
            var checks = new List<CheckResult>();
            if (!TryResolve(document.RootElement, property, out JsonElement value))
            {
                checks.Add(new CheckResult($"JSON property '{property}' exists", false, $"Property was not found in {Path.GetFileName(path)}."));
                return StepOutcome.Failure("JSON property not found.", checks, data);
            }

            string text = RenderValue(value);
            data["value"] = text;
            data["type"] = value.ValueKind.ToString().ToLowerInvariant();
            checks.Add(new CheckResult(property.Length == 0 ? "JSON document is valid" : $"JSON property '{property}' exists", true));
            if (expected is not null)
            {
                bool passed = string.Equals(text, expected, StringComparison.Ordinal);
                checks.Add(new CheckResult($"JSON value equals {TextExpectation.Quote(expected)}", passed, passed ? null : $"Value was {TextExpectation.Quote(text)}."));
            }
            if (forbidden is not null)
            {
                bool passed = !string.Equals(text, forbidden, StringComparison.Ordinal);
                checks.Add(new CheckResult($"JSON value differs from {TextExpectation.Quote(forbidden)}", passed, passed ? null : "Value equaled the forbidden value."));
            }
            return checks.Any(check => !check.Passed)
                ? StepOutcome.Failure("JSON assertion failed.", checks, data, string.Join("; ", checks.Where(check => !check.Passed).Select(check => check.Message ?? check.Name)))
                : StepOutcome.Success($"JSON assertion passed: {property}.", checks, data);
        }
    }

    private static bool TryResolve(JsonElement root, string path, out JsonElement value)
    {
        value = root;
        int index = 0;
        while (index < path.Length)
        {
            if (path[index] == '.') { index++; continue; }
            if (path[index] == '[')
            {
                int closing = path.IndexOf(']', index + 1);
                if (closing < 0 || !int.TryParse(path.AsSpan(index + 1, closing - index - 1), NumberStyles.None, CultureInfo.InvariantCulture, out int arrayIndex)
                    || value.ValueKind != JsonValueKind.Array || arrayIndex < 0 || arrayIndex >= value.GetArrayLength())
                {
                    value = default;
                    return false;
                }
                value = value[arrayIndex];
                index = closing + 1;
                continue;
            }

            int end = index;
            while (end < path.Length && path[end] is not ('.' or '[')) end++;
            string property = path[index..end];
            if (value.ValueKind != JsonValueKind.Object || !value.TryGetProperty(property, out value))
            {
                value = default;
                return false;
            }
            index = end;
        }
        return true;
    }

    private static string RenderValue(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => value.GetString() ?? string.Empty,
        JsonValueKind.True => "true",
        JsonValueKind.False => "false",
        JsonValueKind.Null => "null",
        _ => value.GetRawText(),
    };
}
