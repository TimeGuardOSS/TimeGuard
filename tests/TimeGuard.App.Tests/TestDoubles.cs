using TimeGuard.Agent;
using TimeGuard.App.Core.Services;
using TimeGuard.Core;
using TimeGuard.Ipc.Contracts;

namespace TimeGuard.App.Tests;

internal static class AppTestData
{
    public static DateTimeOffset Now => new(2026, 12, 26, 10, 0, 0, TimeSpan.Zero);

    public static IpcTelegramSettingsSnapshot Telegram(
        bool tokenConfigured = false,
        TelegramBotStatus status = TelegramBotStatus.NotConfigured,
        string? botUsername = null,
        string? lastError = null,
        bool isChatLinked = false,
        string? linkedChatTitle = null,
        IEnumerable<IpcTelegramChatSnapshot>? linkedChats = null,
        string? pairingCode = null,
        TelegramChatRole pairingCodeRole = TelegramChatRole.Parent,
        DateTimeOffset? pairingCodeExpiresAtUtc = null,
        bool notifyThresholds = true,
        IEnumerable<int>? notificationThresholds = null,
        bool notifyLimitExhausted = true,
        bool notifyDailySummary = true,
        int dailySummaryHour = 21,
        int dailySummaryMinute = 0,
        bool notifyForbiddenLaunch = false,
        TelegramPollingState pollingState = TelegramPollingState.Stopped,
        DateTimeOffset? lastPollingSuccessAtUtc = null,
        string? lastPollingError = null,
        DateTimeOffset? lastPollingErrorAtUtc = null,
        IEnumerable<IpcTelegramBotCommand>? commands = null) =>
        new()
        {
            TokenConfigured = tokenConfigured,
            Status = status,
            BotUsername = botUsername,
            LastError = lastError,
            IsChatLinked = isChatLinked,
            LinkedChatTitle = linkedChatTitle,
            LinkedChats = linkedChats is null ? [] : [.. linkedChats],
            PairingCode = pairingCode,
            PairingCodeRole = pairingCodeRole,
            PairingCodeExpiresAtUtc = pairingCodeExpiresAtUtc,
            NotifyThresholds = notifyThresholds,
            NotificationThresholdMinutes = notificationThresholds is null ? [10, 5, 1] : [.. notificationThresholds],
            NotifyLimitExhausted = notifyLimitExhausted,
            NotifyDailySummary = notifyDailySummary,
            DailySummaryHour = dailySummaryHour,
            DailySummaryMinute = dailySummaryMinute,
            NotifyForbiddenLaunch = notifyForbiddenLaunch,
            PollingState = pollingState,
            LastPollingSuccessAtUtc = lastPollingSuccessAtUtc,
            LastPollingError = lastPollingError,
            LastPollingErrorAtUtc = lastPollingErrorAtUtc,
            Commands = commands is null ? [] : [.. commands],
        };

    public static IpcResponse OkTelegramSettings(IpcTelegramSettingsSnapshot? snapshot = null) =>
        IpcResponse.OkTelegramSettings(snapshot ?? Telegram());

    public static IpcUpdateStatusSnapshot UpdateStatus(
        string currentVersion = "3.0.0",
        string? latestVersion = null,
        UpdateCheckStatus status = UpdateCheckStatus.Idle,
        bool autoCheckEnabled = true,
        DateTimeOffset? lastCheckedAtUtc = null,
        string? lastError = null,
        string? installerUrl = null,
        long? installerSizeBytes = null,
        string? installerSha256 = null,
        string? releasePageUrl = null) =>
        new()
        {
            CurrentVersion = currentVersion,
            LatestVersion = latestVersion,
            Status = status,
            AutoCheckEnabled = autoCheckEnabled,
            LastCheckedAtUtc = lastCheckedAtUtc,
            LastError = lastError,
            InstallerUrl = installerUrl,
            InstallerSizeBytes = installerSizeBytes,
            InstallerSha256 = installerSha256,
            ReleasePageUrl = releasePageUrl,
        };

    public static IpcResponse OkUpdateStatus(IpcUpdateStatusSnapshot? snapshot = null) =>
        IpcResponse.OkUpdateStatus(snapshot ?? UpdateStatus());

