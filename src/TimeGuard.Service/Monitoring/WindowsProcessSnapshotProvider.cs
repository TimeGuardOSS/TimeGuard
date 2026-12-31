using System.Runtime.Versioning;
using Microsoft.Extensions.Logging;
using TimeGuard.Core;

namespace TimeGuard.Service.Monitoring;

/// <summary>
/// Windows-реализация снимка процессов: нормализует записи, убирает дубликаты PID,
/// сортирует по PID и оставляет только процессы сессий ребёнка. Также поддерживает
/// облегчённый запрос путей и времени запуска для сопровождения агента. Требует проверки
/// на VM.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsProcessSnapshotProvider : IProcessSnapshotProvider, IProcessPathProvider
{
    private readonly IWindowsProcessSnapshotApi _api;
    private readonly ILogger<WindowsProcessSnapshotProvider>? _logger;

    public WindowsProcessSnapshotProvider(ILogger<WindowsProcessSnapshotProvider>? logger = null)
        : this(new WindowsProcessSnapshotApi(), logger)
    {
    }

    internal WindowsProcessSnapshotProvider(
        IWindowsProcessSnapshotApi api,
        ILogger<WindowsProcessSnapshotProvider>? logger = null)
    {
        _api = api ?? throw new ArgumentNullException(nameof(api));
        _logger = logger;
    }

    public IReadOnlyList<RunningProcess> GetProcesses(IReadOnlySet<int> monitoredSessionIds)
    {
        ArgumentNullException.ThrowIfNull(monitoredSessionIds);

        if (monitoredSessionIds.Count == 0)
        {
            return [];
        }

        return BuildProcesses(_api.GetRunningProcesses(monitoredSessionIds), monitoredSessionIds);
    }

    public IReadOnlyList<RunningProcess> GetProcessPaths(IReadOnlySet<int> monitoredSessionIds)
    {
        ArgumentNullException.ThrowIfNull(monitoredSessionIds);

        if (monitoredSessionIds.Count == 0)
        {
            return [];
        }

        return BuildProcesses(_api.GetRunningProcessPaths(monitoredSessionIds), monitoredSessionIds);
    }

    private IReadOnlyList<RunningProcess> BuildProcesses(
        IReadOnlyList<WindowsProcessRecord>? records,
        IReadOnlySet<int> monitoredSessionIds)
    {
        records ??= [];
        var processes = new List<RunningProcess>(records.Count);
        var seenProcessIds = new HashSet<int>();

        foreach (var record in records)
        {
            if (record is null
                || record.ProcessId <= 0
                || !seenProcessIds.Add(record.ProcessId))
            {
                continue;
            }

            processes.Add(new RunningProcess(
                record.ProcessId,
                record.ParentProcessId,
                record.SessionId,
                record.ExecutablePath,
                record.StartTime,
                Sha256: null,
                Owner: record.Owner));
        }

        var filtered = MonitoredProcessFilter.Filter(processes, monitoredSessionIds);
        var result = new List<RunningProcess>(filtered);
        result.Sort((left, right) => left.ProcessId.CompareTo(right.ProcessId));

        if (records.Count > processes.Count)
        {
            _logger?.LogDebug(
                "Снимок процессов: пропущено некорректных записей: {SkippedCount}.",
                records.Count - processes.Count);
        }

        return result;
    }
}
