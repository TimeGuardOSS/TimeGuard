using TimeGuard.Core;

namespace TimeGuard.Service.Monitoring;

/// <summary>
/// Источник снимка запущенных процессов. Возвращает только процессы, принадлежащие
/// сессиям из переданного набора (сессиям ребёнка); остальные не должны попадать в результат.
/// </summary>
public interface IProcessSnapshotProvider
{
    IReadOnlyList<RunningProcess> GetProcesses(IReadOnlySet<int> monitoredSessionIds);
}
