using TimeGuard.Agent;
using TimeGuard.Agent.Interop;
using TimeGuard.Ipc.Contracts;
using TimeGuard.Windows;

namespace TimeGuard.Agent.Tests;

internal static class AgentTestData
{
    public static DateTimeOffset Now => new(2026, 12, 26, 10, 0, 0, TimeSpan.Zero);

    public static IpcStatusSnapshot CreateStatus(
        string logicalDay = "2026-12-26",
        long limitMs = 180 * 60_000L,
        long remainingMs = 600_000,
        bool isExhausted = false,
        IReadOnlyList<int>? thresholds = null) =>
        new()
        {
            Settings = new IpcSettingsSnapshot
            {
                ResetHour = 4,
                SystemRoot = @"C:\Windows",
                WarningThresholdMinutes = thresholds is null ? [10, 5, 1] : [.. thresholds],
            },
            Accounting = new IpcAccountingSnapshot
            {
                LogicalDay = logicalDay,
                LimitMs = limitMs,
                RemainingMs = remainingMs,
                SpentMs = Math.Max(0, limitMs - remainingMs),
                IsExhausted = isExhausted,
            },
        };

    public static IpcResponse OkStatus(
        string logicalDay = "2026-12-26",
        long limitMs = 180 * 60_000L,
        long remainingMs = 600_000,
        bool isExhausted = false,
        IReadOnlyList<int>? thresholds = null) =>
        IpcResponse.Ok(CreateStatus(logicalDay, limitMs, remainingMs, isExhausted, thresholds));

    public static IpcStatusSummarySnapshot CreateSummary(
        string logicalDay = "2026-12-26",
        long limitMs = 180 * 60_000L,
        long remainingMs = 600_000,
        bool isExhausted = false,
        IReadOnlyList<int>? thresholds = null) =>
        new()
        {
            Accounting = new IpcAccountingSummarySnapshot
            {
                LogicalDay = logicalDay,
                LimitMs = limitMs,
                RemainingMs = remainingMs,
                SpentMs = Math.Max(0, limitMs - remainingMs),
                IsExhausted = isExhausted,
            },
            WarningThresholdMinutes = thresholds is null ? [10, 5, 1] : [.. thresholds],
        };

    public static IpcResponse OkSummary(
        string logicalDay = "2026-12-26",
        long limitMs = 180 * 60_000L,
        long remainingMs = 600_000,
        bool isExhausted = false,
        IReadOnlyList<int>? thresholds = null) =>
        IpcResponse.OkSummary(CreateSummary(logicalDay, limitMs, remainingMs, isExhausted, thresholds));
}

internal sealed class FakeAgentServiceTransport : IAgentServiceTransport
{
    public List<IpcRequest> Requests { get; } = [];

    public List<CancellationToken> Tokens { get; } = [];

    public Func<IpcRequest, IpcResponse>? Handler { get; set; }

    public Task<IpcResponse> SendAsync(
        IpcRequest request,
        CancellationToken cancellationToken = default)
    {
        Requests.Add(request);
        Tokens.Add(cancellationToken);
        return Task.FromResult(Handler?.Invoke(request) ?? IpcResponse.Accepted());
    }
}

internal sealed class FakeAgentServiceClient : IAgentServiceClient
{
    public List<AgentTelemetryRequest> TelemetryRequests { get; } = [];

    public int StatusCalls { get; private set; }

    public int SummaryCalls { get; private set; }

    public Func<AgentTelemetryRequest, CancellationToken, Task<IpcResponse>> TelemetryHandler { get; set; } =
        static (_, _) => Task.FromResult(IpcResponse.Accepted());

    public Func<CancellationToken, Task<IpcResponse>> StatusHandler { get; set; } =
        static _ => Task.FromResult(AgentTestData.OkStatus());

    public Func<CancellationToken, Task<IpcResponse>> SummaryHandler { get; set; } =
        static _ => Task.FromResult(AgentTestData.OkSummary());

    public Task<IpcResponse> GetStatusAsync(CancellationToken cancellationToken = default)
    {
        StatusCalls++;
        return StatusHandler(cancellationToken);
    }

    public Task<IpcResponse> GetStatusSummaryAsync(CancellationToken cancellationToken = default)
    {
        SummaryCalls++;
        return SummaryHandler(cancellationToken);
    }

    public Task<IpcResponse> SendTelemetryAsync(
        AgentTelemetryRequest request,
        CancellationToken cancellationToken = default)
    {
        TelemetryRequests.Add(request);
        return TelemetryHandler(request, cancellationToken);
    }

