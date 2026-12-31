namespace TimeGuard.Core;

/// <summary>
/// Чистые правила принуждения: запрещённые приложения закрываются всегда, обычные —
/// только при исчерпанном лимите, безлимитные не закрываются никогда. Учитываются
/// только процессы в сессиях ребёнка; процессы без известного пути игнорируются.
/// </summary>
public static class EnforcementPlanner
{
    private const int FirstNormalProcessId = 5;

    public static EnforcementPlan CreatePlan(
        MonitoringSnapshot snapshot,
        AppRuleMatcher matcher,
        bool isExhausted)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(matcher);
        return CreatePlan(snapshot, matcher.CreateResolver(snapshot.Processes), isExhausted);
    }

    public static EnforcementPlan CreatePlan(
        MonitoringSnapshot snapshot,
        ProcessStatusResolver resolver,
        bool isExhausted)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(resolver);

        var monitoredSessionIds = MonitoredSessionPolicy.GetMonitoredSessionIds(snapshot.Sessions);
        if (monitoredSessionIds.Count == 0)
        {
            return new EnforcementPlan([]);
        }

        var targets = new List<EnforcementTarget>();
        var seenProcessIds = new HashSet<int>();

        foreach (var process in snapshot.Processes)
        {
            if (process is null
                || process.ProcessId < FirstNormalProcessId
                || !monitoredSessionIds.Contains(process.SessionId)
                || string.IsNullOrWhiteSpace(process.ExecutablePath)
                || !seenProcessIds.Add(process.ProcessId))
            {
                continue;
            }

            var status = resolver.Resolve(process).Status;
            if (status == AppStatus.Forbidden)
            {
                targets.Add(new EnforcementTarget(process, status, EnforcementReason.ForbiddenApp));
            }
            else if (status == AppStatus.Normal && isExhausted)
            {
                targets.Add(new EnforcementTarget(process, status, EnforcementReason.LimitExhausted));
            }
        }

        targets.Sort((left, right) =>
        {
            var byReason = left.Reason.CompareTo(right.Reason);
            return byReason != 0
                ? byReason
                : left.Process.ProcessId.CompareTo(right.Process.ProcessId);
        });

        return new EnforcementPlan(targets);
    }
}
