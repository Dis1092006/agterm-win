using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace AgTerm.Terminal;

/// <summary>Raw kernel32 surface for CreatePseudoConsole + CreateProcessW-with-attribute-list.
/// Hand-written (no CsWin32): seven imports, kept together and internal.</summary>
internal static class ConPtyNative
{
    internal const uint ExtendedStartupInfoPresent = 0x00080000;
    internal const uint CreateUnicodeEnvironment = 0x00000400;
    internal static readonly IntPtr ProcThreadAttributePseudoConsole = new(0x00020016);
    internal const uint Infinite = 0xFFFFFFFF;
    internal const int StartfUseStdHandles = 0x00000100;
    internal const uint CreateNoWindow = 0x08000000;
    internal const uint HandleFlagInherit = 0x1;
    internal static readonly IntPtr ProcThreadAttributeHandleList = new(0x00020002);

    [StructLayout(LayoutKind.Sequential)]
    internal struct Coord
    {
        public short X;
        public short Y;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    internal struct StartupInfoEx
    {
        public StartupInfo StartupInfo;
        public IntPtr AttributeList;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    internal struct StartupInfo
    {
        public int Cb;
        public string? Reserved;
        public string? Desktop;
        public string? Title;
        public int X;
        public int Y;
        public int XSize;
        public int YSize;
        public int XCountChars;
        public int YCountChars;
        public int FillAttribute;
        public int Flags;
        public short ShowWindow;
        public short Reserved2;
        public IntPtr Reserved3;
        public IntPtr StdInput;
        public IntPtr StdOutput;
        public IntPtr StdError;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct ProcessInformation
    {
        public IntPtr Process;
        public IntPtr Thread;
        public int ProcessId;
        public int ThreadId;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    internal static extern bool CreatePipe(
        out SafeFileHandle readPipe, out SafeFileHandle writePipe, IntPtr pipeAttributes, uint size);

    [DllImport("kernel32.dll", SetLastError = true)]
    internal static extern int CreatePseudoConsole(
        Coord size, SafeFileHandle input, SafeFileHandle output, uint flags, out IntPtr console);

    internal const uint PseudoConsoleInheritCursor = 0x1;

    [DllImport("kernel32.dll")]
    internal static extern int ResizePseudoConsole(IntPtr console, Coord size);

    [DllImport("kernel32.dll")]
    internal static extern void ClosePseudoConsole(IntPtr console);

    [DllImport("kernel32.dll", SetLastError = true)]
    internal static extern bool InitializeProcThreadAttributeList(
        IntPtr attributeList, int attributeCount, int flags, ref IntPtr size);

    [DllImport("kernel32.dll", SetLastError = true)]
    internal static extern bool UpdateProcThreadAttribute(
        IntPtr attributeList, uint flags, IntPtr attribute,
        IntPtr value, IntPtr size, IntPtr previousValue, IntPtr returnSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    internal static extern void DeleteProcThreadAttributeList(IntPtr attributeList);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    internal static extern bool CreateProcessW(
        string? applicationName, string commandLine, IntPtr processAttributes, IntPtr threadAttributes,
        bool inheritHandles, uint creationFlags, IntPtr environment, string? currentDirectory,
        ref StartupInfoEx startupInfo, out ProcessInformation processInformation);

    [DllImport("kernel32.dll", SetLastError = true)]
    internal static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);

    [DllImport("kernel32.dll", SetLastError = true)]
    internal static extern bool GetExitCodeProcess(IntPtr process, out uint exitCode);

    [DllImport("kernel32.dll", SetLastError = true)]
    internal static extern bool TerminateProcess(IntPtr process, uint exitCode);

    [DllImport("kernel32.dll", SetLastError = true)]
    internal static extern bool CloseHandle(IntPtr handle);

    [DllImport("kernel32.dll", SetLastError = true)]
    internal static extern bool SetHandleInformation(IntPtr handle, uint mask, uint flags);

    internal const uint CreateSuspended = 0x00000004;

    [DllImport("kernel32.dll", SetLastError = true)]
    internal static extern uint ResumeThread(IntPtr thread);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    internal static extern IntPtr CreateJobObjectW(IntPtr jobAttributes, string? name);

    [DllImport("kernel32.dll", SetLastError = true)]
    internal static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);

    [DllImport("kernel32.dll", SetLastError = true)]
    internal static extern bool IsProcessInJob(IntPtr process, IntPtr job, out bool result);

    [DllImport("kernel32.dll", SetLastError = true)]
    internal static extern int GetProcessId(IntPtr process);

    internal const int ErrorAccessDenied = 5;
    internal const int ErrorMoreData = 234;

    internal const int JobObjectBasicProcessIdList = 3;
    internal const int JobObjectExtendedLimitInformationClass = 9;
    internal const uint JobObjectLimitBreakawayOk = 0x00000800;

    [StructLayout(LayoutKind.Sequential)]
    internal struct JobObjectExtendedLimitInformation
    {
        public long PerProcessUserTimeLimit;
        public long PerJobUserTimeLimit;
        public uint LimitFlags;
        public UIntPtr MinimumWorkingSetSize;
        public UIntPtr MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public UIntPtr Affinity;
        public uint PriorityClass;
        public uint SchedulingClass;
        public ulong ReadOperationCount;
        public ulong WriteOperationCount;
        public ulong OtherOperationCount;
        public ulong ReadTransferCount;
        public ulong WriteTransferCount;
        public ulong OtherTransferCount;
        public UIntPtr ProcessMemoryLimit;
        public UIntPtr JobMemoryLimit;
        public UIntPtr PeakProcessMemoryUsed;
        public UIntPtr PeakJobMemoryUsed;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    internal static extern bool QueryInformationJobObject(
        IntPtr job, int infoClass, ref JobObjectExtendedLimitInformation info, int length,
        out int returnLength);

    [DllImport("kernel32.dll", SetLastError = true)]
    internal static extern bool SetInformationJobObject(
        IntPtr job, int infoClass, ref JobObjectExtendedLimitInformation info, int length);

    [DllImport("kernel32.dll", SetLastError = true)]
    internal static extern bool QueryInformationJobObject(
        IntPtr job, int infoClass, IntPtr info, int length, out int returnLength);

    internal const uint ProcessTerminate = 0x0001;
    internal const uint ProcessVmRead = 0x0010;
    internal const uint ProcessQueryInformation = 0x0400;
    internal const uint ProcessQueryLimitedInformation = 0x1000;
    internal const uint Synchronize = 0x00100000;

    [DllImport("kernel32.dll", SetLastError = true)]
    internal static extern IntPtr OpenProcess(uint access, bool inheritHandle, int processId);

    [DllImport("kernel32.dll")]
    internal static extern IntPtr GetCurrentProcess();

    internal const uint DuplicateSameAccess = 0x2;

    [DllImport("kernel32.dll", SetLastError = true)]
    internal static extern bool DuplicateHandle(
        IntPtr sourceProcess, IntPtr sourceHandle, IntPtr targetProcess, out IntPtr targetHandle,
        uint access, bool inheritHandle, uint options);

    [DllImport("kernel32.dll", SetLastError = true)]
    internal static extern bool GetProcessTimes(
        IntPtr process, out long creationTime, out long exitTime, out long kernelTime, out long userTime);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    internal static extern bool QueryFullProcessImageNameW(
        IntPtr process, uint flags, char[] name, ref int size);

    /// <summary>ProcessConsoleHostProcess: not documented (phnt). The low two bits are flags:
    /// 1 = attached to the console of the host pid in the other bits; 2 = created, not started
    /// yet, with the creator's pid in the other bits.</summary>
    internal const int ProcessConsoleHostProcess = 49;

    [DllImport("ntdll.dll")]
    internal static extern int NtQueryInformationProcess(
        IntPtr process, int infoClass, ref IntPtr info, int length, out int returnLength);

    /// <summary>The raw ProcessConsoleHostProcess value of a process, or null if the query fails.
    /// </summary>
    internal static long? QueryConsoleHost(IntPtr process)
    {
        var value = IntPtr.Zero;
        var status = NtQueryInformationProcess(
            process, ProcessConsoleHostProcess, ref value, IntPtr.Size, out _);
        return status == 0 ? (long)value : null;
    }

    [DllImport("ntdll.dll")]
    private static extern int NtQueryInformationProcess(
        IntPtr process, int infoClass, IntPtr info, int length, out int returnLength);

    [DllImport("ntdll.dll")]
    private static extern int NtQueryInformationProcess(
        IntPtr process, int infoClass, ref ProcessBasicInformation info, int length, out int returnLength);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool ReadProcessMemory(
        IntPtr process, IntPtr address, byte[] buffer, nint size, out nint read);

    [DllImport("shell32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr CommandLineToArgvW(string commandLine, out int count);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr memory);

    private const int ProcessBasicInformationClass = 0;
    private const int ProcessCommandLineInformation = 60;

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessBasicInformation
    {
        public IntPtr ExitStatus;
        public IntPtr PebBaseAddress;
        public IntPtr AffinityMask;
        public IntPtr BasePriority;
        public IntPtr UniqueProcessId;
        public IntPtr InheritedFromUniqueProcessId;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool K32EnumProcesses([Out] int[] pids, int size, out int needed);

    /// <summary>The pids of all processes, or none when they cannot be listed.</summary>
    internal static ReadOnlySpan<int> ListProcesses()
    {
        for (var pids = new int[2048]; ; pids = new int[pids.Length * 2])
        {
            if (!K32EnumProcesses(pids, pids.Length * sizeof(int), out var needed)) return [];
            // a full buffer may have been too small
            if (needed < pids.Length * sizeof(int)) return pids.AsSpan(0, needed / sizeof(int));
        }
    }

    /// <summary>The pid of the process that created this one, or 0. That process may have ended and
    /// its pid may belong to another one by now.</summary>
    internal static int ParentProcessId(IntPtr process)
    {
        var info = new ProcessBasicInformation();
        return NtQueryInformationProcess(
            process, ProcessBasicInformationClass, ref info, Marshal.SizeOf<ProcessBasicInformation>(), out _) == 0
            ? (int)info.InheritedFromUniqueProcessId
            : 0;
    }

    /// <summary>The command line a process was created with, or null if it cannot be read.</summary>
    internal static string? QueryCommandLine(IntPtr process)
    {
        NtQueryInformationProcess(process, ProcessCommandLineInformation, IntPtr.Zero, 0, out var length);
        if (length <= 0) return null;
        var buffer = Marshal.AllocHGlobal(length);
        try
        {
            // a UNICODE_STRING (byte length, then the pointer at offset 8) with its text after it
            return NtQueryInformationProcess(process, ProcessCommandLineInformation, buffer, length, out _) == 0
                ? Marshal.PtrToStringUni(
                    Marshal.ReadIntPtr(buffer, 8), (ushort)Marshal.ReadInt16(buffer) / sizeof(char))
                : null;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    /// <summary>A command line split by the rules most programs use, or null.</summary>
    internal static string[]? SplitCommandLine(string? commandLine)
    {
        // CommandLineToArgvW answers an empty line with the path of this process
        if (string.IsNullOrWhiteSpace(commandLine)) return null;
        var argv = CommandLineToArgvW(commandLine, out var count);
        if (argv == IntPtr.Zero) return null;
        try
        {
            return [.. Enumerable.Range(0, count)
                .Select(i => Marshal.PtrToStringUni(Marshal.ReadIntPtr(argv, i * IntPtr.Size)) ?? "")];
        }
        finally
        {
            LocalFree(argv);
        }
    }

    /// <summary>The current directory of another process, or null. Windows has no call for it, so it
    /// is read from the process's PEB: ProcessParameters at 0x20, and in there the UNICODE_STRING of
    /// CurrentDirectory at 0x38 (64-bit layout, the only one the app is built for).</summary>
    internal static string? ReadCurrentDirectory(int processId)
    {
        var process = OpenProcess(ProcessQueryInformation | ProcessVmRead, false, processId);
        if (process == IntPtr.Zero) return null;
        try
        {
            var info = new ProcessBasicInformation();
            if (NtQueryInformationProcess(
                    process, ProcessBasicInformationClass, ref info,
                    Marshal.SizeOf<ProcessBasicInformation>(), out _) != 0
                || info.PebBaseAddress == IntPtr.Zero
                || Read(info.PebBaseAddress + 0x20, IntPtr.Size) is not { } parameters
                || Read((IntPtr)BitConverter.ToInt64(parameters) + 0x38, 16) is not { } text)
                return null;
            var length = BitConverter.ToUInt16(text);
            if (length == 0 || Read((IntPtr)BitConverter.ToInt64(text, 8), length) is not { } path) return null;
            return Path.TrimEndingDirectorySeparator(System.Text.Encoding.Unicode.GetString(path));
        }
        finally
        {
            CloseHandle(process);
        }

        byte[]? Read(IntPtr address, int size)
        {
            var buffer = new byte[size];
            return ReadProcessMemory(process, address, buffer, size, out var read) && read == size ? buffer : null;
        }
    }
}