    public static IpcExtraTimeRequestSnapshot ExtraTimeRequest(
        string id = "req-1",
        int minutes = 15,
        ExtraTimeRequestStatus status = ExtraTimeRequestStatus.Pending,
        DateTimeOffset? createdAtUtc = null,
        DateTimeOffset? expiresAtUtc = null,
        DateTimeOffset? decidedAtUtc = null) =>
        new()
        {
            Id = id,
            Minutes = minutes,
            Status = status,
            CreatedAtUtc = createdAtUtc ?? Now,
            ExpiresAtUtc = expiresAtUtc ?? Now.AddMinutes(10),
            DecidedAtUtc = decidedAtUtc,
        };

    public static IpcResponse OkExtraTimeRequest(
        string id = "req-1",
        int minutes = 15,
        ExtraTimeRequestStatus status = ExtraTimeRequestStatus.Pending) =>
        IpcResponse.OkExtraTimeRequest(ExtraTimeRequest(id, minutes, status));

    public static IpcStatusSnapshot Status(
        string logicalDay = "2026-12-26",
        long limitMs = 180 * 60_000L,
        long bonusMs = 0,
        long remainingMs = 600_000,
        bool isExhausted = false,
        int resetHour = 4,
        string systemRoot = @"C:\Windows",
        Dictionary<DayOfWeek, int>? limits = null,
        List<IpcRuleSnapshot>? rules = null,
        List<int>? thresholds = null,
        bool hasPin = true,
        ControlOverrideKind controlOverride = ControlOverrideKind.None,
        DateTime? controlOverrideExpiresLocal = null,
        long pausedMs = 0) =>
        new()
        {
            Settings = new IpcSettingsSnapshot
            {
                ResetHour = resetHour,
                SystemRoot = systemRoot,
                DailyLimitMinutes = limits ?? new Dictionary<DayOfWeek, int>
                {
                    [DayOfWeek.Monday] = 180,
                    [DayOfWeek.Tuesday] = 180,
                    [DayOfWeek.Wednesday] = 180,
                    [DayOfWeek.Thursday] = 180,
                    [DayOfWeek.Friday] = 180,
                    [DayOfWeek.Saturday] = 180,
                    [DayOfWeek.Sunday] = 180,
                },
                AppRules = rules ?? [],
                WarningThresholdMinutes = thresholds ?? [10, 5, 1],
                HasPin = hasPin,
            },
            Accounting = new IpcAccountingSnapshot
            {
                LogicalDay = logicalDay,
                LimitMs = limitMs,
                BonusMs = bonusMs,
                SpentMs = Math.Max(0, limitMs + bonusMs - remainingMs),
                RemainingMs = remainingMs,
                IsExhausted = isExhausted,
                ControlOverride = controlOverride,
                ControlOverrideExpiresLocal = controlOverrideExpiresLocal,
                PausedMs = pausedMs,
            },
        };

    public static IpcResponse OkStatus(
        string logicalDay = "2026-12-26",
        long limitMs = 180 * 60_000L,
        long remainingMs = 600_000,
        bool isExhausted = false) =>
        IpcResponse.Ok(Status(logicalDay, limitMs, remainingMs: remainingMs, isExhausted: isExhausted));

    public static IpcStatusSummarySnapshot Summary(
        string logicalDay = "2026-12-26",
        long limitMs = 180 * 60_000L,
        long bonusMs = 0,
        long remainingMs = 600_000,
        bool isExhausted = false,
        List<int>? thresholds = null,
        bool telegramApprovalAvailable = false,
        ControlOverrideKind controlOverride = ControlOverrideKind.None,
        DateTime? controlOverrideExpiresLocal = null) =>
        new()
        {
            Accounting = new IpcAccountingSummarySnapshot
            {
                LogicalDay = logicalDay,
                LimitMs = limitMs,
                BonusMs = bonusMs,
                SpentMs = Math.Max(0, limitMs + bonusMs - remainingMs),
                RemainingMs = remainingMs,
                IsExhausted = isExhausted,
                ControlOverride = controlOverride,
                ControlOverrideExpiresLocal = controlOverrideExpiresLocal,
            },
            WarningThresholdMinutes = thresholds ?? [10, 5, 1],
            TelegramApprovalAvailable = telegramApprovalAvailable,
        };

