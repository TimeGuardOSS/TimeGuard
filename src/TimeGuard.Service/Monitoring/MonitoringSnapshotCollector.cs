using TimeGuard.Core;

namespace TimeGuard.Service.Monitoring;

/// <summary>
/// Собирает снимок мониторинга за один тик: перечисляет сессии, определяет сессии
/// ребёнка, запрашивает только их процессы и прикладывает отчёты агента по этим сессиям.
/// Не вызывает Windows API напрямую — все зависимости передаются через интерфейсы.
/// </summary>
public sealed class MonitoringSnapshotCollector
{
    private readonly IUserSessionProvider _userSessionProvider;
    private readonly IProcessSnapshotProvider _processSnapshotProvider;
    private readonly IAgentTelemetryStore? _agentTelemetryStore;

    public MonitoringSnapshotCollector(
        IUserSessionProvider userSessionProvider,
        IProcessSnapshotProvider processSnapshotProvider,
        IAgentTelemetryStore? agentTelemetryStore = null)
    {
        _userSessionProvider = userSessionProvider
                               ?? throw new ArgumentNullException(nameof(userSessionProvider));
        _processSnapshotProvider = processSnapshotProvider
                                   ?? throw new ArgumentNullException(nameof(processSnapshotProvider));
        _agentTelemetryStore = agentTelemetryStore;
    }

    /// <summary>
    /// Собирает снимок с отчётами из хранилища телеметрии (если оно задано);
    /// устаревшие отчёты в снимок не попадают.
    /// </summary>
    public MonitoringSnapshot Collect() =>
        Collect(_agentTelemetryStore?.GetFreshReports());

    /// <summary>
    /// Собирает снимок. Процессы фильтруются по сессиям ребёнка (администраторы,
    /// неинтерактивные сессии и сессия 0 исключаются); отчёты агента — по тем же сессиям.
    /// </summary>
    public MonitoringSnapshot Collect(IReadOnlyList<AgentReport>? agentReports)
    {
        var sessions = _userSessionProvider.GetSessions() ?? [];
        var monitoredSessionIds = MonitoredSessionPolicy.GetMonitoredSessionIds(sessions);

        IReadOnlyList<RunningProcess> processes;
        if (monitoredSessionIds.Count == 0)
        {
            processes = [];
        }
        else
        {
            var rawProcesses = _processSnapshotProvider.GetProcesses(monitoredSessionIds) ?? [];
            processes = MonitoredProcessFilter.Filter(rawProcesses, monitoredSessionIds);
        }

        var filteredReports = new List<AgentReport>();
        if (agentReports is not null)
        {
            foreach (var report in agentReports)
            {
                if (report is not null && monitoredSessionIds.Contains(report.SessionId))
                {
                    filteredReports.Add(report);
                }
            }
        }

        return new MonitoringSnapshot(sessions, processes, filteredReports);
    }
}
