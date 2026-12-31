namespace TimeGuard.Agent;

/// <summary>
/// Источник признака блокировки экрана текущей сессии. Windows-реализация
/// находится в Interop; в тестах подменяется fake-источником.
/// </summary>
public interface IScreenLockSource
{
    /// <summary>Возвращает true, если экран заблокирован или сессия неактивна.</summary>
    bool IsScreenLocked();
}