    public static IpcResponse OkSummary(
        string logicalDay = "2026-12-26",
        long limitMs = 180 * 60_000L,
        long remainingMs = 600_000,
        bool isExhausted = false,
        bool telegramApprovalAvailable = false) =>
        IpcResponse.OkSummary(Summary(
            logicalDay,
            limitMs,
            remainingMs: remainingMs,
            isExhausted: isExhausted,
            telegramApprovalAvailable: telegramApprovalAvailable));

    public static IpcResponse OkStatistics(
        IpcStatisticsSnapshot? statistics = null) =>
        IpcResponse.OkStatistics(statistics ?? Statistics());

    public static IpcStatisticsSnapshot Statistics()
    {
        var day = new IpcDayUsageSnapshot
        {
            LogicalDay = "2026-12-26",
            LimitMs = 180 * 60_000L,
            SpentMs = 90 * 60_000L,
            RemainingMs = 90 * 60_000L,
            IsExhausted = false,
            IsToday = true,
            SpentByAppMs = new Dictionary<string, long>
            {
                [@"C:\Games\game.exe"] = 60 * 60_000L,
                [@"C:\Games\other.exe"] = 30 * 60_000L,
            },
        };

        return new IpcStatisticsSnapshot
        {
            Today = day,
            Days = [day],
        };
    }

    public static IpcResponse OkApplications(params IpcApplicationSnapshot[] items) =>
        IpcResponse.OkApplications(new IpcApplicationsSnapshot { Items = [.. items] });

    public static IpcApplicationSnapshot App(
        string path,
        AppStatus status = AppStatus.Normal,
        bool isRunning = false,
        string? sha256 = null,
        DateTimeOffset? lastSeenUtc = null,
        AppStatus? effectiveStatus = null,
        bool? hasOwnRule = null,
        ChildInheritanceMode childInheritance = ChildInheritanceMode.None,
        string? inheritedFromPath = null) =>
        new()
        {
            Path = path,
            Status = status,
            EffectiveStatus = effectiveStatus ?? status,
            HasOwnRule = hasOwnRule ?? status != AppStatus.Normal,
            ChildInheritance = childInheritance,
            InheritedFromPath = inheritedFromPath,
            IsRunning = isRunning,
            Sha256 = sha256,
            LastSeenUtc = lastSeenUtc,
        };
}

internal sealed class FakeAgentServiceClient : IAgentServiceClient
{
    public int StatusCalls { get; private set; }

    public int SummaryStatusCalls { get; private set; }

    public List<IpcRequest> Requests { get; } = [];

    public Func<CancellationToken, Task<IpcResponse>>? StatusHandler { get; set; }

    public Func<CancellationToken, Task<IpcResponse>>? SummaryStatusHandler { get; set; }

    public Func<int, string?, CancellationToken, Task<IpcResponse>>? GrantHandler { get; set; }

    public Func<string?, CancellationToken, Task<IpcResponse>>? VerifyHandler { get; set; }

    public Func<DayOfWeek, int, string?, CancellationToken, Task<IpcResponse>>? SetLimitHandler { get; set; }

    public Func<int, string?, CancellationToken, Task<IpcResponse>>? SetResetHourHandler { get; set; }

    public Func<string?, string?, AppStatus, ChildInheritanceMode, string?, CancellationToken, Task<IpcResponse>>? AddRuleHandler { get; set; }

    public Func<string?, string?, AppStatus?, string?, CancellationToken, Task<IpcResponse>>? RemoveRuleHandler { get; set; }

    public Func<IReadOnlyList<int>, string?, CancellationToken, Task<IpcResponse>>? SetWarningThresholdsHandler { get; set; }

    public Func<string?, string, CancellationToken, Task<IpcResponse>>? SetPinHandler { get; set; }

    public Func<int, CancellationToken, Task<IpcResponse>>? StatisticsHandler { get; set; }

    public Func<CancellationToken, Task<IpcResponse>>? ApplicationsHandler { get; set; }

    public int TelegramSettingsCalls { get; private set; }

    public Func<string?, CancellationToken, Task<IpcResponse>>? TelegramSettingsHandler { get; set; }

