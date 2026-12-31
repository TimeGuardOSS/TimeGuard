using TimeGuard.Core;
using TimeGuard.Service.Configuration;
using TimeGuard.Service.Monitoring;
using TimeGuard.Windows;

namespace TimeGuard.Service.Tests.Monitoring;

internal sealed class FakeSettingsService : ISettingsService
{
    private TimeGuardSettings _settings = TimeGuardSettings.CreateDefault();

    public TimeGuardSettings Settings
    {
        get => _settings;
        set
        {
            _settings = value;
            Revision++;
        }
    }

    public long Revision { get; private set; }

    public int SnapshotCalls { get; private set; }

    public void Initialize(TimeGuardSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        Settings = settings.Clone();
    }

    public TimeGuardSettings GetSnapshot()
    {
        SnapshotCalls++;
        return Settings.Clone();
    }

    public IReadOnlyList<int> GetWarningThresholds() =>
        Settings.WarningThresholdMinutes is null ? [] : [.. Settings.WarningThresholdMinutes];

    public TimeGuardSettings Update(Action<TimeGuardSettings> mutate)
    {
        ArgumentNullException.ThrowIfNull(mutate);
        var candidate = Settings.Clone();
        mutate(candidate);
        candidate.Validate();
        Settings = candidate;
        return Settings.Clone();
    }
}

internal sealed class FakeUserSessionProvider : IUserSessionProvider
{
    public IReadOnlyList<UserSessionInfo> Sessions { get; set; } = [];

    public Func<IReadOnlyList<UserSessionInfo>>? Handler { get; set; }

    public int Calls { get; private set; }

    public IReadOnlyList<UserSessionInfo> GetSessions()
    {
        Calls++;
        return Handler is null ? Sessions : Handler();
    }
}

internal sealed class FakeProcessSnapshotProvider : IProcessSnapshotProvider, IProcessPathProvider
{
    public IReadOnlyList<RunningProcess> Processes { get; set; } = [];

    public Func<IReadOnlySet<int>, IReadOnlyList<RunningProcess>>? Handler { get; set; }

    public List<IReadOnlySet<int>> Requests { get; } = [];

    public int PathCalls { get; private set; }

    public IReadOnlyList<RunningProcess> GetProcesses(IReadOnlySet<int> monitoredSessionIds)
    {
        Requests.Add(new HashSet<int>(monitoredSessionIds));
        return Handler is null ? Processes : Handler(monitoredSessionIds);
    }

    public IReadOnlyList<RunningProcess> GetProcessPaths(IReadOnlySet<int> monitoredSessionIds)
    {
        PathCalls++;
        return GetProcesses(monitoredSessionIds);
    }
}

internal sealed class FakeForegroundAppProvider : IForegroundAppProvider
{
    public Dictionary<int, ForegroundAppInfo?> Apps { get; } = new();

    public List<int> Requests { get; } = [];

    public ForegroundAppInfo? GetForegroundApp(int sessionId)
    {
        Requests.Add(sessionId);
        return Apps.GetValueOrDefault(sessionId);
    }
}

internal sealed class FakeScreenLockProvider : IScreenLockProvider
{
    public Dictionary<int, bool> Locked { get; } = new();

    public List<int> Requests { get; } = [];

    public bool IsScreenLocked(int sessionId)
    {
        Requests.Add(sessionId);
        return Locked.GetValueOrDefault(sessionId);
    }
}

internal sealed class MonitoringFixedTimeProvider : TimeProvider
{
    public DateTimeOffset UtcNow { get; set; } = new(2026, 12, 25, 10, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() => UtcNow;

    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
}

internal sealed class FakeWindowsSessionApi : IWindowsSessionApi
{
    public IReadOnlyList<RawWindowsSession> Sessions { get; set; } = [];

    public Dictionary<int, WindowsSessionAccount?> Accounts { get; } = new();

    public List<int> AccountRequests { get; } = [];

    public IReadOnlyList<RawWindowsSession> EnumerateSessions() => Sessions;

    public WindowsSessionAccount? TryGetAccount(int sessionId)
    {
        AccountRequests.Add(sessionId);
        return Accounts.GetValueOrDefault(sessionId);
    }
}

internal sealed class FakeWindowsProcessSnapshotApi : IWindowsProcessSnapshotApi
{
    public IReadOnlyList<WindowsProcessRecord> Records { get; set; } = [];

    public IReadOnlyList<WindowsProcessRecord> PathRecords { get; set; } = [];

    public List<IReadOnlySet<int>> Requests { get; } = [];

    public List<IReadOnlySet<int>> PathRequests { get; } = [];

    public IReadOnlyList<WindowsProcessRecord> GetRunningProcesses(IReadOnlySet<int> monitoredSessionIds)
    {
        Requests.Add(new HashSet<int>(monitoredSessionIds));
        return Records;
    }

    public IReadOnlyList<WindowsProcessRecord> GetRunningProcessPaths(IReadOnlySet<int> monitoredSessionIds)
    {
        PathRequests.Add(new HashSet<int>(monitoredSessionIds));
        return PathRecords;
    }
}

internal sealed class FakeWindowsForegroundApi : IWindowsForegroundApi
{
    public int CurrentSessionId { get; set; } = 1;

    public int? ForegroundProcessId { get; set; } = 42;

    public string? ProcessPath { get; set; } = @"C:\Games\game.exe";

    public int ForegroundCalls { get; private set; }

    public List<int> PathRequests { get; } = [];

    public int? GetForegroundProcessId()
    {
        ForegroundCalls++;
        return ForegroundProcessId;
    }

    public string? TryGetProcessPath(int processId)
    {
        PathRequests.Add(processId);
        return ProcessPath;
    }
}

internal sealed class FakeWindowsSessionLockApi : IWindowsSessionLockApi
{
    public WindowsSessionLockState? Result { get; set; }

    public List<int> Requests { get; } = [];

    public WindowsSessionLockState? Query(int sessionId)
    {
        Requests.Add(sessionId);
        return Result;
    }
}
