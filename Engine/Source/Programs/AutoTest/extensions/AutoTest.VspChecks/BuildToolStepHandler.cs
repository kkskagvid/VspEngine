#nullable enable
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using AutoTest.Core.Abstractions;
using AutoTest.Core.Model;
using AutoTest.Core.Runtime;
using AutoTest.Core.Steps;

namespace AutoTest.VspChecks;

/// <summary>
/// Run the solution or a selected project through BuildTool and capture compiler diagnostics.
/// </summary>
public sealed class BuildToolStepHandler : StepHandlerBase
{
    private const string DefaultSolution = "Project.yaml";
    private const string DefaultConfiguration = "Debug";
    private const string DefaultPlatform = "x64";
    private static readonly TimeSpan PipeDrainGrace = TimeSpan.FromSeconds(3);

    static BuildToolStepHandler() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    public override string Kind => "vsp_build";

    public override async Task<StepOutcome> ExecuteAsync(StepInvocation invocation, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        StepOptions options = invocation.Options;
        options.RejectUnknown("repository_root", "solution", "configuration", "platform", "memory_backend", "compiler");

        string repositoryRoot = options.ResolvePath(options.GetString("repository_root"));
        string solutionOption = options.GetStringOrNull("solution") is { } configuredSolution && !string.IsNullOrWhiteSpace(configuredSolution)
            ? configuredSolution
            : DefaultSolution;
        string solution = Path.GetFullPath(Path.IsPathRooted(solutionOption)
            ? solutionOption
            : Path.Combine(repositoryRoot, solutionOption));
        string configuration = ValueOrDefault(options.GetStringOrNull("configuration"), DefaultConfiguration);
        string platform = ValueOrDefault(options.GetStringOrNull("platform"), DefaultPlatform);
        string backend = ValueOrDefault(options.GetStringOrNull("memory_backend"), "TbbMalloc");
        string compiler = ValueOrDefault(options.GetStringOrNull("compiler"), "cl");
        var buildArguments = new List<string>();
        string tool = Path.Combine(repositoryRoot, "Engine", "Binaries", configuration, "BuildTool.dll");
        bool fullBuild = string.Equals(solution, Path.Combine(repositoryRoot, DefaultSolution), StringComparison.OrdinalIgnoreCase);
        if (!fullBuild && File.Exists(tool)) buildArguments.Add(tool);
        else buildArguments.AddRange(["run", "--project", Path.Combine(repositoryRoot, "Engine", "Source", "Programs", "BuildTool", "BuildTool.csproj"),
            "-c", configuration, "-p:NuGetAudit=false", "--"]);
        buildArguments.AddRange([fullBuild ? "build" : "compile", "--root", repositoryRoot, "--config", configuration,
            "--platform", platform, "--compiler", compiler, "--memory-backend", backend, "--verbose"]);
        if (!fullBuild) buildArguments.AddRange(["--target", solution]);

        var checks = new List<CheckResult>();
        bool solutionExists = File.Exists(solution);
        checks.Add(new CheckResult("solution exists", solutionExists, solutionExists
            ? null
            : $"The solution file {solution} does not exist."));

        var data = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["exit_code"] = null,
            ["duration_ms"] = 0L,
            ["transcript"] = string.Empty,
            ["warning_count"] = 0,
            ["error_count"] = 0,
            ["compiler"] = compiler,
            ["memory_backend"] = backend,
            ["stdout"] = string.Empty,
            ["stderr"] = string.Empty,
            ["solution"] = solution,
            ["configuration"] = configuration,
            ["platform"] = platform,
            ["args"] = buildArguments.Cast<object?>().ToList(),
        };

        if (!solutionExists)
        {
            string diagnostic = $"BuildTool was not run. The solution file {solution} does not exist.";
            data["transcript"] = WriteArtifact(invocation, $"{invocation.StepId}.build.log", diagnostic);
            return FromChecks(diagnostic, checks, data, diagnostic);
        }

