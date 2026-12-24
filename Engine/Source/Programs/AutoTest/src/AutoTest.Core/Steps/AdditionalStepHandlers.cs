using System.Text.RegularExpressions;
using AutoTest.Core.Abstractions;
using AutoTest.Core.Model;
using AutoTest.Core.Runtime;

namespace AutoTest.Core.Steps;

/// <summary>Computes the SHA-256 digest and byte length of a file.</summary>
public sealed class HashFileStepHandler : StepHandlerBase
{
    public override string Kind => "hash_file";

    public override async Task<StepOutcome> ExecuteAsync(StepInvocation invocation, CancellationToken cancellationToken)
    {
        StepOptions options = invocation.Options;
        options.RejectUnknown("path", "equals");
        string path = options.ResolvePath(options.GetString("path"));
        string? expected = options.GetStringOrNull("equals");
        if (!File.Exists(path))
            return StepOutcome.Failure("File not found.", [new CheckResult("file exists", false, path)]);

        await using FileStream stream = File.OpenRead(path);
        using System.Security.Cryptography.SHA256 sha = System.Security.Cryptography.SHA256.Create();
        byte[] bytes = await sha.ComputeHashAsync(stream, cancellationToken).ConfigureAwait(false);
        string hash = Convert.ToHexStringLower(bytes);
        long size = stream.Length;
        var data = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["path"] = path, ["hash"] = hash, ["size_bytes"] = size,
        };
        var checks = new List<CheckResult>();
        if (expected is not null)
        {
            bool passed = string.Equals(hash, expected, StringComparison.OrdinalIgnoreCase);
            checks.Add(new CheckResult($"SHA-256 equals {expected}", passed, passed ? null : $"Actual SHA-256: {hash}."));
        }
        return FromChecks($"SHA-256 {hash} ({size} byte(s)).", checks, data);
    }
}

/// <summary>Polls for a file to appear (optionally to reach a size and stop changing).</summary>
public sealed class WaitForFileStepHandler : StepHandlerBase
{
    public override string Kind => "wait_for_file";

    public override async Task<StepOutcome> ExecuteAsync(StepInvocation invocation, CancellationToken cancellationToken)
    {
        StepOptions options = invocation.Options;
        options.RejectUnknown("path", "minimum_size_bytes", "stable_ms", "poll_interval_ms");
        string path = options.ResolvePath(options.GetString("path"));
        long minimumSize = options.GetLong("minimum_size_bytes", 0);
        int stableMs = options.GetInt("stable_ms", 0);
        int pollMs = options.GetInt("poll_interval_ms", 50);
        if (pollMs < 1) throw new StepOptionException("Option 'poll_interval_ms' must be at least 1.");
        if (stableMs < 0) throw new StepOptionException("Option 'stable_ms' must not be negative.");

        var watch = System.Diagnostics.Stopwatch.StartNew();
        long lastSize = -1;
        DateTime lastWrite = DateTime.MinValue;
        long stableSince = -1;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (File.Exists(path))
            {
                var info = new FileInfo(path);
                long size = info.Length;
                if (size >= minimumSize && size > 0)
                {
                    if (stableMs == 0) return Done(watch);
                    if (size == lastSize && info.LastWriteTimeUtc == lastWrite)
                    {
                        if (stableSince < 0) stableSince = watch.ElapsedMilliseconds;
                        if (watch.ElapsedMilliseconds - stableSince >= stableMs) return Done(watch);
                    }
                    else
                    {
                        lastSize = size;
                        lastWrite = info.LastWriteTimeUtc;
                        stableSince = watch.ElapsedMilliseconds;
                    }
                }
            }
            await Task.Delay(Math.Min(pollMs, 200), cancellationToken).ConfigureAwait(false);

            StepOutcome Done(System.Diagnostics.Stopwatch elapsed)
            {
                var info = new FileInfo(path);
                return StepOutcome.Success($"File appeared: {Path.GetFileName(path)} ({info.Length} byte(s), {elapsed.ElapsedMilliseconds} ms).",
                    data: new Dictionary<string, object?>
                    {
                        ["path"] = path, ["size_bytes"] = info.Length, ["waited_ms"] = elapsed.ElapsedMilliseconds,
                    });
            }
        }
    }
}

/// <summary>Waits for a configured number of milliseconds without starting a process.</summary>
public sealed class SleepStepHandler : StepHandlerBase
{
    public override string Kind => "sleep";

