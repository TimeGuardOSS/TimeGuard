using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace TimeGuard.Windows;

/// <summary>
/// Общий P/Invoke для WTS API и ProcessIdToSessionId: перечисление сессий,
/// получение токена пользователя, состояние блокировки сессии и номер сессии процесса.
/// Используется службой и агентом; требует проверки на Windows VM.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class WindowsSessionNativeMethods
{
    public const int WtsActive = 0;
    public const int WtsDisconnected = 4;

    /// <summary>Значение SessionFlags, означающее, что экран сессии не заблокирован.</summary>
    public const int WtsSessionStateUnlock = 1;

    private const int WtsSessionInfoExClass = 25;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WtsSessionInfo
    {
        public int SessionId;
        public IntPtr WinStationName;
        public int State;
    }

    [DllImport("wtsapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool WTSEnumerateSessionsW(
        IntPtr hServer,
        int reserved,
        int version,
        out IntPtr ppSessionInfo,
        out int pCount);

    [DllImport("wtsapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool WTSQueryUserToken(uint sessionId, out IntPtr phToken);

    [DllImport("wtsapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool WTSQuerySessionInformationW(
        IntPtr hServer,
        int sessionId,
        int wtsInfoClass,
        out IntPtr ppBuffer,
        out int pBytesReturned);

    [DllImport("wtsapi32.dll")]
    private static extern void WTSFreeMemory(IntPtr pMemory);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ProcessIdToSessionId(uint processId, out uint sessionId);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr hObject);

    /// <summary>Перечисляет сессии текущего сервера через WTSEnumerateSessionsW.</summary>
    public static IReadOnlyList<WindowsSessionInfo> EnumerateSessions()
    {
        var result = new List<WindowsSessionInfo>();
        if (!WTSEnumerateSessionsW(IntPtr.Zero, 0, 1, out var buffer, out var count)
            || buffer == IntPtr.Zero
            || count <= 0)
        {
            return result;
        }

        try
        {
            var size = Marshal.SizeOf<WtsSessionInfo>();
            for (var index = 0; index < count; index++)
            {
                var entry = Marshal.PtrToStructure<WtsSessionInfo>(
                    IntPtr.Add(buffer, index * size));
                var winStationName = Marshal.PtrToStringUni(entry.WinStationName) ?? string.Empty;
                result.Add(new WindowsSessionInfo(entry.SessionId, winStationName, entry.State));
            }
        }
        finally
        {
            WTSFreeMemory(buffer);
        }

        return result;
    }

    /// <summary>
    /// Получает первичный токен пользователя сессии. Требует привилегий LocalSystem
    /// (SE_TCB_NAME) и работает только для сессий с вошедшим пользователем.
    /// </summary>
    public static bool TryQueryUserToken(int sessionId, out IntPtr token)
    {
        token = IntPtr.Zero;
        return WTSQueryUserToken(unchecked((uint)sessionId), out token) && token != IntPtr.Zero;
    }

    public static void CloseTokenHandle(IntPtr token)
    {
        if (token != IntPtr.Zero)
        {
            CloseHandle(token);
        }
    }

    /// <summary>
    /// Возвращает ID сессии процесса через ProcessIdToSessionId; false, если
    /// процесс не задан, вызов не удался или номер не помещается в int.
    /// </summary>
    public static bool TryProcessIdToSessionId(int processId, out int sessionId)
    {
        sessionId = 0;
        if (processId <= 0
            || !ProcessIdToSessionId(unchecked((uint)processId), out var raw)
            || raw > int.MaxValue)
        {
            return false;
        }

        sessionId = (int)raw;
        return true;
    }

    /// <summary>ID текущей сессии Windows или null, если его не удалось определить.</summary>
    public static int? GetCurrentSessionId() =>
        TryProcessIdToSessionId(Environment.ProcessId, out var sessionId) && sessionId > 0
            ? sessionId
            : null;

    /// <summary>
    /// Запрашивает WTSSessionInfoEx и разбирает WTSINFOEX_LEVEL1_W: состояние сессии
    /// и флаг блокировки экрана. Смещения полей x64 проверены на Windows VM
    /// (Win+L через LockWorkStation и разблокировка).
    /// </summary>
    public static bool TryQuerySessionLockState(
        int sessionId,
        out WindowsSessionLockState state)
    {
        state = default;
        if (sessionId <= 0
            || !WTSQuerySessionInformationW(
                IntPtr.Zero,
                sessionId,
                WtsSessionInfoExClass,
                out var buffer,
                out var bytes)
            || buffer == IntPtr.Zero)
        {
            return false;
        }

        try
        {
            // WTSINFOEXW: DWORD Level, затем с выравниванием 8 на x64 идёт
            // WTSINFOEX_LEVEL1_W: SessionId (+8), SessionState (+12), SessionFlags (+16).
            const int minimumBytes = 20;
            if (bytes < minimumBytes)
            {
                return false;
            }

            var level = unchecked((uint)Marshal.ReadInt32(buffer, 0));
            if (level != 1)
            {
                return false;
            }

            state = new WindowsSessionLockState(
                SessionState: Marshal.ReadInt32(buffer, 12),
                SessionFlags: Marshal.ReadInt32(buffer, 16));
            return true;
        }
        finally
        {
            WTSFreeMemory(buffer);
        }
    }
}
