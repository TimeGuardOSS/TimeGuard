using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using TimeGuard.Windows;

namespace TimeGuard.Service.Enforcement;

/// <summary>
/// P/Invoke для перечисления и мягкого закрытия окон Windows: EnumWindows,
/// GetWindowThreadProcessId, PostMessage(WM_CLOSE) и определение сессии процесса
/// через ProcessIdToSessionId. PostMessage не блокирует вызывающий поток.
/// Требует проверки на Windows VM (права LocalSystem, сессии).
/// </summary>
[SupportedOSPlatform("windows")]
internal static class WindowsWindowNativeMethods
{
    private const uint WmClose = 0x0010;

    private delegate bool EnumWindowsProc(IntPtr window, IntPtr parameter);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr parameter);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessageW(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

    /// <summary>Возвращает дескрипторы всех верхнеуровневых окон текущего рабочего стола.</summary>
    public static IReadOnlyList<IntPtr> EnumerateTopLevelWindows()
    {
        var result = new List<IntPtr>();
        EnumWindows((window, _) =>
        {
            if (window != IntPtr.Zero)
            {
                result.Add(window);
            }

            return true;
        }, IntPtr.Zero);
        return result;
    }

    /// <summary>PID процесса, которому принадлежит окно, или 0, если определить не удалось.</summary>
    public static int GetWindowProcessId(IntPtr window)
    {
        if (window == IntPtr.Zero)
        {
            return 0;
        }

        if (GetWindowThreadProcessId(window, out var processId) == 0
            || processId == 0
            || processId > int.MaxValue)
        {
            return 0;
        }

        return (int)processId;
    }

    /// <summary>Неблокирующая отправка WM_CLOSE; при ошибке возвращает код Win32.</summary>
    public static bool TryPostCloseMessage(IntPtr window, out int errorCode)
    {
        errorCode = 0;
        if (window == IntPtr.Zero)
        {
            errorCode = 6; // ERROR_INVALID_HANDLE
            return false;
        }

        if (PostMessageW(window, WmClose, IntPtr.Zero, IntPtr.Zero))
        {
            return true;
        }

        errorCode = Marshal.GetLastWin32Error();
        return false;
    }

    /// <summary>Идентификатор сессии Windows для процесса; null, если запрос не удался.</summary>
    public static int? TryGetSessionId(int processId) =>
        WindowsSessionNativeMethods.TryProcessIdToSessionId(processId, out var sessionId)
            ? sessionId
            : null;
}