    public override async Task<StepOutcome> ExecuteAsync(StepInvocation invocation, CancellationToken cancellationToken)
    {
        StepOptions options = invocation.Options;
        options.RejectUnknown("milliseconds", "duration");
        int milliseconds;
        if (options.Has("milliseconds"))
        {
            milliseconds = options.GetInt("milliseconds");
        }
        else
        {
            string duration = options.GetString("duration").Trim().ToLowerInvariant();
            double amount;
            if (duration.EndsWith("ms", StringComparison.Ordinal)
                && double.TryParse(duration[..^2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out amount))
                milliseconds = checked((int)Math.Round(amount));
            else if (duration.EndsWith("s", StringComparison.Ordinal)
                && double.TryParse(duration[..^1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out amount))
                milliseconds = checked((int)Math.Round(amount * 1000));
            else
                throw new StepOptionException("Option 'duration' must look like '550ms' or '1.5s' (or use 'milliseconds').");
        }

        if (milliseconds < 0) throw new StepOptionException("A sleep duration must not be negative.");
        await Task.Delay(milliseconds, cancellationToken).ConfigureAwait(false);
        return StepOutcome.Success($"Slept {milliseconds} ms.", data: new Dictionary<string, object?> { ["milliseconds"] = milliseconds });
    }
}

/// <summary>Compares a number rendered from a template with numeric thresholds.</summary>
public sealed class AssertNumberStepHandler : StepHandlerBase
{
    private static readonly string[] Operations = ["equals", "not_equals", "greater_than", "greater_or_equal", "less_than", "less_or_equal"];

    public override string Kind => "assert_number";

    public override Task<StepOutcome> ExecuteAsync(StepInvocation invocation, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        StepOptions options = invocation.Options;
        options.RejectUnknown("actual", "label", "tolerance", "equals", "not_equals", "greater_than", "greater_or_equal", "less_than", "less_or_equal");
        string actualText = options.GetString("actual").Trim();
        string label = options.GetStringOrNull("label") ?? "actual";
        if (!double.TryParse(actualText, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double actual)
            || double.IsNaN(actual) || double.IsInfinity(actual))
            throw new StepOptionException($"Option 'actual' is not a finite number: '{actualText}'.");
        double tolerance = options.GetDouble("tolerance", 0.0);
        if (tolerance < 0) throw new StepOptionException("Option 'tolerance' must not be negative.");

        var checks = new List<CheckResult>();
        bool sawExpectation = false;
        foreach (string operation in Operations)
        {
            if (!options.Has(operation)) continue;
            sawExpectation = true;
            double expected = options.GetDouble(operation);
            string name;
            bool passed;
            switch (operation)
            {
                case "equals": name = $"{label} equals {expected}"; passed = Math.Abs(actual - expected) <= tolerance; break;
                case "not_equals": name = $"{label} does not equal {expected}"; passed = Math.Abs(actual - expected) > tolerance; break;
                case "greater_than": name = $"{label} > {expected}"; passed = actual > expected; break;
                case "greater_or_equal": name = $"{label} >= {expected}"; passed = actual >= expected; break;
                case "less_than": name = $"{label} < {expected}"; passed = actual < expected; break;
                default: name = $"{label} <= {expected}"; passed = actual <= expected; break;
            }
            checks.Add(new CheckResult(name, passed, passed ? null : $"Actual value was {actual}."));
        }
        if (!sawExpectation)
            throw new StepOptionException($"Option 'assert_number' needs one of: {string.Join(", ", Operations)}.");

        return Task.FromResult(FromChecks($"{label} = {actual}: {checks.Count} comparison(s) passed.", checks,
            new Dictionary<string, object?> { ["actual"] = actual, ["actual_text"] = actualText }));
    }
}

/// <summary>
/// Checks that a log line matching a summary regex belongs to a report block that also contains its marker.
/// The block is the summary line and every whitespace-indented, non-blank line above it, plus the report's
/// first (prefixed) line.
/// </summary>
public sealed class LogBlockAssertStepHandler : StepHandlerBase
{
    public override string Kind => "log_block_assert";

    public override Task<StepOutcome> ExecuteAsync(StepInvocation invocation, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        StepOptions options = invocation.Options;
        options.RejectUnknown("path", "markers", "summaries", "labels");
        string path = options.ResolvePath(options.GetString("path"));
        IReadOnlyList<string> markers = options.GetStringList("markers", required: true);
        IReadOnlyList<string> summaries = options.GetStringList("summaries", required: true);
        IReadOnlyList<string> labels = options.Has("labels") ? options.GetStringList("labels") : [];
        if (markers.Count != summaries.Count)
            throw new StepOptionException("Options 'markers' and 'summaries' must have the same length.");
        if (labels.Count != 0 && labels.Count != markers.Count)
            throw new StepOptionException("Option 'labels' must be omitted or have the same length as 'markers'.");
        if (!File.Exists(path))
            return Task.FromResult(StepOutcome.Failure("Log file not found.", [new CheckResult("log file exists", false, path)]));

        string[] lines = File.ReadAllLines(path);
        var checks = new List<CheckResult>();
        for (int index = 0; index < markers.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string label = labels.Count > 0 ? labels[index] : $"report block {index + 1}";
            var summaryRegex = new Regex(summaries[index], RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2));
            var markerRegex = new Regex(markers[index], RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2));
            bool found = false;
            for (int summaryIndex = 0; summaryIndex < lines.Length && !found; summaryIndex++)
            {
                if (!summaryRegex.IsMatch(lines[summaryIndex])) continue;
                int blockStart = summaryIndex;
                while (blockStart > 0 && Regex.IsMatch(lines[blockStart - 1], @"^\s+\S")) --blockStart;
                if (blockStart > 0) --blockStart;
                for (int blockIndex = blockStart; blockIndex <= summaryIndex; blockIndex++)
                {
                    if (markerRegex.IsMatch(lines[blockIndex])) { found = true; break; }
                }
            }
            checks.Add(new CheckResult(label, found,
                found ? null : $"No report block with marker /{markers[index]}/ ending at summary /{summaries[index]}/."));
        }
        return Task.FromResult(FromChecks($"{checks.Count} log report block(s) matched.", checks,
            new Dictionary<string, object?> { ["path"] = path, ["checked"] = checks.Count }));
    }
}
