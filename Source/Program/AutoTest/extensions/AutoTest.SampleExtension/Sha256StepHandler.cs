using System.Security.Cryptography;
using AutoTest.Core.Abstractions;
using AutoTest.Core.Model;
using AutoTest.Core.Runtime;
using AutoTest.Core.Steps;

namespace AutoTest.SampleExtension;

/// <summary>Example handler that hashes a file and optionally compares it with an expected digest.</summary>
public sealed class Sha256StepHandler : StepHandlerBase
{
    public override string Kind => "sha256";

    public override async Task<StepOutcome> ExecuteAsync(StepInvocation invocation, CancellationToken cancellationToken)
    {
        StepOptions options = invocation.Options;
        options.RejectUnknown("path", "equals");
        string path = options.ResolvePath(options.GetString("path"));
        string? expected = options.GetStringOrNull("equals");
        if (!File.Exists(path))
            return StepOutcome.Failure("File not found.", [new CheckResult("file exists", false, path)]);

        await using FileStream stream = File.OpenRead(path);
        using SHA256 sha256 = SHA256.Create();
        byte[] bytes = await sha256.ComputeHashAsync(stream, cancellationToken);
        string hash = Convert.ToHexStringLower(bytes);
        var data = new Dictionary<string, object?>(StringComparer.Ordinal) { ["path"] = path, ["hash"] = hash, ["size_bytes"] = stream.Length };
        var checks = new List<CheckResult>();
        if (expected is not null)
        {
            bool passed = string.Equals(hash, expected, StringComparison.OrdinalIgnoreCase);
            checks.Add(new CheckResult($"SHA-256 equals {expected}", passed, passed ? null : $"Actual SHA-256: {hash}."));
        }
        return checks.Any(check => !check.Passed)
            ? StepOutcome.Failure("SHA-256 did not match.", checks, data, $"Actual SHA-256: {hash}.")
            : StepOutcome.Success($"SHA-256 {hash}", checks, data);
    }
}
