using TimeGuard.Core;

namespace TimeGuard.Service.Monitoring;

/// <summary>
/// Фильтрация процессов по сессиям ребёнка: в результат попадают только процессы,
/// чей <see cref="RunningProcess.SessionId"/> входит в множество отслеживаемых сессий.
/// Порядок процессов сохраняется; пустые элементы снимка пропускаются.
/// </summary>
public static class MonitoredProcessFilter
{
    /// <summary>
    /// Оставляет процессы только из сессий ребёнка, определённых по списку сессий
    /// через <see cref="MonitoredSessionPolicy"/>.
    /// </summary>
    public static IReadOnlyList<RunningProcess> Filter(
        IReadOnlyList<RunningProcess> processes,
        IReadOnlyList<UserSessionInfo> sessions)
    {
        ArgumentNullException.ThrowIfNull(processes);
        ArgumentNullException.ThrowIfNull(sessions);

        return Filter(processes, MonitoredSessionPolicy.GetMonitoredSessionIds(sessions));
    }

    /// <summary>Оставляет процессы только из переданного множества сессий.</summary>
    public static IReadOnlyList<RunningProcess> Filter(
        IReadOnlyList<RunningProcess> processes,
        IReadOnlySet<int> monitoredSessionIds)
    {
        ArgumentNullException.ThrowIfNull(processes);
        ArgumentNullException.ThrowIfNull(monitoredSessionIds);

        if (processes.Count == 0 || monitoredSessionIds.Count == 0)
        {
            return [];
        }

        var result = new List<RunningProcess>();
        foreach (var process in processes)
        {
            if (process is not null && monitoredSessionIds.Contains(process.SessionId))
            {
                result.Add(process);
            }
        }

        return result;
    }
}