    public Func<string, string?, CancellationToken, Task<IpcResponse>>? SetTelegramTokenHandler { get; set; }

    public Func<string?, CancellationToken, Task<IpcResponse>>? RemoveTelegramTokenHandler { get; set; }

    public Func<TelegramChatRole, string?, CancellationToken, Task<IpcResponse>>? CreateTelegramPairingCodeHandler { get; set; }

    public Func<string?, string?, CancellationToken, Task<IpcResponse>>? UnlinkTelegramChatHandler { get; set; }

    public Func<SetTelegramNotificationSettingsRequest, CancellationToken, Task<IpcResponse>>? SetTelegramNotificationSettingsHandler { get; set; }

    public Func<string?, CancellationToken, Task<IpcResponse>>? SendTelegramTestMessageHandler { get; set; }

    public Func<int, CancellationToken, Task<IpcResponse>>? RequestExtraTimeApprovalHandler { get; set; }

    public Func<string, CancellationToken, Task<IpcResponse>>? GetExtraTimeApprovalStatusHandler { get; set; }

    public Func<string, CancellationToken, Task<IpcResponse>>? CancelExtraTimeApprovalHandler { get; set; }

    public int UpdateStatusCalls { get; private set; }

    public Func<CancellationToken, Task<IpcResponse>>? UpdateStatusHandler { get; set; }

    public Func<CancellationToken, Task<IpcResponse>>? CheckForUpdatesHandler { get; set; }

    public Func<bool, CancellationToken, Task<IpcResponse>>? SetUpdateAutoCheckHandler { get; set; }

    public int ApprovalStatusCalls { get; private set; }

    public int CancelApprovalCalls { get; private set; }

    public List<AgentTelemetryRequest> TelemetryRequests { get; } = [];

    public Task<IpcResponse> GetStatusAsync(CancellationToken cancellationToken = default)
    {
        StatusCalls++;
        return StatusHandler?.Invoke(cancellationToken)
               ?? Task.FromResult(AppTestData.OkStatus());
    }

    public Task<IpcResponse> GetStatusSummaryAsync(CancellationToken cancellationToken = default)
    {
        SummaryStatusCalls++;
        return SummaryStatusHandler?.Invoke(cancellationToken)
               ?? Task.FromResult(AppTestData.OkSummary());
    }

    public Task<IpcResponse> SendTelemetryAsync(
        AgentTelemetryRequest request,
        CancellationToken cancellationToken = default)
    {
        TelemetryRequests.Add(request);
        return Task.FromResult(IpcResponse.Accepted());
    }

    public Task<IpcResponse> GrantExtraTimeAsync(
        int minutes = GrantExtraTimeRequest.DefaultMinutes,
        string? pin = null,
        CancellationToken cancellationToken = default)
    {
        Requests.Add(new GrantExtraTimeRequest { Minutes = minutes, Pin = pin });
        return GrantHandler?.Invoke(minutes, pin, cancellationToken)
               ?? Task.FromResult(AppTestData.OkStatus());
    }

    public Task<IpcResponse> GrantBonusDayAsync(
        string? pin = null,
        CancellationToken cancellationToken = default)
    {
        Requests.Add(new GrantBonusDayRequest { Pin = pin });
        return Task.FromResult(IpcResponse.Ok(AppTestData.Status(
            controlOverride: ControlOverrideKind.BonusDay,
            controlOverrideExpiresLocal: new DateTime(2026, 12, 27, 4, 0, 0))));
    }

    public Task<IpcResponse> GrantControlPauseAsync(
        int minutes = GrantControlPauseRequest.DefaultMinutes,
        string? pin = null,
        CancellationToken cancellationToken = default)
    {
        Requests.Add(new GrantControlPauseRequest { Minutes = minutes, Pin = pin });
        return Task.FromResult(IpcResponse.Ok(AppTestData.Status(
            controlOverride: ControlOverrideKind.Pause,
            controlOverrideExpiresLocal: new DateTime(2026, 12, 26, 13, 0, 0))));
    }

