namespace TimeGuard.Service.Monitoring;

/// <summary>
/// Источник признака блокировки экрана (рабочего стола) в указанной сессии.
/// </summary>
public interface IScreenLockProvider
{
    /// <summary>Возвращает true, если экран сессии заблокирован или сессия неактивна.</summary>
    bool IsScreenLocked(int sessionId);
}
