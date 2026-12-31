namespace TimeGuard.Service.Monitoring;

/// <summary>
/// Источник сведений о приложении на переднем плане для указанной сессии.
/// Используется агентом в сессии ребёнка; вне Windows подменяется в тестах.
/// </summary>
public interface IForegroundAppProvider
{
    /// <summary>
    /// Возвращает приложение на переднем плане в сессии <paramref name="sessionId"/>
    /// или null, если переднего окна нет либо сессия недоступна вызывающему процессу.
    /// </summary>
    ForegroundAppInfo? GetForegroundApp(int sessionId);
}
