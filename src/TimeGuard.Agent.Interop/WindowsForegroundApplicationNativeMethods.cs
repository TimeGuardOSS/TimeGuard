using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace TimeGuard.Agent.Interop;

/// <summary>
/// P/Invoke для определения процесса переднего окна и пути к его исполняемому файлу.
/// Работает в сессии вызывающего процесса (агент в сессии ребёнка).
/// Требует проверки на Windows VM (включая свёрнутые окна и разные сессии).
/// </summary>
[SupportedOSPlatform("windows")]
internal static class WindowsForegroundApplicationNativeMethods
{
    private const uint ProcessQueryLimitedInformation = 0x1000;

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(
        uint desiredAccess,
        [MarshalAs(UnmanagedType.Bool)] bool inheritHandle,
        uint processId);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryFullProcessImageNameW(
        IntPtr process,
        uint flags,
        System.Text.StringBuilder exeName,
        ref uint size);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr handle);

    /// <summary>PID процесса переднего окна или null, если окно не найдено.</summary>
    public static int? GetForegroundProcessId()
    {
        var window = GetForegroundWindow();
        if (window == IntPtr.Zero)
        {
            return null;
        }

        if (GetWindowThreadProcessId(window, out var processId) == 0
            || processId == 0
            || processId > int.MaxValue)
        {
            return null;
        }

        return (int)processId;
    }

    /// <summary>Полный путь к .exe процесса или null, если он недоступен.</summary>
    public static string? TryGetProcessPath(int processId)
    {
        if (processId <= 0)
        {
            return null;
        }

        var handle = OpenProcess(ProcessQueryLimitedInformation, false, unchecked((uint)processId));
        if (handle == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            var buffer = new System.Text.StringBuilder(32_768);
            var size = (uint)buffer.Capacity;
            if (!QueryFullProcessImageNameW(handle, 0, buffer, ref size) || size == 0)
            {
                return null;
            }

            return buffer.ToString(0, checked((int)size));
        }
        finally
        {
            CloseHandle(handle);
        }
    }
}
