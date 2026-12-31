namespace TimeGuard.Core;

/// <summary>Причина паузы в учёте времени на тике.</summary>
public enum UsagePauseReason
{
    /// <summary>Паузы нет.</summary>
    None = 0,

    /// <summary>Нет интерактивной сессии обычного пользователя.</summary>
    NoMonitoredSession = 1,

    /// <summary>Агент сообщил о заблокированном экране.</summary>
    ScreenLocked = 2,

    /// <summary>Агент не сообщил приложение на переднем плане.</summary>
    NoForegroundApp = 3,

    /// <summary>На переднем плане (или в резервном режиме) только безлимитное приложение.</summary>
    UnlimitedApp = 4,

    /// <summary>Нет запущенных учитываемых приложений.</summary>
    NoAccountedApp = 5,
}
