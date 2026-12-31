using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace TimeGuard.Service.Monitoring;

/// <summary>
/// P/Invoke для определения переднего окна и его процесса.
/// Требует проверки на Windows VM: GetForegroundWindow возвращает окно только
/// текущей сессии вызывающего процесса.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class WindowsForegroundNativeMethods
{
    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

    /// <summary>PID процесса переднего окна или null, если окно не определено.</summary>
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
}
