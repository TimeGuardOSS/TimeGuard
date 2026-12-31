namespace TimeGuard.Agent.Interop;

/// <summary>
/// Изолированный доступ к переднему окну Windows и пути его процесса.
/// Позволяет проверять <see cref="WindowsForegroundApplicationSource"/> без Windows API.
/// </summary>
internal interface IWindowsForegroundApplicationApi
{
    /// <summary>PID процесса переднего окна или null, если окно не найдено.</summary>
    int? GetForegroundProcessId();

    /// <summary>Полный путь к .exe процесса или null, если он недоступен.</summary>
    string? TryGetProcessPath(int processId);
}
