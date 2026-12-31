using System.Runtime.Versioning;
using TimeGuard.Windows;

namespace TimeGuard.Agent.Interop;

/// <summary>
/// Windows-реализация признака блокировки экрана текущей сессии. Экран считается
/// заблокированным, если сессия неактивна, флаг не равен WTS_SESSIONSTATE_UNLOCK
/// или состояние запросить не удалось (консервативно приостанавливаем учёт).
/// Проверено на Windows VM (Win+L через LockWorkStation и разблокировка через
/// переподключение RDP); отключение RDP и переключение пользователя не проверялись.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsScreenLockSource : IScreenLockSource
{
    private readonly IWindowsSessionLockApi _api;

    public WindowsScreenLockSource()
        : this(new WindowsSessionLockApi())
    {
    }

    internal WindowsScreenLockSource(IWindowsSessionLockApi api)
    {
        _api = api ?? throw new ArgumentNullException(nameof(api));
    }

    public bool IsScreenLocked()
    {
        var sessionId = _api.GetCurrentSessionId();
        if (sessionId is null or <= 0)
        {
            return true;
        }

        var state = _api.Query(sessionId.Value);
        if (state is null)
        {
            return true;
        }

        return state.Value.SessionState != WindowsSessionNativeMethods.WtsActive
               || state.Value.SessionFlags != WindowsSessionNativeMethods.WtsSessionStateUnlock;
    }
}