    public Task<IpcResponse> CancelControlOverrideAsync(
        string? pin = null,
        CancellationToken cancellationToken = default)
    {
        Requests.Add(new CancelControlOverrideRequest { Pin = pin });
        return Task.FromResult(AppTestData.OkStatus());
    }

    public Task<IpcResponse> VerifyPinAsync(
        string? pin,
        CancellationToken cancellationToken = default)
    {
        Requests.Add(new VerifyPinRequest { Pin = pin });
        return VerifyHandler?.Invoke(pin, cancellationToken)
               ?? Task.FromResult(IpcResponse.Accepted());
    }

    public Task<IpcResponse> SetLimitAsync(
        DayOfWeek day,
        int minutes,
        string? pin = null,
        CancellationToken cancellationToken = default)
    {
        Requests.Add(new SetLimitRequest { Day = day, Minutes = minutes, Pin = pin });
        return SetLimitHandler?.Invoke(day, minutes, pin, cancellationToken)
               ?? Task.FromResult(AppTestData.OkStatus());
    }

    public Task<IpcResponse> SetResetHourAsync(
        int resetHour,
        string? pin = null,
        CancellationToken cancellationToken = default)
    {
        Requests.Add(new SetResetHourRequest { ResetHour = resetHour, Pin = pin });
        return SetResetHourHandler?.Invoke(resetHour, pin, cancellationToken)
               ?? Task.FromResult(AppTestData.OkStatus());
    }

    public Task<IpcResponse> AddRuleAsync(
        string? path,
        string? sha256,
        AppStatus status,
        ChildInheritanceMode childInheritance = ChildInheritanceMode.None,
        string? pin = null,
        CancellationToken cancellationToken = default)
    {
        Requests.Add(new AddRuleRequest
        {
            Path = path,
            Sha256 = sha256,
            Status = status,
            ChildInheritance = childInheritance,
            Pin = pin,
        });
        return AddRuleHandler?.Invoke(path, sha256, status, childInheritance, pin, cancellationToken)
               ?? Task.FromResult(AppTestData.OkStatus());
    }

    public Task<IpcResponse> RemoveRuleAsync(
        string? path,
        string? sha256,
        AppStatus? status = null,
        string? pin = null,
        CancellationToken cancellationToken = default)
    {
        Requests.Add(new RemoveRuleRequest { Path = path, Sha256 = sha256, Status = status, Pin = pin });
        return RemoveRuleHandler?.Invoke(path, sha256, status, pin, cancellationToken)
               ?? Task.FromResult(AppTestData.OkStatus());
    }

    public Task<IpcResponse> SetWarningThresholdsAsync(
        IReadOnlyList<int> minutes,
        string? pin = null,
        CancellationToken cancellationToken = default)
    {
        Requests.Add(new SetWarningThresholdsRequest { Minutes = [.. minutes], Pin = pin });
        return SetWarningThresholdsHandler?.Invoke(minutes, pin, cancellationToken)
               ?? Task.FromResult(AppTestData.OkStatus());
    }

    public Task<IpcResponse> SetPinAsync(
        string? currentPin,
        string newPin,
        CancellationToken cancellationToken = default)
    {
        Requests.Add(new SetPinRequest { CurrentPin = currentPin, NewPin = newPin });
        return SetPinHandler?.Invoke(currentPin, newPin, cancellationToken)
               ?? Task.FromResult(AppTestData.OkStatus());
    }

    public Task<IpcResponse> GetStatisticsAsync(
        int days = UsageStatistics.DefaultDays,
        CancellationToken cancellationToken = default)
    {
        Requests.Add(new StatisticsRequest { Days = days });
        return StatisticsHandler?.Invoke(days, cancellationToken)
               ?? Task.FromResult(AppTestData.OkStatistics());
    }

    public Task<IpcResponse> GetApplicationsAsync(CancellationToken cancellationToken = default)
    {
        Requests.Add(new ApplicationsRequest());
        return ApplicationsHandler?.Invoke(cancellationToken)
               ?? Task.FromResult(AppTestData.OkApplications());
    }

    public Task<IpcResponse> GetTelegramSettingsAsync(
        string? pin = null,
        CancellationToken cancellationToken = default)
    {
        TelegramSettingsCalls++;
        Requests.Add(new TelegramSettingsRequest { Pin = pin });
        return TelegramSettingsHandler?.Invoke(pin, cancellationToken)
               ?? Task.FromResult(AppTestData.OkTelegramSettings());
    }

