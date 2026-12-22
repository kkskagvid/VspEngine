using System.Diagnostics;

namespace AutoTest.Core.Runtime;

/// <summary>A process started by <c>start_process</c> and awaited later by <c>wait_process</c>.</summary>
public sealed class BackgroundProcess : IDisposable
{
    public BackgroundProcess(string id, Process process, Task<string> stdoutTask, Task<string> stderrTask)
    {
        Id = id;
        Process = process;
        StdoutTask = stdoutTask;
        StderrTask = stderrTask;
    }

    public string Id { get; }
    public Process Process { get; }
    public Task<string> StdoutTask { get; }
    public Task<string> StderrTask { get; }
    public bool Completed { get; set; }

    public void KillIfRunning()
    {
        try
        {
            if (!Process.HasExited) Process.Kill(entireProcessTree: true);
        }
        catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException or AggregateException)
        {
        }
    }

    public void Dispose()
    {
        KillIfRunning();
        try { Process.Dispose(); } catch (InvalidOperationException) { }
    }
}
