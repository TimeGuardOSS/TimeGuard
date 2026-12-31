using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using TimeGuard.Windows;

namespace TimeGuard.Service.Monitoring;

/// <summary>
/// P/Invoke для перечисления процессов Windows через Toolhelp32: PID, родитель и
/// ID сессии. Требует проверки на Windows VM (права SYSTEM, защищённые процессы).
/// </summary>
[SupportedOSPlatform("windows")]
internal static class WindowsProcessNativeMethods
{
    private const uint Th32csSnapProcess = 0x00000002;
    private static readonly IntPtr InvalidHandleValue = new(-1);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ProcessEntry32
    {
        public uint Size;
        public uint Usage;
        public uint ProcessId;
        public IntPtr DefaultHeapId;
        public uint ModuleId;
        public uint Threads;
        public uint ParentProcessId;
        public int PriorityClassBase;
        public uint Flags;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string ExeFile;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint processId);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Process32FirstW(IntPtr snapshot, ref ProcessEntry32 entry);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Process32NextW(IntPtr snapshot, ref ProcessEntry32 entry);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr handle);

    /// <summary>Перечисляет процессы через Toolhelp32 с их PID, родителем и ID сессии.</summary>
    public static IReadOnlyList<WindowsProcessDescriptor> EnumerateProcesses()
    {
        var result = new List<WindowsProcessDescriptor>();
        var snapshot = CreateToolhelp32Snapshot(Th32csSnapProcess, 0);
        if (snapshot == InvalidHandleValue || snapshot == IntPtr.Zero)
        {
            return result;
        }

        try
        {
            var entry = new ProcessEntry32
            {
                Size = (uint)Marshal.SizeOf<ProcessEntry32>(),
                ExeFile = string.Empty,
            };

            if (!Process32FirstW(snapshot, ref entry))
            {
                return result;
            }

            do
            {
                var processId = unchecked((int)entry.ProcessId);
                var parentProcessId = unchecked((int)entry.ParentProcessId);
                if (processId <= 0
                    || !WindowsSessionNativeMethods.TryProcessIdToSessionId(processId, out var sessionId))
                {
                    continue;
                }

                result.Add(new WindowsProcessDescriptor(processId, parentProcessId, sessionId));
            }
            while (Process32NextW(snapshot, ref entry));
        }
        finally
        {
            CloseHandle(snapshot);
        }

        return result;
    }
}