    public Task<IpcResponse> SetTelegramTokenAsync(
        string token,
        string? pin = null,
        CancellationToken cancellationToken = default)
    {
        Requests.Add(new SetTelegramTokenRequest { Token = token, Pin = pin });
        return SetTelegramTokenHandler?.Invoke(token, pin, cancellationToken)
               ?? Task.FromResult(AppTestData.OkTelegramSettings(
                   AppTestData.Telegram(
                       tokenConfigured: true,
                       status: TelegramBotStatus.Checking)));
    }

    public Task<IpcResponse> RemoveTelegramTokenAsync(
        string? pin = null,
        CancellationToken cancellationToken = default)
    {
        Requests.Add(new RemoveTelegramTokenRequest { Pin = pin });
        return RemoveTelegramTokenHandler?.Invoke(pin, cancellationToken)
               ?? Task.FromResult(AppTestData.OkTelegramSettings());
    }

    public Task<IpcResponse> CreateTelegramPairingCodeAsync(
        TelegramChatRole role = TelegramChatRole.Parent,
        string? pin = null,
        CancellationToken cancellationToken = default)
    {
        Requests.Add(new CreateTelegramPairingCodeRequest { Role = role, Pin = pin });
        return CreateTelegramPairingCodeHandler?.Invoke(role, pin, cancellationToken)
               ?? Task.FromResult(AppTestData.OkTelegramSettings(
                   AppTestData.Telegram(
                       tokenConfigured: true,
                       status: TelegramBotStatus.Ready,
                       botUsername: "tg_bot",
                       pairingCode: "ABCD2345",
                       pairingCodeExpiresAtUtc: AppTestData.Now.AddMinutes(10))));
    }

    public Task<IpcResponse> UnlinkTelegramChatAsync(
        string? linkId = null,
        string? pin = null,
        CancellationToken cancellationToken = default)
    {
        Requests.Add(new UnlinkTelegramChatRequest { LinkId = linkId, Pin = pin });
        return UnlinkTelegramChatHandler?.Invoke(linkId, pin, cancellationToken)
               ?? Task.FromResult(AppTestData.OkTelegramSettings(
                   AppTestData.Telegram(
                       tokenConfigured: true,
                       status: TelegramBotStatus.Ready,
                       botUsername: "tg_bot")));
    }

    public Task<IpcResponse> SetTelegramNotificationSettingsAsync(
        SetTelegramNotificationSettingsRequest request,
        CancellationToken cancellationToken = default)
    {
        Requests.Add(request);
        return SetTelegramNotificationSettingsHandler?.Invoke(request, cancellationToken)
               ?? Task.FromResult(AppTestData.OkTelegramSettings(
                   new IpcTelegramSettingsSnapshot
                   {
                       TokenConfigured = true,
                       Status = TelegramBotStatus.Ready,
                       BotUsername = "tg_bot",
                       NotifyThresholds = request.NotifyThresholds,
                       NotificationThresholdMinutes = [.. request.NotificationThresholdMinutes],
                       NotifyLimitExhausted = request.NotifyLimitExhausted,
                       NotifyDailySummary = request.NotifyDailySummary,
                       DailySummaryHour = request.DailySummaryHour,
                       DailySummaryMinute = request.DailySummaryMinute,
                       NotifyForbiddenLaunch = request.NotifyForbiddenLaunch,
                   }));
    }

    public Task<IpcResponse> SendTelegramTestMessageAsync(
        string? pin = null,
        CancellationToken cancellationToken = default)
    {
        Requests.Add(new SendTelegramTestMessageRequest { Pin = pin });
        return SendTelegramTestMessageHandler?.Invoke(pin, cancellationToken)
               ?? Task.FromResult(AppTestData.OkTelegramSettings(
                   AppTestData.Telegram(
                       tokenConfigured: true,
                       status: TelegramBotStatus.Ready,
                       botUsername: "tg_bot",
                       pollingState: TelegramPollingState.Active)));
    }

