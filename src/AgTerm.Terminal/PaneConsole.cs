using System.Runtime.InteropServices;
using AgTerm.Core.Model;

namespace AgTerm.Terminal;

/// <summary>
/// The processes attached to a pane's console. This is not the list of the pane's job: Git Bash
/// starts its programs outside the job (CREATE_BREAKAWAY_FROM_JOB), and they are still the pane's
/// programs. Every process names the console host it is attached to, and a pane has its own host.
/// </summary>
internal static class PaneConsole
{
    internal static IntPtr OpenForRead(int pid) => ConPtyNative.OpenProcess(
        ConPtyNative.ProcessQueryLimitedInformation | ConPtyNative.Synchronize, false, pid);

    /// <summary>Describes the program in the foreground of the pane whose first process is
    /// <paramref name="root"/>, or null when that process has ended or has no console.</summary>
    internal static PaneForeground? ReadForeground(int root, IntPtr rootHandle, ConsoleProcessList processes)
    {
        if (!IsRunning(rootHandle)) return null;
        if (ConPtyNative.QueryConsoleHost(rootHandle) is not long host || (host & 3) != 1) return null;

        // open until the end, so no pid in the list can be reused
        List<IntPtr> handles = [];
        try
        {
            List<PaneProgram.Process> others = [];
            foreach (var pid in processes.Of(host, ListByConsole))
            {
                if (pid == root) continue;
                var handle = OpenForRead(pid);
                if (handle == IntPtr.Zero) continue;
                // the list can be older than this process
                if (ConPtyNative.QueryConsoleHost(handle) != host || !IsRunning(handle))
                {
                    ConPtyNative.CloseHandle(handle);
                    continue;
                }
                handles.Add(handle);
                others.Add(Read(pid, handle));
            }
            var program = PaneProgram.Find(Read(root, rootHandle), others, IsOrphan);
            return PaneProgram.Describe(
                program, () => ConPtyNative.ReadCurrentDirectory(program.Pid), PaneProgram.IsExecutable);
        }
        finally
        {
            foreach (var handle in handles) ConPtyNative.CloseHandle(handle);
        }
    }

    private static ILookup<long, int> ListByConsole()
    {
        List<(long Host, int Pid)> attached = [];
        foreach (var pid in ConPtyNative.ListProcesses())
        {
            var handle = OpenForRead(pid);
            if (handle == IntPtr.Zero) continue;
            if (ConPtyNative.QueryConsoleHost(handle) is long host and not 0) attached.Add((host, pid));
            ConPtyNative.CloseHandle(handle);
        }
        return attached.ToLookup(process => process.Host, process => process.Pid);
    }

    private static PaneProgram.Process Read(int pid, IntPtr handle)
    {
        ConPtyNative.GetProcessTimes(handle, out var created, out _, out _, out _);
        return new(
            pid, ConPtyNative.ParentProcessId(handle), created, PaneDescendants.QueryImagePath(handle),
            ConPtyNative.QueryCommandLine(handle));
    }

    private static bool IsRunning(IntPtr process) => ConPtyNative.WaitForSingleObject(process, 0) != 0;

    /// <summary>True when the process that created this one has ended.</summary>
    private static bool IsOrphan(PaneProgram.Process child)
    {
        var parent = OpenForRead(child.ParentPid);
        // a process this one may not open is alive
        if (parent == IntPtr.Zero) return Marshal.GetLastWin32Error() != ConPtyNative.ErrorAccessDenied;
        try
        {
            return !IsRunning(parent)
                || (ConPtyNative.GetProcessTimes(parent, out var created, out _, out _, out _)
                    && created > child.Created);
        }
        finally
        {
            ConPtyNative.CloseHandle(parent);
        }
    }
}
