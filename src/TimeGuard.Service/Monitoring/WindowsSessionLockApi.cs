using System.Runtime.Versioning;
using TimeGuard.Windows;

namespace TimeGuard.Service.Monitoring;

/// <summary>
/// Windows-реализация запроса состояния сессии и блокировки экрана через
/// WTSQuerySessionInformation(WTSSessionInfoEx). Требует проверки на Windows VM.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class WindowsSessionLockApi : IWindowsSessionLockApi
{
    public WindowsSessionLockState? Query(int sessionId)
    {
        if (!WindowsSessionNativeMethods.TryQuerySessionLockState(sessionId, out var state))
        {
            return null;
        }

        return state;
    }
}