    public Task<IpcResponse> RequestExtraTimeApprovalAsync(
        int minutes = ExtraTimeRequestRules.DefaultMinutes,
        CancellationToken cancellationToken = default)
    {
        Requests.Add(new RequestExtraTimeApprovalRequest { Minutes = minutes });
        return RequestExtraTimeApprovalHandler?.Invoke(minutes, cancellationToken)
            ?? Task.FromResult(AppTestData.OkExtraTimeRequest(minutes: minutes));
    }

    public Task<IpcResponse> GetExtraTimeApprovalStatusAsync(
        string requestId,
        CancellationToken cancellationToken = default)
    {
        ApprovalStatusCalls++;
        Requests.Add(new ExtraTimeApprovalStatusRequest { RequestId = requestId });
        return GetExtraTimeApprovalStatusHandler?.Invoke(requestId, cancellationToken)
            ?? Task.FromResult(AppTestData.OkExtraTimeRequest(id: requestId));
    }

    public Task<IpcResponse> CancelExtraTimeApprovalAsync(
        string requestId,
        CancellationToken cancellationToken = default)
    {
        CancelApprovalCalls++;
        Requests.Add(new CancelExtraTimeApprovalRequest { RequestId = requestId });
        return CancelExtraTimeApprovalHandler?.Invoke(requestId, cancellationToken)
            ?? Task.FromResult(IpcResponse.OkExtraTimeRequest(AppTestData.ExtraTimeRequest(
                id: requestId,
                status: ExtraTimeRequestStatus.Cancelled,
                decidedAtUtc: AppTestData.Now)));
    }

    public Task<IpcResponse> GetUpdateStatusAsync(CancellationToken cancellationToken = default)
    {
        UpdateStatusCalls++;
        Requests.Add(new UpdateStatusRequest());
        return UpdateStatusHandler?.Invoke(cancellationToken)
               ?? Task.FromResult(AppTestData.OkUpdateStatus());
    }

    public Task<IpcResponse> CheckForUpdatesAsync(CancellationToken cancellationToken = default)
    {
        Requests.Add(new CheckForUpdatesRequest());
        return CheckForUpdatesHandler?.Invoke(cancellationToken)
               ?? Task.FromResult(AppTestData.OkUpdateStatus(
                   AppTestData.UpdateStatus(status: UpdateCheckStatus.Checking)));
    }

    public Task<IpcResponse> SetUpdateAutoCheckAsync(
        bool enabled,
        CancellationToken cancellationToken = default)
    {
        Requests.Add(new SetUpdateAutoCheckRequest { Enabled = enabled });
        return SetUpdateAutoCheckHandler?.Invoke(enabled, cancellationToken)
               ?? Task.FromResult(AppTestData.OkUpdateStatus(
                   AppTestData.UpdateStatus(autoCheckEnabled: enabled)));
    }
}

internal sealed class FakeClipboardService : IClipboardService
{
    public List<string> CopiedTexts { get; } = [];

    public Exception? Error { get; set; }

    public void SetText(string text)
    {
        if (Error is not null)
        {
            throw Error;
        }

        CopiedTexts.Add(text);
    }
}

internal sealed class FakeExternalLinkService : IExternalLinkService
{
    public List<string> OpenedUrls { get; } = [];

    public bool Result { get; set; } = true;

    public Exception? Error { get; set; }

    public bool TryOpen(string url)
    {
        if (Error is not null)
        {
            throw Error;
        }

        if (!Result)
        {
            return false;
        }

        OpenedUrls.Add(url);
        return true;
    }
}

/// <summary>
/// Управляемые часы для проверки периодического обновления через Task.Delay(TimeProvider):
/// таймеры срабатывают только при явном Advance.
/// </summary>
internal sealed class ManualAppTimeProvider : TimeProvider
{
    private readonly object _gate = new();
    private readonly List<ManualTimer> _timers = [];
    private DateTimeOffset _utcNow;

    public ManualAppTimeProvider(DateTimeOffset? start = null)
    {
        _utcNow = start ?? AppTestData.Now;
    }

    public override DateTimeOffset GetUtcNow()
    {
        lock (_gate)
        {
            return _utcNow;
        }
    }

    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;

