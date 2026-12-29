#nullable enable
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using AutoTest.Core.Abstractions;
using AutoTest.Core.Model;
using AutoTest.Core.Runtime;
using AutoTest.Core.Steps;

namespace AutoTest.VspChecks;

/// <summary>
/// Run the solution or a selected project through BuildTool and capture compiler diagnostics.
/// </summary>
public sealed class MsBuildStepHandler : StepHandlerBase
{
    private const string DefaultSolution = "VspEngine.slnx";
    private const string DefaultConfiguration = "Debug";
    private const string DefaultPlatform = "x64";
    private const string DefaultVerbosity = "minimal";

    private static readonly TimeSpan PipeDrainGrace = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan VsWhereTimeout = TimeSpan.FromSeconds(60);

    static MsBuildStepHandler()
    {
        // Legacy Visual Studio tools often write in the console code page (for example GBK/936), not UTF-8.
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    public override string Kind => "vsp_msbuild";

    public override async Task<StepOutcome> ExecuteAsync(StepInvocation invocation, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        StepOptions options = invocation.Options;
        options.RejectUnknown("repository_root", "solution", "configuration", "platform", "verbosity", "extra_args", "restore");

        string repositoryRoot = options.ResolvePath(options.GetString("repository_root"));
        string solutionOption = options.GetStringOrNull("solution") is { } configuredSolution && !string.IsNullOrWhiteSpace(configuredSolution)
            ? configuredSolution
            : DefaultSolution;
        string solution = Path.GetFullPath(Path.IsPathRooted(solutionOption)
            ? solutionOption
            : Path.Combine(repositoryRoot, solutionOption));
        string configuration = ValueOrDefault(options.GetStringOrNull("configuration"), DefaultConfiguration);
        string platform = ValueOrDefault(options.GetStringOrNull("platform"), DefaultPlatform);
        string verbosity = ValueOrDefault(options.GetStringOrNull("verbosity"), DefaultVerbosity);
        bool restore = options.GetBool("restore", true);
        IReadOnlyList<string> extraArgs = options.GetStringList("extra_args");

        var buildArguments = new List<string>();
        string tool = Path.Combine(repositoryRoot, "Engine", "Binaries", configuration, "BuildTool.dll");
        if (File.Exists(tool)) buildArguments.Add(tool);
        else buildArguments.AddRange(new[] { "run", "--project", Path.Combine(repositoryRoot, "Engine", "Source", "Programs", "BuildTool", "BuildTool.csproj"), "-c", configuration, "--" });
        bool fullBuild = string.Equals(solution, Path.Combine(repositoryRoot, DefaultSolution), StringComparison.OrdinalIgnoreCase);
        buildArguments.AddRange(new[] { fullBuild ? "build" : "compile", "--root", repositoryRoot, "--config", configuration,
            "--platform", platform, "--target", solution });

        var checks = new List<CheckResult>();
        MsBuildCandidate? msbuild = LocateMsBuild();
        bool solutionExists = File.Exists(solution);
        checks.Add(new CheckResult("MSBuild found", msbuild is not null, msbuild is null
            ? "MSBuild.exe was not found through MSBUILD, vswhere, the Visual Studio install probe or PATH. Install Visual Studio with the MSBuild component, or set MSBUILD to a full MSBuild.exe path."
            : null));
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
            ["msbuild"] = msbuild?.Path ?? string.Empty,
            ["msbuild_source"] = msbuild?.Source ?? string.Empty,
            ["stdout"] = string.Empty,
            ["stderr"] = string.Empty,
            ["solution"] = solution,
            ["configuration"] = configuration,
            ["platform"] = platform,
            ["verbosity"] = verbosity,
            ["restore"] = restore,
            ["args"] = buildArguments.Cast<object?>().ToList(),
        };

        if (msbuild is null || !solutionExists)
        {
            var reasons = new List<string>();
            if (msbuild is null) reasons.Add("MSBuild.exe was not found");
            if (!solutionExists) reasons.Add($"the solution file {solution} does not exist");
            string diagnostic = "MSBuild was not run: " + string.Join("; ", reasons) + "." + Environment.NewLine;
            data["transcript"] = WriteArtifact(invocation, $"{invocation.StepId}.msbuild.log", diagnostic);
            return FromChecks(diagnostic.TrimEnd(), checks, data, diagnostic.TrimEnd());
        }

        buildArguments.AddRange(new[] { "--msbuild", msbuild.Path, "--", "-v:" + verbosity });
        if (!restore) buildArguments.Add("-restore:false");
        buildArguments.AddRange(extraArgs);
        data["args"] = buildArguments.Cast<object?>().ToList();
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
            data["transcript"] = WriteArtifact(invocation, $"{invocation.StepId}.msbuild.log", diagnostic);
            checks.Add(new CheckResult("BuildTool could be started", false, $"Could not start 'dotnet': {exception.Message}"));
            return FromChecks($"BuildTool could not be started: {exception.Message}", checks, data, $"BuildTool could not be started: {exception.Message}");
        }

