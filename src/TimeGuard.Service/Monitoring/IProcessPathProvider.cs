using TimeGuard.Core;

namespace TimeGuard.Service.Monitoring;

/// <summary>
/// Облегчённый источник сведений о процессах для сопровождения агента: возвращает
/// PID, родителя, сессию, путь к исполняемому файлу и время запуска (если доступно)
/// без владельца процесса.
/// </summary>
public interface IProcessPathProvider
{
    IReadOnlyList<RunningProcess> GetProcessPaths(IReadOnlySet<int> monitoredSessionIds);
}
