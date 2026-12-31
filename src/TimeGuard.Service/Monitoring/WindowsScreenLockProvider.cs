using System.Runtime.Versioning;
using Microsoft.Extensions.Logging;
using TimeGuard.Service.Logging;
using TimeGuard.Windows;

namespace TimeGuard.Service.Monitoring;

/// <summary>
/// Windows-реализация признака блокировки экрана: сессия неактивна или
/// WTSSessionInfoEx сообщает состояние WTS_SESSIONSTATE_LOCK. При невозможности
/// запросить состояние считается, что экран заблокирован (учёт приостанавливается).
/// Требует проверки на Windows VM (включая Win+L и переключение пользователя).
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsScreenLockProvider : IScreenLockProvider
{
    private readonly IWindowsSessionLockApi _api;
    private readonly ILogger<WindowsScreenLockProvider>? _logger;
    private readonly LogThrottle _logThrottle;

    public WindowsScreenLockProvider(ILogger<WindowsScreenLockProvider>? logger = null)
        : this(new WindowsSessionLockApi(), logger)
    {
    }

    internal WindowsScreenLockProvider(
        IWindowsSessionLockApi api,
        ILogger<WindowsScreenLockProvider>? logger = null,
        TimeProvider? timeProvider = null,
        TimeSpan? warningInterval = null)
    {
        _api = api ?? throw new ArgumentNullException(nameof(api));
        _logger = logger;
        _logThrottle = new LogThrottle(warningInterval, timeProvider);
    }

    public bool IsScreenLocked(int sessionId)
    {
        if (sessionId <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(sessionId), sessionId, "Идентификатор сессии должен быть положительным.");
        }

        var state = _api.Query(sessionId);
        if (state is null)
        {
            if (_logger is not null && _logThrottle.ShouldLog($"session:{sessionId}"))
            {
                _logger.LogWarning(
                    "Не удалось определить состояние сессии {SessionId}; экран считается заблокированным.",
                    sessionId);
            }

            return true;
        }

        if (state.Value.SessionState != WindowsSessionNativeMethods.WtsActive)
        {
            return true;
        }

        return state.Value.SessionFlags != WindowsSessionNativeMethods.WtsSessionStateUnlock;
    }
}
