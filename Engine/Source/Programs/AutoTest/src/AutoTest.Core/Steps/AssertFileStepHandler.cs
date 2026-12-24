using AutoTest.Core.Abstractions;
using AutoTest.Core.Model;
using AutoTest.Core.Runtime;

namespace AutoTest.Core.Steps;

/// <summary>Asserts one or more files exist (and optionally that they are at least a given size).</summary>
public sealed class AssertFileStepHandler : StepHandlerBase
{
    public override string Kind => "assert_file";

    public override Task<StepOutcome> ExecuteAsync(StepInvocation invocation, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        StepOptions options = invocation.Options;
        options.RejectUnknown("path", "paths", "min_size_bytes");
        var paths = new List<string>();
        string? single = options.GetStringOrNull("path");
        if (single is not null) paths.Add(options.ResolvePath(single));
        foreach (string path in options.GetStringList("paths")) paths.Add(options.ResolvePath(path));
        if (paths.Count == 0) throw new StepOptionException("Option 'path' or 'paths' is required.");
        long minimumSize = options.GetLong("min_size_bytes", 0);
        if (minimumSize < 0) throw new StepOptionException("Option 'min_size_bytes' must not be negative.");

        var checks = new List<CheckResult>();
        foreach (string path in paths)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!File.Exists(path))
            {
                checks.Add(new CheckResult("file exists: " + Path.GetFileName(path), false, path));
                continue;
            }
            long size = new FileInfo(path).Length;
            if (minimumSize > 0)
                checks.Add(new CheckResult($"file is at least {minimumSize} byte(s): {Path.GetFileName(path)}", size >= minimumSize,
                    size >= minimumSize ? null : $"{path} is {size} byte(s)."));
            else
                checks.Add(new CheckResult("file exists: " + Path.GetFileName(path), true));
        }
        return Task.FromResult(FromChecks($"{paths.Count} file check(s) passed.", checks,
            new Dictionary<string, object?> { ["count"] = paths.Count }));
    }
}
