namespace TimeGuard.Core;

/// <summary>
/// Формирует план закрытия дерева процессов по плану принуждения. Дочерние процессы
/// добавляются по <see cref="RunningProcess.ParentProcessId"/> в пределах сессии корня;
/// безлимитные процессы и их поддерево не затрагиваются. Циклы в снимке безопасны.
/// </summary>
public static class ProcessTreePlanner
{
    private const int FirstNormalProcessId = 5;

    public static ProcessClosurePlan CreatePlan(
        IReadOnlyList<RunningProcess> allProcesses,
        EnforcementPlan enforcementPlan,
        AppRuleMatcher matcher)
    {
        ArgumentNullException.ThrowIfNull(allProcesses);
        ArgumentNullException.ThrowIfNull(enforcementPlan);
        ArgumentNullException.ThrowIfNull(matcher);
        return CreatePlan(allProcesses, enforcementPlan, matcher.CreateResolver(allProcesses));
    }

    public static ProcessClosurePlan CreatePlan(
        IReadOnlyList<RunningProcess> allProcesses,
        EnforcementPlan enforcementPlan,
        ProcessStatusResolver resolver)
    {
        ArgumentNullException.ThrowIfNull(allProcesses);
        ArgumentNullException.ThrowIfNull(enforcementPlan);
        ArgumentNullException.ThrowIfNull(resolver);

        if (enforcementPlan.IsEmpty)
        {
            return new ProcessClosurePlan([]);
        }

        var byProcessId = new Dictionary<int, RunningProcess>();
        foreach (var process in allProcesses)
        {
            if (process is null || process.ProcessId < FirstNormalProcessId)
            {
                continue;
            }

            byProcessId.TryAdd(process.ProcessId, process);
        }

        var childrenByParent = new Dictionary<int, List<RunningProcess>>();
        foreach (var process in byProcessId.Values)
        {
            if (process.ParentProcessId < FirstNormalProcessId)
            {
                continue;
            }

            if (!childrenByParent.TryGetValue(process.ParentProcessId, out var children))
            {
                children = [];
                childrenByParent[process.ParentProcessId] = children;
            }

            children.Add(process);
        }

        foreach (var children in childrenByParent.Values)
        {
            children.Sort((left, right) => left.ProcessId.CompareTo(right.ProcessId));
        }

        var result = new List<RunningProcess>();
        var visited = new HashSet<int>();
        var queue = new Queue<RunningProcess>();

        foreach (var target in enforcementPlan.Targets)
        {
            var root = byProcessId.TryGetValue(target.Process.ProcessId, out var known)
                ? known
                : target.Process;
            if (root.ProcessId < FirstNormalProcessId
                || string.IsNullOrWhiteSpace(root.ExecutablePath)
                || resolver.Resolve(root).Status == AppStatus.Unlimited)
            {
                continue;
            }

            if (!visited.Add(root.ProcessId))
            {
                continue;
            }

            result.Add(root);
            queue.Enqueue(root);
        }

        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            if (!childrenByParent.TryGetValue(current.ProcessId, out var children))
            {
                continue;
            }

            foreach (var child in children)
            {
                if (visited.Contains(child.ProcessId)
                    || child.SessionId != current.SessionId
                    || string.IsNullOrWhiteSpace(child.ExecutablePath)
                    || resolver.Resolve(child).Status == AppStatus.Unlimited)
                {
                    continue;
                }

                visited.Add(child.ProcessId);
                result.Add(child);
                queue.Enqueue(child);
            }
        }

        return new ProcessClosurePlan(result);
    }
}
