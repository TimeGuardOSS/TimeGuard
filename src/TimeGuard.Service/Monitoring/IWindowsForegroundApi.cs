namespace TimeGuard.Service.Monitoring;

/// <summary>
/// Изолированный доступ к переднему окну Windows и сессии текущего процесса.
/// Позволяет тестировать <see cref="WindowsForegroundAppProvider"/> без Windows API.
/// </summary>
internal interface IWindowsForegroundApi
{
    /// <summary>ID сессии, в которой выполняется текущий процесс.</summary>
    int CurrentSessionId { get; }

    /// <summary>PID процесса переднего окна или null, если окно не найдено.</summary>
    int? GetForegroundProcessId();

    /// <summary>Путь к исполняемому файлу процесса или null, если он недоступен.</summary>
    string? TryGetProcessPath(int processId);
}