    public Task<IpcResponse> GrantExtraTimeAsync(
        int minutes = GrantExtraTimeRequest.DefaultMinutes,
        string? pin = null,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<IpcResponse> GrantBonusDayAsync(
        string? pin = null,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<IpcResponse> GrantControlPauseAsync(
        int minutes = GrantControlPauseRequest.DefaultMinutes,
        string? pin = null,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<IpcResponse> CancelControlOverrideAsync(
        string? pin = null,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<IpcResponse> VerifyPinAsync(
        string? pin,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<IpcResponse> SetLimitAsync(
        DayOfWeek day,
        int minutes,
        string? pin = null,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<IpcResponse> SetResetHourAsync(
        int resetHour,
        string? pin = null,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<IpcResponse> AddRuleAsync(
        string? path,
        string? sha256,
        TimeGuard.Core.AppStatus status,
        TimeGuard.Core.ChildInheritanceMode childInheritance = TimeGuard.Core.ChildInheritanceMode.None,
        string? pin = null,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<IpcResponse> RemoveRuleAsync(
        string? path,
        string? sha256,
        TimeGuard.Core.AppStatus? status = null,
        string? pin = null,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<IpcResponse> SetWarningThresholdsAsync(
        IReadOnlyList<int> minutes,
        string? pin = null,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<IpcResponse> SetPinAsync(
        string? currentPin,
        string newPin,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<IpcResponse> GetStatisticsAsync(
        int days = 7,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<IpcResponse> GetApplicationsAsync(CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<IpcResponse> GetTelegramSettingsAsync(
        string? pin = null,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<IpcResponse> SetTelegramTokenAsync(
        string token,
        string? pin = null,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<IpcResponse> RemoveTelegramTokenAsync(
        string? pin = null,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<IpcResponse> CreateTelegramPairingCodeAsync(
        TelegramChatRole role = TelegramChatRole.Parent,
        string? pin = null,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<IpcResponse> UnlinkTelegramChatAsync(
        string? linkId = null,
        string? pin = null,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<IpcResponse> SetTelegramNotificationSettingsAsync(
        SetTelegramNotificationSettingsRequest request,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<IpcResponse> SendTelegramTestMessageAsync(
        string? pin = null,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<IpcResponse> RequestExtraTimeApprovalAsync(
        int minutes = TimeGuard.Core.ExtraTimeRequestRules.DefaultMinutes,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<IpcResponse> GetExtraTimeApprovalStatusAsync(
        string requestId,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<IpcResponse> CancelExtraTimeApprovalAsync(
        string requestId,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<IpcResponse> GetUpdateStatusAsync(CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<IpcResponse> CheckForUpdatesAsync(CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<IpcResponse> SetUpdateAutoCheckAsync(
        bool enabled,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();
}

internal sealed class FakeForegroundApplicationSource : IForegroundApplicationSource
{
    public ForegroundApplication? Application { get; set; }

    public Exception? Error { get; set; }

    public int Calls { get; private set; }

    public ForegroundApplication? GetForegroundApplication()
    {
        Calls++;
        if (Error is not null)
        {
            throw Error;
        }

        return Application;
    }
}

internal sealed class FakeScreenLockSource : IScreenLockSource
{
    public bool Locked { get; set; }

    public Exception? Error { get; set; }

    public int Calls { get; private set; }

    public bool IsScreenLocked()
    {
        Calls++;
        if (Error is not null)
        {
            throw Error;
        }

        return Locked;
    }
}

internal sealed class FixedAgentTimeProvider : TimeProvider
{
    public DateTimeOffset UtcNow { get; set; } = AgentTestData.Now;

    public override DateTimeOffset GetUtcNow() => UtcNow;

    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
}

/// <summary>
/// Управляемые часы для проверки цикла с Task.Delay через TimeProvider:
/// таймеры срабатывают только при явном Advance.
/// </summary>
internal sealed class ManualTimeProvider : TimeProvider
{
    private readonly object _gate = new();
    private readonly List<ManualTimer> _timers = [];
    private DateTimeOffset _utcNow;
    private TaskCompletionSource _timerSignal = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public ManualTimeProvider(DateTimeOffset? start = null)
    {
        _utcNow = start ?? AgentTestData.Now;
    }

    public override DateTimeOffset GetUtcNow()
    {
        lock (_gate)
        {
            return _utcNow;
        }
    }

    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;

    /// <summary>Сигнал о следующей постановке конечного таймера.</summary>
    public Task NextTimerSignal()
    {
        lock (_gate)
        {
            return _timerSignal.Task;
        }
    }

    public void Advance(TimeSpan delta)
    {
        if (delta < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(delta), delta, "Время можно двигать только вперёд.");
        }

        List<(TimerCallback Callback, object? State)> due;
        lock (_gate)
        {
            _utcNow += delta;
            due = [];
            foreach (var timer in _timers.ToArray())
            {
                timer.CollectDueLocked(_utcNow, due);
            }
        }

        foreach (var entry in due)
        {
            entry.Callback(entry.State);
        }
    }

    public override ITimer CreateTimer(
        TimerCallback callback,
        object? state,
        TimeSpan dueTime,
        TimeSpan period)
    {
        ArgumentNullException.ThrowIfNull(callback);
        var timer = new ManualTimer(this, callback, state);
        timer.Change(dueTime, period);
        return timer;
    }

    private void RegisterLocked(ManualTimer timer)
    {
        if (!_timers.Contains(timer))
        {
            _timers.Add(timer);
        }
    }

    private void UnregisterLocked(ManualTimer timer)
    {
        _timers.Remove(timer);
    }

    private void SignalTimerLocked()
    {
        _timerSignal.TrySetResult();
        _timerSignal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private void NotifyTimerChanged(bool hasFiniteDueTime)
    {
        if (hasFiniteDueTime)
        {
            SignalTimerLocked();
        }
    }

    private sealed class ManualTimer : ITimer
    {
        private readonly ManualTimeProvider _provider;
        private readonly TimerCallback _callback;
        private readonly object? _state;
        private DateTimeOffset? _due;
        private TimeSpan _period = Timeout.InfiniteTimeSpan;
        private bool _disposed;

        public ManualTimer(ManualTimeProvider provider, TimerCallback callback, object? state)
        {
            _provider = provider;
            _callback = callback;
            _state = state;
        }

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            if (dueTime != Timeout.InfiniteTimeSpan && dueTime < TimeSpan.Zero)
            {
                throw new ArgumentOutOfRangeException(nameof(dueTime), dueTime, "Срок должен быть неотрицательным.");
            }

            if (period != Timeout.InfiniteTimeSpan && period < TimeSpan.Zero)
            {
                throw new ArgumentOutOfRangeException(nameof(period), period, "Период должен быть неотрицательным.");
            }

            lock (_provider._gate)
            {
                if (_disposed)
                {
                    return false;
                }

                _provider.RegisterLocked(this);
                if (dueTime == Timeout.InfiniteTimeSpan)
                {
                    _due = null;
                    _period = Timeout.InfiniteTimeSpan;
                    return true;
                }

                _due = _provider._utcNow + dueTime;
                _period = period;
                _provider.NotifyTimerChanged(hasFiniteDueTime: true);
                return true;
            }
        }

        public void Dispose()
        {
            lock (_provider._gate)
            {
                if (_disposed)
                {
                    return;
                }

                _disposed = true;
                _due = null;
                _provider.UnregisterLocked(this);
            }
        }

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }

        public void CollectDueLocked(
            DateTimeOffset now,
            List<(TimerCallback Callback, object? State)> due)
        {
            if (_disposed || _due is null || _due > now)
            {
                return;
            }

            due.Add((_callback, _state));
            _due = _period > TimeSpan.Zero ? now + _period : null;
        }
    }
}

internal sealed class FakeWindowsForegroundApplicationApi : IWindowsForegroundApplicationApi
{
    public int? ForegroundProcessId { get; set; } = 42;

    public string? ProcessPath { get; set; } = @"C:\Games\game.exe";

    public List<int> PathRequests { get; } = [];

    public int? GetForegroundProcessId() => ForegroundProcessId;

    public string? TryGetProcessPath(int processId)
    {
        PathRequests.Add(processId);
        return ProcessPath;
    }
}

internal sealed class FakeExecutableHashProvider : IExecutableHashProvider
{
    public string? Sha256 { get; set; } = new string('a', 64);

    public List<string> Requests { get; } = [];

    public string? TryComputeSha256(string executablePath)
    {
        Requests.Add(executablePath);
        return Sha256;
    }
}

internal sealed class FakeWindowsSessionLockApi : IWindowsSessionLockApi
{
    public int? CurrentSessionId { get; set; } = 2;

    public WindowsSessionLockState? Result { get; set; } =
        new(WindowsSessionNativeMethods.WtsActive, WindowsSessionNativeMethods.WtsSessionStateUnlock);

    public List<int> Requests { get; } = [];

    public int? GetCurrentSessionId() => CurrentSessionId;

    public WindowsSessionLockState? Query(int sessionId)
    {
        Requests.Add(sessionId);
        return Result;
    }
}

internal sealed class FakeWindowsSessionRoleApi : IWindowsSessionRoleApi
{
    public int? CurrentSessionId { get; set; } = 2;

    public WindowsAccountInfo? Account { get; set; } =
        new(@"TESTPC\TestChild", "S-1-5-21-1000-2000-3000-1001", IsAdministrator: false);

    public int? GetCurrentSessionId() => CurrentSessionId;

    public WindowsAccountInfo? GetCurrentAccount() => Account;
}