        if (started is null)
        {
            stopwatch.Stop();
            data["duration_ms"] = stopwatch.ElapsedMilliseconds;
            string diagnostic = $"BuildTool could not be started from 'dotnet': Process.Start returned no process.{Environment.NewLine}";
            data["transcript"] = WriteArtifact(invocation, $"{invocation.StepId}.msbuild.log", diagnostic);
            checks.Add(new CheckResult("BuildTool could be started", false, "Process.Start returned no process."));
            return FromChecks("BuildTool could not be started: Process.Start returned no process.", checks, data, "BuildTool could not be started: Process.Start returned no process.");
        }

        using Process process = started;
        // Bind the child and all of its descendants to a Windows Job Object so cancellation also reaches
        // MSBuild worker nodes and compiler servers that outlive the direct child.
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
                // A compiler server or another descendant inherited the pipes and outlived MSBuild. Everything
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
        string transcriptPath = WriteArtifact(invocation, $"{invocation.StepId}.msbuild.log", combined);

        data["exit_code"] = exitCode;
        data["duration_ms"] = stopwatch.ElapsedMilliseconds;
        data["transcript"] = transcriptPath;
        data["warning_count"] = warningCount;
        data["error_count"] = errorCount;
        data["stdout"] = stdout;
        data["stderr"] = stderr;
        data["error_lines"] = errorLines.Take(20).Cast<object?>().ToList();

        bool invoked = combined.Contains("BuildTool compile -> ", StringComparison.Ordinal);
        checks.Add(new CheckResult("BuildTool invoked MSBuild", invoked,
            invoked ? null : "No BuildTool compiler invocation was recorded."));
        checks.Add(new CheckResult("exit code is 0", exitCode == 0, exitCode == 0 ? null : $"BuildTool exited with code {exitCode}."));
        checks.Add(new CheckResult("no ': error ' line in combined output", errorCount == 0, errorCount == 0
            ? null
            : $"{errorCount} ': error ' line(s) in the build output; first: {errorLines[0].Trim()}"));

        string? failureSummary = null;
        if (exitCode != 0)
            failureSummary = $"BuildTool exited with code {exitCode} after {stopwatch.ElapsedMilliseconds} ms ({errorCount} ': error ' line(s)); transcript: {transcriptPath}";
        else if (errorCount != 0)
            failureSummary = $"BuildTool exited with code 0 but the build output contains {errorCount} ': error ' line(s); transcript: {transcriptPath}";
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

    // ---- MSBuild discovery: MSBUILD override -> vswhere -> Program Files probe -> PATH ----

    private sealed record MsBuildCandidate(string Path, string Source);

