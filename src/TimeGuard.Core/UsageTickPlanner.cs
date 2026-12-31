namespace TimeGuard.Core;

/// <summary>
/// Чистое правило выбора учитываемого приложения и действия на тике.
/// Если отчёт агента свеж (не старше 15 секунд), решение принимается по переднему плану
/// и признаку блокировки экрана; иначе включается резервный режим — учитывается любое
/// запущенное обычное приложение в сессии ребёнка.
/// </summary>
public static class UsageTickPlanner
{
    /// <summary>Максимальный возраст отчёта агента; более старый отчёт считается молчанием.</summary>
    public static readonly TimeSpan DefaultAgentTimeout = TimeSpan.FromSeconds(15);

    private const int FirstNormalProcessId = 5;

    public static UsageTickPlan Plan(
        MonitoringSnapshot snapshot,
        AppRuleMatcher matcher,
        DateTimeOffset now,
        TimeSpan? agentTimeout = null)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(matcher);
        return Plan(snapshot, matcher.CreateResolver(snapshot.Processes), now, agentTimeout);
    }

    public static UsageTickPlan Plan(
        MonitoringSnapshot snapshot,
        ProcessStatusResolver resolver,
        DateTimeOffset now,
        TimeSpan? agentTimeout = null)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(resolver);

        var timeout = agentTimeout ?? DefaultAgentTimeout;
        if (timeout < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(agentTimeout),
                timeout,
                "Таймаут отчёта агента не может быть отрицательным.");
        }

        var monitoredSessionIds = MonitoredSessionPolicy.GetMonitoredSessionIds(snapshot.Sessions);
        if (monitoredSessionIds.Count == 0)
        {
            return Pause(UsagePauseReason.NoMonitoredSession);
        }

        var report = FindFreshReport(snapshot.AgentReports, monitoredSessionIds, now, timeout);
        if (report is not null)
        {
            return PlanFromAgentReport(report, resolver);
        }

        var running = GetCandidateProcesses(snapshot.Processes, monitoredSessionIds);
        return PlanFallback(running, resolver);
    }

    private static UsageTickPlan PlanFromAgentReport(
        AgentReport report,
        ProcessStatusResolver resolver)
    {
        if (report.ScreenLocked)
        {
            return Pause(UsagePauseReason.ScreenLocked);
        }

        if (string.IsNullOrWhiteSpace(report.ForegroundPath))
        {
            return Pause(UsagePauseReason.NoForegroundApp);
        }

        var sha256 = string.IsNullOrWhiteSpace(report.ForegroundSha256)
            ? null
            : report.ForegroundSha256;
        var resolved = report.ForegroundProcessId is { } processId
            ? resolver.ResolveProcess(
                processId,
                report.SessionId,
                report.ForegroundPath,
                sha256)
              ?? resolver.ResolveWithoutInheritance(report.ForegroundPath, sha256)
            : resolver.ResolveWithoutInheritance(report.ForegroundPath, sha256);
        var status = resolved.Status;
        return status switch
        {
            AppStatus.Normal => new UsageTickPlan(
                UsageTickAction.Consume,
                UsagePauseReason.None,
                report.ForegroundPath,
                sha256,
                AppStatus.Normal),
            AppStatus.Unlimited => new UsageTickPlan(
                UsageTickAction.Pause,
                UsagePauseReason.UnlimitedApp,
                report.ForegroundPath,
                sha256,
                AppStatus.Unlimited),
            AppStatus.Forbidden => new UsageTickPlan(
                UsageTickAction.Enforce,
                UsagePauseReason.None,
                report.ForegroundPath,
                sha256,
                AppStatus.Forbidden),
            _ => throw new InvalidOperationException($"Неизвестный статус приложения: {(int)status}."),
        };
    }

    private static UsageTickPlan PlanFallback(
        IReadOnlyList<RunningProcess> running,
        ProcessStatusResolver resolver)
    {
        RunningProcess? forbidden = null;
        RunningProcess? normal = null;
        RunningProcess? unlimited = null;

        // Детерминированный выбор при нескольких запущенных приложениях: сначала запущенное
        // раньше, при равенстве — с меньшим PID.
        foreach (var process in running
                     .OrderBy(process => process.StartTime ?? DateTimeOffset.MaxValue)
                     .ThenBy(process => process.ProcessId))
        {
            var status = resolver.Resolve(process).Status;
            switch (status)
            {
                case AppStatus.Forbidden when forbidden is null:
                    forbidden = process;
                    break;
                case AppStatus.Normal when normal is null:
                    normal = process;
                    break;
                case AppStatus.Unlimited when unlimited is null:
                    unlimited = process;
                    break;
            }
        }

        if (forbidden is not null)
        {
            return CreateProcessPlan(forbidden, AppStatus.Forbidden, UsageTickAction.Enforce, UsagePauseReason.None);
        }

        if (normal is not null)
        {
            return CreateProcessPlan(normal, AppStatus.Normal, UsageTickAction.Consume, UsagePauseReason.None);
        }

        if (unlimited is not null)
        {
            return CreateProcessPlan(
                unlimited,
                AppStatus.Unlimited,
                UsageTickAction.Pause,
                UsagePauseReason.UnlimitedApp);
        }

        return Pause(UsagePauseReason.NoAccountedApp);
    }

    private static UsageTickPlan CreateProcessPlan(
        RunningProcess process,
        AppStatus status,
        UsageTickAction action,
        UsagePauseReason pauseReason) =>
        new(
            action,
            pauseReason,
            process.ExecutablePath,
            string.IsNullOrWhiteSpace(process.Sha256) ? null : process.Sha256,
            status);

    private static AgentReport? FindFreshReport(
        IReadOnlyList<AgentReport> reports,
        IReadOnlySet<int> monitoredSessionIds,
        DateTimeOffset now,
        TimeSpan maxAge)
    {
        AgentReport? best = null;
        foreach (var report in reports)
        {
            if (report is null || !monitoredSessionIds.Contains(report.SessionId))
            {
                continue;
            }

            var age = now - report.ReceivedAt;
            if (age < TimeSpan.Zero || age > maxAge)
            {
                continue;
            }

            if (best is null || report.ReceivedAt > best.ReceivedAt)
            {
                best = report;
            }
        }

        return best;
    }

    private static List<RunningProcess> GetCandidateProcesses(
        IReadOnlyList<RunningProcess> processes,
        IReadOnlySet<int> monitoredSessionIds)
    {
        var result = new List<RunningProcess>();
        foreach (var process in processes)
        {
            if (process is null
                || process.ProcessId < FirstNormalProcessId
                || !monitoredSessionIds.Contains(process.SessionId)
                || string.IsNullOrWhiteSpace(process.ExecutablePath)
                || SystemProcessPolicy.IsSystemProcess(process))
            {
                continue;
            }

            result.Add(process);
        }

        return result;
    }

    private static UsageTickPlan Pause(UsagePauseReason reason) =>
        new(UsageTickAction.Pause, reason, null, null, null);
}
