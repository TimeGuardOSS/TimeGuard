using System.IO.Pipes;
using TimeGuard.Core;
using TimeGuard.Ipc.Contracts;
using TimeGuard.Service.Ipc;
using TimeGuard.Service.Runtime;
using TimeGuard.Service.Security;
using TimeGuard.Service.Telegram;

namespace TimeGuard.Service.Tests.Ipc;

internal sealed class FakeClientIdentityProvider : IClientIdentityProvider
{
    public ClientIdentity Identity { get; set; } = Child;

    public int ResolveCalls { get; private set; }

    public static ClientIdentity Admin => new(
        @"TESTPC\TestAdmin",
        "S-1-5-21-1000-2000-3000-500",
        SessionId: 1,
        IsAdministrator: true);

    public static ClientIdentity Child => new(
        @"TESTPC\TestChild",
        "S-1-5-21-1000-2000-3000-1001",
        SessionId: 1,
        IsAdministrator: false);

    public ClientIdentity Resolve(NamedPipeServerStream pipe)
    {
        ResolveCalls++;
        return Identity;
    }
}

internal sealed class FixedTimeProvider : TimeProvider
{
    public DateTimeOffset Now { get; set; } = new(2026, 12, 21, 10, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() => Now;

    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
}

internal sealed class FakePinService : IPinService
{
    public bool IsPinSet { get; set; }

    public int VerifyCalls { get; private set; }

    public string? LastVerifiedPin { get; private set; }

    public Func<string?, PinVerificationResult> VerifyHandler { get; set; } =
        _ => new PinVerificationResult(PinVerificationStatus.Success, 5, null);

    public void Initialize(PinData data)
    {
        IsPinSet = data.Pin is not null;
    }

    public PinVerificationResult Verify(string? pin)
    {
        VerifyCalls++;
        LastVerifiedPin = pin;
        return VerifyHandler(pin);
    }

    public PinChangeResult ChangePin(string? currentPin, string newPin) =>
        new(PinChangeStatus.Changed, 5, null);
}

internal sealed class FakeTelegramBotService : ITelegramBotService
{
    public bool IsApprovalAvailable { get; set; }

    public IpcTelegramSettingsSnapshot Snapshot { get; set; } = new();

    public TelegramSettings? InitializedSettings { get; private set; }

    public ExtraTimeRequestsData? InitializedRequests { get; private set; }

    public string? LastSetToken { get; private set; }

    public int RemoveCalls { get; private set; }

    public int UnlinkCalls { get; private set; }

    public int CreatePairingCodeCalls { get; private set; }

    public Func<InvalidOperationException?>? PairingCodeError { get; set; }

    public TelegramNotificationSettings NotificationSettings { get; set; } =
        new(true, [10, 5, 1], true, true, 21, 0, false);

    public TelegramNotificationSettings? LastNotificationSettings { get; private set; }

    public void Initialize(TelegramSettings settings, ExtraTimeRequestsData requests)
    {
        InitializedSettings = settings;
        InitializedRequests = requests;
    }

    public IpcTelegramSettingsSnapshot GetSnapshot() => Snapshot;

    public TelegramNotificationSettings GetNotificationSettings() => NotificationSettings;

    public void UpdateNotificationSettings(TelegramNotificationSettings settings)
    {
        NotificationSettings = settings;
        LastNotificationSettings = settings;
        Snapshot = Snapshot with
        {
            NotifyThresholds = settings.NotifyThresholds,
            NotificationThresholdMinutes = [.. settings.ThresholdMinutes],
            NotifyLimitExhausted = settings.NotifyLimitExhausted,
            NotifyDailySummary = settings.NotifyDailySummary,
            DailySummaryHour = settings.DailySummaryHour,
            DailySummaryMinute = settings.DailySummaryMinute,
            NotifyForbiddenLaunch = settings.NotifyForbiddenLaunch,
        };
    }

    public void SetToken(string token)
    {
        LastSetToken = token;
    }

    public void RemoveToken()
    {
        RemoveCalls++;
    }

    public string? LastUnlinkLinkId { get; private set; }

    public TelegramChatRole? LastPairingRole { get; private set; }

    public void UnlinkChat(string? linkId = null)
    {
        UnlinkCalls++;
        LastUnlinkLinkId = linkId;
    }

    public IpcTelegramSettingsSnapshot CreatePairingCode(TelegramChatRole role = TelegramChatRole.Parent)
    {
        CreatePairingCodeCalls++;
        LastPairingRole = role;
        var error = PairingCodeError?.Invoke();
        if (error is not null)
        {
            throw error;
        }

        return Snapshot;
    }
}

internal sealed class FakeRuntimeState : IRuntimeState
{
    public int ResetHour { get; set; } = TimeGuardSettings.DefaultResetHour;

    public TimeGuardSettings Settings { get; set; } = TimeGuardSettings.CreateDefault();

    public TimeGuardSettings GetSettingsSnapshot() => Settings.Clone();

    public TimeGuardStatus Status { get; set; } = new(
        new DateOnly(2026, 12, 21),
        TimeSpan.FromHours(3),
        TimeSpan.Zero,
        TimeSpan.FromHours(3),
        IsExhausted: false,
        ClockRollbackDetected: false,
        new Dictionary<string, long>(),
        DayChanged: false);

    public Func<int, UsageStatistics> StatisticsHandler { get; set; } =
        days => new UsageStatistics(
            Enumerable.Range(0, days)
                .Select(offset => new UsageDaySummary(
                    new DateOnly(2026, 12, 21).AddDays(offset - days + 1),
                    (long)TimeSpan.FromHours(3).TotalMilliseconds,
                    0,
                    (long)TimeSpan.FromHours(3).TotalMilliseconds,
                    IsExhausted: false,
                    IsToday: offset == days - 1,
                    new Dictionary<string, long>()))
                .ToList());

