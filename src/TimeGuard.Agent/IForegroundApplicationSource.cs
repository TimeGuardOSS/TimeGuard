namespace TimeGuard.Agent;

/// <summary>
/// Источник сведений о приложении на переднем плане текущей сессии. Windows-реализация
/// находится в Interop; в тестах подменяется fake-источником.
/// </summary>
public interface IForegroundApplicationSource
{
    /// <summary>Приложение на переднем плане или null, если переднего окна нет.</summary>
    ForegroundApplication? GetForegroundApplication();
}
