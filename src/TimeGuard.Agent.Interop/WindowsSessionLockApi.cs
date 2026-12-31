using System.Runtime.Versioning;
using TimeGuard.Windows;

namespace TimeGuard.Agent.Interop;

/// <summary>
/// Windows-реализация запроса текущей сессии и её блокировки через WTS API.
/// Требует проверки на Windows VM.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class WindowsSessionLockApi : IWindowsSessionLockApi
{
    public int? GetCurrentSessionId() => WindowsSessionNativeMethods.GetCurrentSessionId();

    public WindowsSessionLockState? Query(int sessionId)
    {
        if (sessionId <= 0
            || !WindowsSessionNativeMethods.TryQuerySessionLockState(sessionId, out var state))
        {
            return null;
        }

        return state;
    }
}
