namespace TimeGuard.Service.Monitoring;

/// <summary>
/// Изолированный доступ к снимку процессов Windows. Позволяет тестировать
/// <see cref="WindowsProcessSnapshotProvider"/> без Windows API.
/// </summary>
internal interface IWindowsProcessSnapshotApi
{
    /// <summary>
    /// Возвращает процессы только из сессий <paramref name="monitoredSessionIds"/>.
    /// Остальные сессии должны отсекаться до запроса пути и владельца процесса.
    /// </summary>
    IReadOnlyList<WindowsProcessRecord> GetRunningProcesses(IReadOnlySet<int> monitoredSessionIds);

    /// <summary>
    /// Облегчённый запрос: только PID, родитель, сессия и путь к .exe без времени
    /// запуска и владельца (не открывает токен процесса и не читает SID/LSA).
    /// </summary>
    IReadOnlyList<WindowsProcessRecord> GetRunningProcessPaths(IReadOnlySet<int> monitoredSessionIds);
}