    private readonly object _grantSync = new();
    private readonly List<TimeSpan> _grantedExtras = [];

    public int StatisticsCalls { get; private set; }

    public int LastRequestedDays { get; private set; }

    public Func<TimeSpan, TimeGuardStatus>? GrantHandler { get; set; }

    public int GrantCalls
    {
        get
        {
            lock (_grantSync)
            {
                return _grantedExtras.Count;
            }
        }
    }

    public IReadOnlyList<TimeSpan> GrantedExtras
    {
        get
        {
            lock (_grantSync)
            {
                return _grantedExtras.ToArray();
            }
        }
    }

    public TimeGuardStatus GetStatus() => Status;

    public TimeGuardStatus GrantExtraTime(TimeSpan extra)
    {
        lock (_grantSync)
        {
            _grantedExtras.Add(extra);
        }

        return GrantHandler is not null ? GrantHandler(extra) : Status;
    }

    public int GrantBonusDayCalls { get; private set; }

    public int CancelControlOverrideCalls { get; private set; }

    public List<TimeSpan> ControlPauses { get; } = [];

    public List<TimeSpan> PausedElapsed { get; } = [];

    public TimeGuardStatus GrantBonusDay()
    {
        GrantBonusDayCalls++;
        Status = Status with
        {
            ControlOverride = ControlOverrideKind.BonusDay,
            ControlOverrideExpiresLocal = new DateTime(2026, 12, 22, 4, 0, 0),
        };
        return Status;
    }

    public TimeGuardStatus GrantControlPause(TimeSpan duration)
    {
        ControlPauses.Add(duration);
        Status = Status with
        {
            ControlOverride = ControlOverrideKind.Pause,
            ControlOverrideExpiresLocal = new DateTime(2026, 12, 21, 12, 0, 0) + duration,
        };
        return Status;
    }

    public TimeGuardStatus CancelControlOverride()
    {
        CancelControlOverrideCalls++;
        Status = Status with
        {
            ControlOverride = ControlOverrideKind.None,
            ControlOverrideExpiresLocal = null,
        };
        return Status;
    }

    public TimeGuardStatus RecordPausedTime(DateTime localNow, TimeSpan elapsed)
    {
        PausedElapsed.Add(elapsed);
        return Status;
    }

    public UsageStatistics GetUsageStatistics(int days = UsageStatistics.DefaultDays)
    {
        StatisticsCalls++;
        LastRequestedDays = days;
        return StatisticsHandler(days);
    }
}

internal sealed class FakeExtraTimeRequestService : IExtraTimeRequestService
{
    public IpcExtraTimeRequestSnapshot Snapshot { get; set; } = new();

    public ExtraTimeRequestStatusView? StatusView { get; set; }

    public Func<string, string?, int, IpcExtraTimeRequestSnapshot>? CreateHandler { get; set; }

    public Func<string, ExtraTimeRequestStatusView?>? StatusHandler { get; set; }

    public Func<string, string, IpcExtraTimeRequestSnapshot>? CancelHandler { get; set; }

    public int CancelRequestCalls { get; private set; }

    public string? LastCancelRequesterSid { get; private set; }

    public string? LastRequesterSid { get; private set; }

    public string? LastRequesterName { get; private set; }

    public int LastMinutes { get; private set; }

    public int CreateCalls { get; private set; }

    public int StatusCalls { get; private set; }

    public int CancelCalls { get; private set; }

    public int PruneCalls { get; private set; }

    public int MaintenanceCalls { get; private set; }

    public int ExpireCalls { get; private set; }

    public int ExpireResult { get; set; }

    public List<TelegramCallbackQuery> CallbackQueries { get; } = [];

    public IpcExtraTimeRequestSnapshot CreateRequest(string requesterSid, string? requesterName, int minutes)
    {
        CreateCalls++;
        LastRequesterSid = requesterSid;
        LastRequesterName = requesterName;
        LastMinutes = minutes;
        return CreateHandler is not null
            ? CreateHandler(requesterSid, requesterName, minutes)
            : Snapshot;
    }

    public ExtraTimeRequestStatusView? GetRequestStatus(string requestId)
    {
        StatusCalls++;
        return StatusHandler is not null ? StatusHandler(requestId) : StatusView;
    }

    public IpcExtraTimeRequestSnapshot CancelRequest(string requestId, string requesterSid)
    {
        CancelRequestCalls++;
        LastCancelRequesterSid = requesterSid;
        return CancelHandler is not null
            ? CancelHandler(requestId, requesterSid)
            : Snapshot;
    }

    public Task HandleCallbackAsync(
        string token,
        TelegramCallbackQuery callbackQuery,
        CancellationToken cancellationToken = default)
    {
        CallbackQueries.Add(callbackQuery);
        return Task.CompletedTask;
    }

    public Task<bool> HandleCustomMinutesMessageAsync(
        string token,
        TelegramMessage message,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(false);

    public Task<int> ExpirePendingRequestsAsync(CancellationToken cancellationToken = default)
    {
        ExpireCalls++;
        return Task.FromResult(ExpireResult);
    }

    public int PruneOldRequests()
    {
        PruneCalls++;
        return 0;
    }

    public async Task RunMaintenanceAsync(CancellationToken cancellationToken = default)
    {
        MaintenanceCalls++;
        await ExpirePendingRequestsAsync(cancellationToken).ConfigureAwait(false);
    }

    public int CancelActiveRequestsForLocalGrant()
    {
        CancelCalls++;
        return 0;
    }
}
