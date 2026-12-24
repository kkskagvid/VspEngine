using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using AutoTest.Core.Abstractions;
using AutoTest.Core.Model;
using AutoTest.Core.Runtime;

namespace AutoTest.Core.Steps;

/// <summary>Starts a long-running external program and leaves it running for later steps to drive.</summary>
public sealed class StartProcessStepHandler : StepHandlerBase
{
    public override string Kind => "start_process";

    public override Task<StepOutcome> ExecuteAsync(StepInvocation invocation, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        StepOptions options = invocation.Options;
        options.RejectUnknown("session", "command", "args", "working_directory", "env");
        string id = options.GetStringOrNull("session") ?? "default";
        if (invocation.Context.BackgroundProcesses.Any(item => string.Equals(item.Id, id, StringComparison.OrdinalIgnoreCase)))
            throw new StepOptionException($"A background process named '{id}' is already running in this attempt.");
        string command = options.GetString("command");
        IReadOnlyList<string> arguments = options.GetStringList("args");
        string workingDirectory = options.GetStringOrNull("working_directory") is { } configured
            ? options.ResolvePath(configured)
            : invocation.Context.Plan.ConfigDirectory;
        IReadOnlyDictionary<string, string> environment = options.GetStringMap("env");

        var startInfo = new ProcessStartInfo
        {
            FileName = ResolveExecutable(command, workingDirectory),
            WorkingDirectory = workingDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (string argument in arguments) startInfo.ArgumentList.Add(argument);
        foreach (var pair in environment) startInfo.Environment[pair.Key] = pair.Value;

        Process started;
        try
        {
            started = Process.Start(startInfo) ?? throw new InvalidOperationException("Process.Start returned no process.");
        }
        catch (Exception exception) when (exception is Win32Exception or InvalidOperationException or IOException)
        {
            throw new InvalidOperationException($"Could not start '{command}' in '{workingDirectory}': {exception.Message}", exception);
        }
        var session = new BackgroundProcess(id, started, started.StandardOutput.ReadToEndAsync(), started.StandardError.ReadToEndAsync());
        invocation.Context.AddBackgroundProcess(session);
        return Task.FromResult(StepOutcome.Success($"Started background process '{id}' (pid {started.Id}).",
            data: new Dictionary<string, object?> { ["id"] = id, ["pid"] = started.Id }));
    }

    internal static string ResolveExecutable(string command, string workingDirectory)
    {
        string expanded = Environment.ExpandEnvironmentVariables(command);
        if (Path.IsPathRooted(expanded)) return Path.GetFullPath(expanded);
        if (expanded.Contains(Path.DirectorySeparatorChar) || expanded.Contains(Path.AltDirectorySeparatorChar))
            return Path.GetFullPath(Path.Combine(workingDirectory, expanded));
        string localCandidate = Path.Combine(workingDirectory, expanded);
        if (File.Exists(localCandidate)) return Path.GetFullPath(localCandidate);
        if (OperatingSystem.IsWindows() && Path.GetExtension(expanded).Length == 0 && File.Exists(localCandidate + ".exe"))
            return Path.GetFullPath(localCandidate + ".exe");
        return expanded;
    }
}

/// <summary>Waits for a process started by <c>start_process</c>, then checks its exit code and output.</summary>
public sealed class WaitProcessStepHandler : StepHandlerBase
{
    public override string Kind => "wait_process";

    public override async Task<StepOutcome> ExecuteAsync(StepInvocation invocation, CancellationToken cancellationToken)
    {
        StepOptions options = invocation.Options;
        options.RejectUnknown("session", "expected_exit_codes", "stdout", "stderr");
        string id = options.GetStringOrNull("session") ?? "default";
        BackgroundProcess session = invocation.Context.BackgroundProcesses.FirstOrDefault(item => string.Equals(item.Id, id, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException($"Background process '{id}' was not started in this attempt.");
        IReadOnlyList<int> expectedExitCodes = options.GetIntList("expected_exit_codes", [0]);
        if (expectedExitCodes.Count == 0) throw new StepOptionException("Option 'expected_exit_codes' must contain at least one integer.");
        TextExpectation? stdoutExpectation = TextExpectation.Parse(options, "stdout", "stdout");
        TextExpectation? stderrExpectation = TextExpectation.Parse(options, "stderr", "stderr");

        var stopwatch = Stopwatch.StartNew();
        string stdout;
        string stderr;
        try
        {
            await session.Process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            stdout = await session.StdoutTask.WaitAsync(cancellationToken).ConfigureAwait(false);
            stderr = await session.StderrTask.WaitAsync(cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
        }
        catch (OperationCanceledException)
        {
            session.KillIfRunning();
            throw;
        }
        stopwatch.Stop();
        session.Completed = true;
        int exitCode = session.Process.ExitCode;
        string stdoutPath = WriteArtifact(invocation, $"{invocation.StepId}.stdout.log", stdout);
        string stderrPath = WriteArtifact(invocation, $"{invocation.StepId}.stderr.log", stderr);
        var data = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["id"] = id, ["exit_code"] = exitCode, ["stdout"] = stdout, ["stderr"] = stderr,
            ["duration_ms"] = stopwatch.ElapsedMilliseconds, ["stdout_file"] = stdoutPath, ["stderr_file"] = stderrPath,
        };
        var checks = new List<CheckResult>
        {
            new($"exit code is one of [{string.Join(", ", expectedExitCodes)}]", expectedExitCodes.Contains(exitCode),
                expectedExitCodes.Contains(exitCode) ? null : $"Process exited with code {exitCode}."),
        };
        if (stdoutExpectation is not null) checks.AddRange(stdoutExpectation.Evaluate(stdout));
        if (stderrExpectation is not null) checks.AddRange(stderrExpectation.Evaluate(stderr));
        return FromChecks($"Process '{id}' exited with code {exitCode}.", checks, data);
    }
}

/// <summary>Terminates a still-running process started by <c>start_process</c> (a cleanup/no-op step otherwise).</summary>
public sealed class StopProcessStepHandler : StepHandlerBase
{
    public override string Kind => "stop_process";

    public override async Task<StepOutcome> ExecuteAsync(StepInvocation invocation, CancellationToken cancellationToken)
    {
        StepOptions options = invocation.Options;
        options.RejectUnknown("session");
        string id = options.GetStringOrNull("session") ?? "default";
        BackgroundProcess? session = invocation.Context.BackgroundProcesses
            .FirstOrDefault(item => string.Equals(item.Id, id, StringComparison.OrdinalIgnoreCase));
        if (session is null)
            return StepOutcome.Success($"Background process '{id}' was not started (nothing to stop).");
        if (!session.Process.HasExited)
        {
            session.KillIfRunning();
            try
            {
                await session.Process.WaitForExitAsync(cancellationToken).WaitAsync(TimeSpan.FromSeconds(5), cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is TimeoutException or InvalidOperationException or Win32Exception or NotSupportedException)
            {
            }
        }
        return StepOutcome.Success($"Background process '{id}' is stopped.", data: new Dictionary<string, object?> { ["id"] = id });
    }
}
