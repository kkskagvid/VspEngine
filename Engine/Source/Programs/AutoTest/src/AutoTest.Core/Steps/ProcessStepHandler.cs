using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using AutoTest.Core.Abstractions;
using AutoTest.Core.Model;
using AutoTest.Core.Runtime;

namespace AutoTest.Core.Steps;

/// <summary>
/// Runs an external executable, captures its stdout/stderr and treats that process as a black box.
/// Nothing in the tested project is loaded into the runner process.
/// </summary>
public sealed class ProcessStepHandler : StepHandlerBase
{
    static ProcessStepHandler()
    {
        // Legacy Windows tools often write in the console code page (for example GBK/936), not UTF-8.
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    public override string Kind => "process";

    public override async Task<StepOutcome> ExecuteAsync(StepInvocation invocation, CancellationToken cancellationToken)
    {
        StepOptions options = invocation.Options;
        options.RejectUnknown("command", "args", "working_directory", "env", "stdin", "expected_exit_codes", "stdout", "stderr", "encoding");

        string command = options.GetString("command");
        IReadOnlyList<string> arguments = options.GetStringList("args");
        string workingDirectory = options.GetStringOrNull("working_directory") is { } configuredDirectory
            ? options.ResolvePath(configuredDirectory)
            : invocation.Context.Plan.ConfigDirectory;
        IReadOnlyDictionary<string, string> environment = options.GetStringMap("env");
        IReadOnlyList<int> expectedExitCodes = options.GetIntList("expected_exit_codes", [0]);
        if (expectedExitCodes.Count == 0)
            throw new StepOptionException("Option 'expected_exit_codes' must contain at least one integer.");
        string? stdin = options.GetStringOrNull("stdin");
        Encoding encoding = ResolveEncoding(options.GetStringOrNull("encoding"));
        TextExpectation? stdoutExpectation = TextExpectation.Parse(options, "stdout", "stdout");
        TextExpectation? stderrExpectation = TextExpectation.Parse(options, "stderr", "stderr");

        string executable = ResolveExecutable(command, workingDirectory);
        var startInfo = new ProcessStartInfo
        {
            FileName = executable,
            WorkingDirectory = workingDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = encoding,
            StandardOutputEncoding = encoding,
            StandardErrorEncoding = encoding,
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
        using Process process = started;
        // Bind the child (and every descendant it starts later) to a Windows Job Object. The direct child
        // may exit while a grandchild still holds stdout open; a step/case timeout must still terminate it.
        using WindowsProcessJob? job = WindowsProcessJob.TryAssign(process);

        var stopwatch = Stopwatch.StartNew();
        Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
        Task<string> stderrTask = process.StandardError.ReadToEndAsync(cancellationToken);
        string stdout;
        string stderr;
        try
        {
            try
            {
                if (stdin is not null)
                    await process.StandardInput.WriteAsync(stdin.AsMemory(), cancellationToken).ConfigureAwait(false);
                process.StandardInput.Close();
            }
            catch (IOException)
            {
                // The process may exit before consuming stdin. Its exit code and output still decide the result.
            }

            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            // A child can exit while a grandchild still holds the stdout/stderr pipe open. Waiting for the
            // readers (and the token) here keeps step and case timeouts authoritative in that case.
            stdout = await stdoutTask.WaitAsync(cancellationToken).ConfigureAwait(false);
            stderr = await stderrTask.WaitAsync(cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
        }
        catch (OperationCanceledException)
        {
            await InterruptAsync(process, job, stdoutTask, stderrTask).ConfigureAwait(false);
            throw;
        }
        stopwatch.Stop();
        int exitCode = process.ExitCode;
        string stdoutPath = WriteArtifact(invocation, $"{invocation.StepId}.stdout.log", stdout);
        string stderrPath = WriteArtifact(invocation, $"{invocation.StepId}.stderr.log", stderr);

        var data = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["exit_code"] = exitCode,
            ["stdout"] = stdout,
            ["stderr"] = stderr,
            ["duration_ms"] = stopwatch.ElapsedMilliseconds,
            ["stdout_file"] = stdoutPath,
            ["stderr_file"] = stderrPath,
            ["command"] = command,
            ["args"] = arguments.Cast<object?>().ToList(),
        };

        var checks = new List<CheckResult>
        {
            new($"exit code is one of [{string.Join(", ", expectedExitCodes)}]", expectedExitCodes.Contains(exitCode),
                expectedExitCodes.Contains(exitCode) ? null : $"Process exited with code {exitCode}."),
        };
        if (stdoutExpectation is not null) checks.AddRange(stdoutExpectation.Evaluate(stdout));
        if (stderrExpectation is not null) checks.AddRange(stderrExpectation.Evaluate(stderr));

        return FromChecks($"Process exited with code {exitCode}.", checks, data);
    }

    private static async Task InterruptAsync(Process process, WindowsProcessJob? job, Task<string> stdoutTask, Task<string> stderrTask)
    {
        // Terminate the job first: it also contains descendants that outlived a direct child which already
        // exited (Kill(entireProcessTree) alone cannot reach them once the parent is gone).
        job?.TryTerminate();
        TryKillProcessTree(process);
        try
        {
            await process.WaitForExitAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is TimeoutException or InvalidOperationException or Win32Exception or NotSupportedException)
        {
            // The process does not have to exit cleanly for the timeout/cancellation to stay authoritative.
        }
        Observe(stdoutTask);
        Observe(stderrTask);
    }

    private static void Observe(Task task)
    {
        _ = task.ContinueWith(
            static completed => _ = completed.Exception,
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    private static Encoding ResolveEncoding(string? configured)
    {
        string name = (configured ?? "utf-8").Trim().ToLowerInvariant().Replace('_', '-');
        if (name.Length == 0) throw new StepOptionException("Option 'encoding' must not be empty.");
        switch (name)
        {
            case "utf-8":
            case "utf8":
                return new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
            case "utf-16":
            case "utf-16le":
            case "unicode":
                return Encoding.Unicode;
            case "utf-16be":
            case "bigendianunicode":
                return Encoding.BigEndianUnicode;
            case "utf-32":
            case "utf-32le":
                return Encoding.UTF32;
            case "utf-32be":
                return new UTF32Encoding(bigEndian: true, byteOrderMark: false);
            case "ascii":
                return Encoding.ASCII;
            case "latin1":
            case "iso-8859-1":
                return Encoding.Latin1;
            case "ansi":
                return SystemCodePage(oem: false);
            case "oem":
                return SystemCodePage(oem: true);
        }

        string digits = name.StartsWith("cp", StringComparison.Ordinal) ? name[2..]
            : name.StartsWith("windows-", StringComparison.Ordinal) ? name["windows-".Length..]
            : name;
        if (int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out int codePage))
        {
            try { return Encoding.GetEncoding(codePage); }
            catch (Exception exception) when (exception is ArgumentException or NotSupportedException or ArgumentOutOfRangeException)
            {
                throw new StepOptionException($"Option 'encoding' value '{configured}' names unknown code page {codePage}.");
            }
        }

        try
        {
            return Encoding.GetEncoding(name);
        }
        catch (ArgumentException)
        {
            throw new StepOptionException(
                $"Option 'encoding' value '{configured}' is not a known encoding. Use utf-8, utf-16le, ansi, oem, a code page number such as 936, or a name such as gbk, gb18030, big5 or shift_jis.");
        }
    }

    private static Encoding SystemCodePage(bool oem)
    {
        if (!OperatingSystem.IsWindows()) return new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        try
        {
            return Encoding.GetEncoding((int)(oem ? GetOEMCP() : GetACP()));
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or EntryPointNotFoundException or DllNotFoundException)
        {
            throw new StepOptionException($"The Windows {(oem ? "OEM" : "ANSI")} code page could not be resolved; set 'encoding' to a code page number such as 936 instead.");
        }
    }

    [DllImport("kernel32.dll")]
    private static extern uint GetACP();

    [DllImport("kernel32.dll")]
    private static extern uint GetOEMCP();

    private static string ResolveExecutable(string command, string workingDirectory)
    {
        string expanded = Environment.ExpandEnvironmentVariables(command);
        if (Path.IsPathRooted(expanded)) return Path.GetFullPath(expanded);
        if (expanded.Contains(Path.DirectorySeparatorChar) || expanded.Contains(Path.AltDirectorySeparatorChar))
            return Path.GetFullPath(Path.Combine(workingDirectory, expanded));
        // A bare executable name is first looked up in working_directory, then on PATH.
        string localCandidate = Path.Combine(workingDirectory, expanded);
        if (File.Exists(localCandidate)) return Path.GetFullPath(localCandidate);
        if (OperatingSystem.IsWindows() && Path.GetExtension(expanded).Length == 0 && File.Exists(localCandidate + ".exe"))
            return Path.GetFullPath(localCandidate + ".exe");
        return expanded;
    }

    private static void TryKillProcessTree(Process process)
    {
        try
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
        }
        catch (Exception exception) when (exception is InvalidOperationException or Win32Exception or NotSupportedException or AggregateException)
        {
            // The process (or its tree) already stopped while the timeout handler was racing it.
        }
    }
}
