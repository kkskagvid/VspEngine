using System.Text;
using AutoTest.Core.Abstractions;
using AutoTest.Core.Model;
using AutoTest.Core.Runtime;

namespace AutoTest.Core.Steps;

/// <summary>Reads a text file produced by the tested program and optionally checks its content.</summary>
public sealed class ReadFileStepHandler : StepHandlerBase
{
    public override string Kind => "read_file";

    public override async Task<StepOutcome> ExecuteAsync(StepInvocation invocation, CancellationToken cancellationToken)
    {
        StepOptions options = invocation.Options;
        options.RejectUnknown("path", "required", "content");
        string path = options.ResolvePath(options.GetString("path"));
        bool required = options.GetBool("required", true);
        TextExpectation? expectation = TextExpectation.Parse(options, "content", "content");

        if (!File.Exists(path))
        {
            var missingData = new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["path"] = path, ["exists"] = false, ["content"] = string.Empty, ["size_bytes"] = 0L, ["last_write_utc"] = null,
            };
            if (!required) return StepOutcome.Success("File was absent, which the step allows.", data: missingData);
            return StepOutcome.Failure("File not found.", [new CheckResult("file exists", false, $"File not found: {path}")], missingData);
        }

        string content = await File.ReadAllTextAsync(path, Encoding.UTF8, cancellationToken);
        FileInfo info = new(path);
        var data = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["path"] = path,
            ["exists"] = true,
            ["content"] = content,
            ["size_bytes"] = info.Length,
            ["last_write_utc"] = info.LastWriteTimeUtc.ToString("O", System.Globalization.CultureInfo.InvariantCulture),
        };

        var checks = new List<CheckResult> { new("file exists", true) };
        if (expectation is not null) checks.AddRange(expectation.Evaluate(content));
        return FromChecks($"Read {info.Length} byte(s) from {Path.GetFileName(path)}.", checks, data);
    }
}