        var stopwatch = Stopwatch.StartNew();
        Process? started;
        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = "dotnet",
                WorkingDirectory = repositoryRoot,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            foreach (string argument in buildArguments) startInfo.ArgumentList.Add(argument);
            started = Process.Start(startInfo);
        }
        catch (Exception exception) when (exception is Win32Exception or InvalidOperationException or IOException)
        {
            stopwatch.Stop();
            data["duration_ms"] = stopwatch.ElapsedMilliseconds;
            string diagnostic = $"BuildTool could not be started from 'dotnet': {exception.Message}{Environment.NewLine}";
            data["transcript"] = WriteArtifact(invocation, $"{invocation.StepId}.build.log", diagnostic);
            checks.Add(new CheckResult("BuildTool could be started", false, $"Could not start 'dotnet': {exception.Message}"));
            return FromChecks($"BuildTool could not be started: {exception.Message}", checks, data, $"BuildTool could not be started: {exception.Message}");
        }

        if (started is null)
        {
            stopwatch.Stop();
            data["duration_ms"] = stopwatch.ElapsedMilliseconds;
            string diagnostic = $"BuildTool could not be started from 'dotnet': Process.Start returned no process.{Environment.NewLine}";
            data["transcript"] = WriteArtifact(invocation, $"{invocation.StepId}.build.log", diagnostic);
            checks.Add(new CheckResult("BuildTool could be started", false, "Process.Start returned no process."));
            return FromChecks("BuildTool could not be started: Process.Start returned no process.", checks, data, "BuildTool could not be started: Process.Start returned no process.");
        }

        using Process process = started;
        // Bind the child and all of its descendants to a Windows Job Object so cancellation also reaches
        // compiler processes that outlive the direct child.
        using ProcessTreeJob? job = ProcessTreeJob.TryAssign(process);
        var stdoutPump = new StreamPump();
        var stderrPump = new StreamPump();
        Task stdoutTask = stdoutPump.PumpAsync(process.StandardOutput.BaseStream, cancellationToken);
        Task stderrTask = stderrPump.PumpAsync(process.StandardError.BaseStream, cancellationToken);
        try
        {
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                await Task.WhenAll(stdoutTask, stderrTask).WaitAsync(PipeDrainGrace, cancellationToken).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                // A compiler server or another descendant inherited the pipes and outlived BuildTool. Everything
                // the build wrote has already been drained; do not wait for an EOF that will never arrive.
            }
        }
        catch (OperationCanceledException)
        {
            job?.Terminate();
            TryKillProcessTree(process);
            await WaitForExitQuietlyAsync(process).ConfigureAwait(false);
            Observe(stdoutTask);
            Observe(stderrTask);
            throw;
        }
        stopwatch.Stop();

        int exitCode = process.ExitCode;
        string stdout = Decode(stdoutPump.Snapshot());
        string stderr = Decode(stderrPump.Snapshot());
        string combined = CombineOutput(stdout, stderr);
        string[] lines = combined.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n');
        var errorLines = lines.Where(line => line.Contains(": error ", StringComparison.OrdinalIgnoreCase)).ToList();
        int warningCount = lines.Count(line => line.Contains(": warning ", StringComparison.OrdinalIgnoreCase));
        int errorCount = errorLines.Count;
        string transcriptPath = WriteArtifact(invocation, $"{invocation.StepId}.build.log", combined);

        data["exit_code"] = exitCode;
        data["duration_ms"] = stopwatch.ElapsedMilliseconds;
        data["transcript"] = transcriptPath;
        data["warning_count"] = warningCount;
        data["error_count"] = errorCount;
        data["stdout"] = stdout;
        data["stderr"] = stderr;
        data["error_lines"] = errorLines.Take(20).Cast<object?>().ToList();

        const string prefix = "BuildTool compile -> ";
        string[] launches = lines.Where(line => line.StartsWith(prefix, StringComparison.Ordinal))
            .Select(line => line[prefix.Length..]).ToArray();
        var launchPattern = new Regex(@"^(?:(?:cl|clang-cl|lib|link|rc)\.exe \[\d+\] .+|dotnet \[\d+\] build .+\.csproj""?)$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        bool direct = launches.Length != 0 && launches.All(line => launchPattern.IsMatch(line));
        if (fullBuild || solution.EndsWith(".vcxproj", StringComparison.OrdinalIgnoreCase))
            direct &= launches.Any(line => line.StartsWith(compiler + ".exe ", StringComparison.OrdinalIgnoreCase));
        if (fullBuild || solution.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
            direct &= launches.Any(line => line.StartsWith("dotnet ", StringComparison.Ordinal));
        checks.Add(new CheckResult("BuildTool launched the expected tools directly", direct,
            direct ? null : $"Missing or unexpected BuildTool invocations. See {transcriptPath}."));
        checks.Add(new CheckResult("exit code is 0", exitCode == 0, exitCode == 0 ? null : $"BuildTool exited with code {exitCode}."));
        checks.Add(new CheckResult("no ': error ' line in combined output", errorCount == 0, errorCount == 0
            ? null
            : $"{errorCount} ': error ' line(s) in the build output; first: {errorLines[0].Trim()}"));

        string? failureSummary = null;
        if (exitCode != 0)
            failureSummary = $"BuildTool exited with code {exitCode} after {stopwatch.ElapsedMilliseconds} ms ({errorCount} ': error ' line(s)); transcript: {transcriptPath}";
        else if (errorCount != 0)
            failureSummary = $"BuildTool exited with code 0 but the build output contains {errorCount} ': error ' line(s); transcript: {transcriptPath}";
        else if (!direct)
            failureSummary = $"Missing or unexpected BuildTool invocations. See {transcriptPath}.";
        return FromChecks(
            $"BuildTool built {Path.GetFileName(solution)} ({configuration}|{platform}) with exit code 0 in {stopwatch.ElapsedMilliseconds} ms ({warningCount} warning line(s), {errorCount} error line(s)); transcript: {transcriptPath}",
            checks, data, failureSummary);
    }

    private static string ValueOrDefault(string? value, string fallback)
        => string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();

    private static string CombineOutput(string stdout, string stderr)
    {
        if (stderr.Length == 0) return stdout;
        if (stdout.Length == 0) return stderr;
        string separator = stdout.EndsWith('\n') ? string.Empty : Environment.NewLine;
        return stdout + separator + stderr;
    }

    private static string Decode(byte[] bytes)
    {
        if (bytes.Length == 0) return string.Empty;
        string text;
        try
        {
            text = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            text = string.Empty;
            if (OperatingSystem.IsWindows())
            {
                try { text = Encoding.GetEncoding((int)GetOEMCP()).GetString(bytes); }
                catch (Exception exception) when (exception is ArgumentException or NotSupportedException or EntryPointNotFoundException or DllNotFoundException) { text = string.Empty; }
            }
            if (text.Length == 0) text = Encoding.UTF8.GetString(bytes);
        }
        return text.Length > 0 && text[0] == '\uFEFF' ? text[1..] : text;
    }

    private static void TryKillProcessTree(Process process)
    {
        try
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
        }
        catch (Exception exception) when (exception is InvalidOperationException or Win32Exception or NotSupportedException or AggregateException)
        {
            // The process (or its tree) already stopped while the cancellation handler was racing it.
        }
    }

    private static async Task WaitForExitQuietlyAsync(Process process)
    {
        try
        {
            await process.WaitForExitAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is TimeoutException or InvalidOperationException or Win32Exception or NotSupportedException)
        {
            // The cancellation result stays authoritative even if the process does not exit cleanly.
        }
    }

    private static void Observe(Task task)
    {
        _ = task.ContinueWith(
            static completed => _ = completed.Exception,
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    [DllImport("kernel32.dll")]
    private static extern uint GetOEMCP();

    /// <summary>Collects raw bytes from one redirected stream while the process is running.</summary>
    private sealed class StreamPump
    {
        private readonly object _gate = new();
        private readonly MemoryStream _buffer = new();

        public async Task PumpAsync(Stream stream, CancellationToken cancellationToken)
        {
            byte[] chunk = new byte[8192];
            try
            {
                while (true)
                {
                    int read = await stream.ReadAsync(chunk.AsMemory(0, chunk.Length), cancellationToken).ConfigureAwait(false);
                    if (read == 0) break;
                    lock (_gate) _buffer.Write(chunk, 0, read);
                }
            }
            catch (Exception exception) when (exception is OperationCanceledException or IOException or ObjectDisposedException)
            {
                // Cancellation or a closed pipe ends the pump; whatever arrived so far is the transcript.
            }
        }

        public byte[] Snapshot()
        {
            lock (_gate) return _buffer.ToArray();
        }
    }

    /// <summary>
    /// A Windows Job Object that binds BuildTool and every descendant it starts, so cancellation can
    /// terminate the whole tree even after the direct child has exited. A copy of the core handler's
    /// helper, which is internal to AutoTest.Core. It deliberately has no KILL_ON_JOB_CLOSE limit.
    /// </summary>
    private sealed class ProcessTreeJob : IDisposable
    {
        private IntPtr _handle;

        private ProcessTreeJob(IntPtr handle) => _handle = handle;

        public static ProcessTreeJob? TryAssign(Process process)
        {
            if (!OperatingSystem.IsWindows()) return null;
            IntPtr handle = CreateJobObjectW(IntPtr.Zero, null);
            if (handle == IntPtr.Zero) return null;
            try
            {
                if (!AssignProcessToJobObject(handle, process.Handle))
                {
                    CloseHandle(handle);
                    return null;
                }
                return new ProcessTreeJob(handle);
            }
            catch (Exception exception) when (exception is Win32Exception or InvalidOperationException or NotSupportedException)
            {
                CloseHandle(handle);
                return null;
            }
        }

        public void Terminate()
        {
            if (_handle != IntPtr.Zero) TerminateJobObject(_handle, 1);
        }

        public void Dispose()
        {
            if (_handle == IntPtr.Zero) return;
            CloseHandle(_handle);
            _handle = IntPtr.Zero;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateJobObjectW(IntPtr lpJobAttributes, string? lpName);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool AssignProcessToJobObject(IntPtr hJob, IntPtr hProcess);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool TerminateJobObject(IntPtr hJob, uint uExitCode);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CloseHandle(IntPtr hObject);
    }
}
