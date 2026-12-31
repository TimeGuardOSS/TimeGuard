namespace TimeGuard.Core;

/// <summary>Полный снимок мониторинга за один тик: сессии, процессы и отчёты агента.</summary>
public sealed record MonitoringSnapshot
{
    public MonitoringSnapshot(
        IReadOnlyList<UserSessionInfo> sessions,
        IReadOnlyList<RunningProcess> processes,
        IReadOnlyList<AgentReport>? agentReports = null)
    {
        Sessions = sessions ?? throw new ArgumentNullException(nameof(sessions));
        Processes = processes ?? throw new ArgumentNullException(nameof(processes));
        AgentReports = agentReports ?? [];
    }

    public IReadOnlyList<UserSessionInfo> Sessions { get; }

    public IReadOnlyList<RunningProcess> Processes { get; }

    public IReadOnlyList<AgentReport> AgentReports { get; }
}