    /// <summary>Есть ли таймер с ещё не наступившим сроком (для надёжной синхронизации тестов).</summary>
    public bool HasPendingTimer
    {
        get
        {
            lock (_gate)
            {
                return _timers.Any(timer => timer.HasPendingDue);
            }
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

    private sealed class ManualTimer : ITimer
    {
        private readonly ManualAppTimeProvider _provider;
        private readonly TimerCallback _callback;
        private readonly object? _state;
        private DateTimeOffset? _due;
        private TimeSpan _period = Timeout.InfiniteTimeSpan;
        private bool _disposed;

        public ManualTimer(ManualAppTimeProvider provider, TimerCallback callback, object? state)
        {
            _provider = provider;
            _callback = callback;
            _state = state;
        }

        public bool HasPendingDue => !_disposed && _due is not null;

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

internal sealed class FakePinPromptService : IPinPromptService
{
    public Queue<string?> Responses { get; } = new();

    public List<PinPromptRequest> Requests { get; } = [];

    public Task<string?> RequestPinAsync(
        PinPromptRequest request,
        CancellationToken cancellationToken = default)
    {
        Requests.Add(request);
        return Task.FromResult(Responses.Count > 0 ? Responses.Dequeue() : null);
    }
}

internal sealed class FakeNotificationService : IUserNotificationService
{
    public List<(string Title, string Message)> Infos { get; } = [];

    public List<(string Title, string Message)> Warnings { get; } = [];

    public List<(string Title, string Message)> Errors { get; } = [];

    public void ShowInfo(string title, string message) => Infos.Add((title, message));

    public void ShowWarning(string title, string message) => Warnings.Add((title, message));

    public void ShowError(string title, string message) => Errors.Add((title, message));
}

internal sealed class FakeNavigation : IAppNavigation
{
    public int ShowMainCalls { get; private set; }

    public int HideMainCalls { get; private set; }

    public int ShutdownCalls { get; private set; }

    public void ShowMainWindow() => ShowMainCalls++;

    public void HideMainWindow() => HideMainCalls++;

    public int ShowExhaustedCalls { get; private set; }

    public void ShowExhaustedWindow() => ShowExhaustedCalls++;

    public int ShowExtraTimeDialogCalls { get; private set; }

    public Func<Task>? ShowExtraTimeDialogHandler { get; set; }

    public Task ShowExtraTimeDialogAsync()
    {
        ShowExtraTimeDialogCalls++;
        return ShowExtraTimeDialogHandler?.Invoke() ?? Task.CompletedTask;
    }

    public void ShutdownApp() => ShutdownCalls++;

    public List<SettingsTab> OpenedSettings { get; } = [];

    public Func<SettingsTab, Task>? OpenSettingsHandler { get; set; }

    public Task OpenSettingsAsync(SettingsTab tab)
    {
        OpenedSettings.Add(tab);
        return OpenSettingsHandler?.Invoke(tab) ?? Task.CompletedTask;
    }
}

internal sealed class FakeConfirmationService : IConfirmationService
{
    public bool Result { get; set; } = true;

    public List<(string Title, string Message)> Requests { get; } = [];

    public bool Confirm(string title, string message)
    {
        Requests.Add((title, message));
        return Result;
    }
}

internal sealed class FakeSettingsAccessService : ISettingsAccessService
{
    public List<SettingsTab> RequestedTabs { get; } = [];

    public Task OpenSettingsAsync(SettingsTab tab, CancellationToken cancellationToken = default)
    {
        RequestedTabs.Add(tab);
        return Task.CompletedTask;
    }
}

internal sealed class FakeFilePickerService : IFilePickerService
{
    public string? Path { get; set; }

    public int Calls { get; private set; }

    public string? PickExecutableFile()
    {
        Calls++;
        return Path;
    }
}

internal sealed class FakeApplicationIconProvider : IApplicationIconProvider
{
    public Dictionary<string, object?> Icons { get; } = new(StringComparer.OrdinalIgnoreCase);

    public object? FallbackIcon { get; set; }

    public List<string> RequestedPaths { get; } = [];

    public object? GetIcon(string executablePath)
    {
        RequestedPaths.Add(executablePath);
        return Icons.TryGetValue(executablePath, out var icon) ? icon : FallbackIcon;
    }
}