    private static MsBuildCandidate? LocateMsBuild()
    {
        string? overrideValue = Environment.GetEnvironmentVariable("MSBUILD");
        if (!string.IsNullOrWhiteSpace(overrideValue))
        {
            try
            {
                string candidate = overrideValue.Trim().Trim('"');
                if (Directory.Exists(candidate)) candidate = Path.Combine(candidate, "MSBuild.exe");
                if (candidate.Length > 0 && File.Exists(candidate))
                    return new MsBuildCandidate(Path.GetFullPath(candidate), "MSBUILD environment variable");
            }
            catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
            {
                // An unusable override falls through to the discovery steps below.
            }
        }

        foreach (string vswhere in VsWhereCandidates())
        {
            string? found = FindWithVsWhere(vswhere);
            if (found is not null) return new MsBuildCandidate(found, "vswhere");
        }

        foreach (string root in ProgramFilesRoots())
        {
            string? found = FindInVisualStudioLayout(root);
            if (found is not null) return new MsBuildCandidate(found, "Visual Studio install probe");
        }

        string? pathCandidate = FindOnPath("MSBuild.exe");
        return pathCandidate is null ? null : new MsBuildCandidate(pathCandidate, "PATH");
    }

    private static List<string> ProgramFilesRoots()
    {
        var roots = new List<string>();
        void Add(string? root)
        {
            if (string.IsNullOrWhiteSpace(root)) return;
            string trimmed = root.Trim();
            if (!roots.Contains(trimmed, StringComparer.OrdinalIgnoreCase)) roots.Add(trimmed);
        }
        Add(Environment.GetEnvironmentVariable("ProgramFiles"));
        Add(Environment.GetEnvironmentVariable("ProgramFiles(x86)"));
        Add(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles));
        Add(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86));
        return roots;
    }

    private static IEnumerable<string> VsWhereCandidates()
    {
        foreach (string root in ProgramFilesRoots())
        {
            string candidate = Path.Combine(root, "Microsoft Visual Studio", "Installer", "vswhere.exe");
            if (File.Exists(candidate)) yield return candidate;
        }
    }

    private static string? FindWithVsWhere(string vswherePath)
    {
        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = vswherePath,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
            };
            foreach (string argument in new[] { "-latest", "-products", "*", "-requires", "Microsoft.Component.MSBuild", "-find", @"MSBuild\**\Bin\MSBuild.exe" })
                startInfo.ArgumentList.Add(argument);
            using Process? process = Process.Start(startInfo);
            if (process is null) return null;
            Task<string> stderrTask = process.StandardError.ReadToEndAsync();
            string output = process.StandardOutput.ReadToEnd();
            if (!process.WaitForExit((int)VsWhereTimeout.TotalMilliseconds))
            {
                TryKillProcessTree(process);
                return null;
            }
            _ = stderrTask;
            foreach (string line in output.Split('\n'))
            {
                string trimmed = line.Trim();
                if (trimmed.Length > 0 && File.Exists(trimmed)) return Path.GetFullPath(trimmed);
            }
        }
        catch (Exception exception) when (exception is Win32Exception or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            // vswhere is optional discovery; the Program Files probe and PATH come next.
        }
        return null;
    }

    private static string? FindInVisualStudioLayout(string root)
    {
        try
        {
            string visualStudio = Path.Combine(root, "Microsoft Visual Studio");
            if (!Directory.Exists(visualStudio)) return null;
            string[] years = Directory.GetDirectories(visualStudio);
            Array.Sort(years, StringComparer.OrdinalIgnoreCase);
            Array.Reverse(years);
            foreach (string year in years)
            {
                string[] editions = Directory.GetDirectories(year);
                Array.Sort(editions, StringComparer.OrdinalIgnoreCase);
                Array.Reverse(editions);
                foreach (string edition in editions)
                {
                    string candidate = Path.Combine(edition, "MSBuild", "Current", "Bin", "MSBuild.exe");
                    if (File.Exists(candidate)) return Path.GetFullPath(candidate);
                }
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // An unreadable install root cannot hold a usable candidate; keep probing.
        }
        return null;
    }

    private static string? FindOnPath(string fileName)
    {
        string path = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        foreach (string entry in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            string directory = entry.Trim().Trim('"');
            if (directory.Length == 0) continue;
            try
            {
                string candidate = Path.Combine(directory, fileName);
                if (File.Exists(candidate)) return Path.GetFullPath(candidate);
            }
            catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
            {
                // Skip malformed PATH entries.
            }
        }
        return null;
    }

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
    /// A Windows Job Object that binds MSBuild and every descendant it starts, so cancellation can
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
