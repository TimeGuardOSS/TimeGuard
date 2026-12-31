using TimeGuard.Core;

namespace TimeGuard.Service.Monitoring;

/// <summary>
/// Формирует телеметрию одной сессии (отчёт агента): приложение на переднем плане,
/// признак блокировки экрана и время наблюдения. Не зависит от Windows API.
/// </summary>
public sealed class SessionTelemetryCollector
{
    private readonly IForegroundAppProvider _foregroundAppProvider;
    private readonly IScreenLockProvider _screenLockProvider;
    private readonly TimeProvider _timeProvider;

    public SessionTelemetryCollector(
        IForegroundAppProvider foregroundAppProvider,
        IScreenLockProvider screenLockProvider,
        TimeProvider? timeProvider = null)
    {
        _foregroundAppProvider = foregroundAppProvider
                                 ?? throw new ArgumentNullException(nameof(foregroundAppProvider));
        _screenLockProvider = screenLockProvider
                              ?? throw new ArgumentNullException(nameof(screenLockProvider));
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <summary>Снимает отчёт агента для указанной интерактивной сессии.</summary>
    public AgentReport Capture(int sessionId)
    {
        if (sessionId <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(sessionId), sessionId, "Идентификатор сессии должен быть положительным.");
        }

        var app = _foregroundAppProvider.GetForegroundApp(sessionId);
        var path = string.IsNullOrWhiteSpace(app?.ExecutablePath) ? null : app!.ExecutablePath;
        var sha256 = path is null || string.IsNullOrWhiteSpace(app?.Sha256) ? null : app!.Sha256;
        int? processId = path is not null && app?.ProcessId is > 0 ? app.ProcessId : null;
        var screenLocked = _screenLockProvider.IsScreenLocked(sessionId);

        return new AgentReport(
            sessionId,
            path,
            sha256,
            screenLocked,
            _timeProvider.GetUtcNow(),
            processId);
    }
}
