using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using TimeGuard.Windows;

namespace TimeGuard.Service.Enforcement;

/// <summary>
/// P/Invoke для принудительного завершения процессов Windows: OpenProcess,
/// GetExitCodeProcess, GetProcessTimes, QueryFullProcessImageName, ProcessIdToSessionId,
/// TerminateProcess. Требует проверки на Windows VM (права SYSTEM, защищённые процессы,
/// отказ доступа). Все методы не ждут завершения процесса.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class WindowsProcessTerminationNativeMethods
{
    public const int ErrorAccessDenied = 5;
    public const int ErrorInvalidParameter = 87;

    private const uint ProcessTerminate = 0x0001;
    private const uint ProcessQueryLimitedInformation = 0x1000;
    private const uint StillActive = 259;

    [StructLayout(LayoutKind.Sequential)]
    private struct FileTime
    {
        public uint LowDateTime;
        public uint HighDateTime;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(
        uint desiredAccess,
        [MarshalAs(UnmanagedType.Bool)] bool inheritHandle,
        uint processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetExitCodeProcess(IntPtr process, out uint exitCode);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetProcessTimes(
        IntPtr process,
        out FileTime creationTime,
        out FileTime exitTime,
        out FileTime kernelTime,
        out FileTime userTime);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryFullProcessImageNameW(
        IntPtr process,
        uint flags,
        StringBuilder exeName,
        ref uint size);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool TerminateProcess(IntPtr process, uint exitCode);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr handle);

    public static IntPtr OpenForTermination(int processId, out int errorCode)
    {
        errorCode = 0;
        var handle = OpenProcess(
            ProcessTerminate | ProcessQueryLimitedInformation,
            false,
            unchecked((uint)processId));
        if (handle == IntPtr.Zero)
        {
            errorCode = Marshal.GetLastWin32Error();
        }

        return handle;
    }

    public static bool TryIsStillActive(IntPtr handle, out bool isActive)
    {
        isActive = false;
        if (!GetExitCodeProcess(handle, out var exitCode))
        {
            return false;
        }

        isActive = exitCode == StillActive;
        return true;
    }

    public static DateTimeOffset? TryGetStartTime(IntPtr handle)
    {
        if (!GetProcessTimes(handle, out var creation, out _, out _, out _))
        {
            return null;
        }

        var fileTime = ((long)creation.HighDateTime << 32) | creation.LowDateTime;
        if (fileTime <= 0)
        {
            return null;
        }

        try
        {
            return DateTimeOffset.FromFileTime(fileTime);
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    public static string? TryGetExecutablePath(IntPtr handle)
    {
        var buffer = new StringBuilder(32_768);
        var size = (uint)buffer.Capacity;
        if (!QueryFullProcessImageNameW(handle, 0, buffer, ref size) || size == 0)
        {
            return null;
        }

        return buffer.ToString(0, checked((int)size));
    }

    public static int GetSessionId(int processId) =>
        WindowsSessionNativeMethods.TryProcessIdToSessionId(processId, out var sessionId)
            ? sessionId
            : int.MinValue;

    public static bool TryTerminate(IntPtr handle, out int errorCode)
    {
        errorCode = 0;
        if (TerminateProcess(handle, 1))
        {
            return true;
        }

        errorCode = Marshal.GetLastWin32Error();
        return false;
    }

    public static void Close(IntPtr handle)
    {
        if (handle != IntPtr.Zero)
        {
            CloseHandle(handle);
        }
    }
}
