using System.Runtime.Versioning;

namespace TimeGuard.Service.Monitoring;

/// <summary>
/// Windows-реализация снимка процессов: перечисляет процессы и отсекает всё, что
/// не относится к сессиям ребёнка, до запроса пути и владельца. Сведения о процессах
/// кешируются по PID с проверкой времени запуска. Требует проверки на VM.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class WindowsProcessSnapshotApi : IWindowsProcessSnapshotApi
{
    private readonly WindowsProcessDetailsCache _detailsCache;

    public WindowsProcessSnapshotApi()
    {
        _detailsCache = new WindowsProcessDetailsCache(new WindowsProcessDetailsSource());
    }

    public IReadOnlyList<WindowsProcessRecord> GetRunningProcesses(IReadOnlySet<int> monitoredSessionIds)
    {
        ArgumentNullException.ThrowIfNull(monitoredSessionIds);

        var result = new List<WindowsProcessRecord>();
        if (monitoredSessionIds.Count == 0)
        {
            return result;
        }

        var descriptors = WindowsProcessNativeMethods.EnumerateProcesses();
        var activeProcessIds = new HashSet<int>();
        foreach (var descriptor in descriptors)
        {
            if (descriptor.ProcessId > 0)
            {
                activeProcessIds.Add(descriptor.ProcessId);
            }
        }

        _detailsCache.Prune(activeProcessIds);

        foreach (var descriptor in descriptors)
        {
            if (!monitoredSessionIds.Contains(descriptor.SessionId))
            {
                continue;
            }

            var details = _detailsCache.GetOrResolve(descriptor.ProcessId);
            result.Add(new WindowsProcessRecord(
                descriptor.ProcessId,
                descriptor.ParentProcessId,
                descriptor.SessionId,
                details.ExecutablePath,
                details.StartTime,
                details.Owner));
        }

        return result;
    }

    public IReadOnlyList<WindowsProcessRecord> GetRunningProcessPaths(
        IReadOnlySet<int> monitoredSessionIds)
    {
        ArgumentNullException.ThrowIfNull(monitoredSessionIds);

        var result = new List<WindowsProcessRecord>();
        if (monitoredSessionIds.Count == 0)
        {
            return result;
        }

        foreach (var descriptor in WindowsProcessNativeMethods.EnumerateProcesses())
        {
            if (!monitoredSessionIds.Contains(descriptor.SessionId))
            {
                continue;
            }

            var details = WindowsProcessDetailsNativeMethods.ResolveProcessPathAndStartTime(
                descriptor.ProcessId);
            result.Add(new WindowsProcessRecord(
                descriptor.ProcessId,
                descriptor.ParentProcessId,
                descriptor.SessionId,
                details.ExecutablePath,
                details.StartTime,
                Owner: null));
        }

        return result;
    }
}
