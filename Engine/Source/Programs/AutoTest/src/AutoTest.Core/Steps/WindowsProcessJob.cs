using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace AutoTest.Core.Steps;

/// <summary>
/// A Windows Job Object that binds the started process and every descendant it creates, so a timeout or
/// cancellation can terminate the whole tree even when the direct child has already exited but a grandchild
/// (for example one that inherited stdout) is still alive.
/// </summary>
/// <remarks>
/// The job deliberately has no KILL_ON_JOB_CLOSE limit: closing the handle after a normal, successful step
/// must not kill descendants that a plan may intentionally leave running. On non-Windows platforms, or if
/// the process cannot be assigned (for example an unsupported nested job), creation returns
/// <see langword="null"/> and the caller keeps using Process.Kill(entireProcessTree: true).
/// </remarks>
internal sealed class WindowsProcessJob : IDisposable
{
    private IntPtr _handle;

    private WindowsProcessJob(IntPtr handle) => _handle = handle;

    public static WindowsProcessJob? TryAssign(Process process)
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
            return new WindowsProcessJob(handle);
        }
        catch (Exception exception) when (exception is Win32Exception or InvalidOperationException or NotSupportedException)
        {
            CloseHandle(handle);
            return null;
        }
    }

    /// <summary>Terminates every process still associated with the job, including orphaned descendants.</summary>
    public bool TryTerminate()
    {
        if (_handle == IntPtr.Zero) return false;
        return TerminateJobObject(_handle, 1);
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
