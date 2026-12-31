using TimeGuard.Core;
using TimeGuard.Ipc.Contracts;
using TimeGuard.Service.Telegram;

namespace TimeGuard.Service.Tests.Telegram;

public sealed class TelegramBotServiceTests
{
    private const string TokenA = "123456789:ABCDEFGHIJKLMNOPQRSTUVWXYZ_abcdefghi-123";
    private const string TokenB = "987654321:ZYXWVUTSRQPONMLKJIHGFEDCBA_987654321-zyx";
    private const long ChatId = 987654321;
    private const string ChildSid = "S-1-5-21-1000-2000-3000-1001";

    private static TelegramSettings LinkedSettings() => new()
    {
        Token = TokenA,
        BotUsername = "TimeGuardTestBot",
        ChatId = ChatId,
        ChatTitle = "Родитель",
    };

    private static ExtraTimeRequestsData RequestsWithPendingAndApproved(DateTimeOffset now)
    {
        var pending = new ExtraTimeRequestEntry
        {
            Request = ExtraTimeRequestRules.Create("req-pending", ChildSid, 15, now),
            TelegramMessageId = 10,
        };
        var approved = new ExtraTimeRequestEntry
        {
            Request = ExtraTimeRequestRules.Create("req-approved", ChildSid, 30, now.AddMinutes(-20)),
            TelegramMessageId = 11,
        };
        ExtraTimeRequestRules.Transition(
            approved.Request,
            ExtraTimeRequestStatus.Approved,
            now.AddMinutes(-19));
        return new ExtraTimeRequestsData { Requests = [pending, approved] };
    }

    [Fact]
    public void Empty_initialize_exposes_safe_not_configured_snapshot()
    {
        using var context = new TelegramBotTestContext();

        var snapshot = context.Service.GetSnapshot();

        Assert.False(snapshot.TokenConfigured);
        Assert.Equal(TelegramBotStatus.NotConfigured, snapshot.Status);
        Assert.Null(snapshot.BotUsername);
        Assert.Null(snapshot.LastError);
        Assert.False(snapshot.IsChatLinked);
        Assert.Null(snapshot.LinkedChatTitle);
        Assert.Null(snapshot.PairingCode);
        Assert.Null(snapshot.PairingCodeExpiresAtUtc);
        Assert.Equal(TelegramPollingState.Stopped, snapshot.PollingState);
        Assert.Null(snapshot.LastPollingSuccessAtUtc);
        Assert.Null(snapshot.LastPollingError);
        Assert.Null(snapshot.LastPollingErrorAtUtc);
        Assert.Contains(snapshot.Commands, command => command.Command == "/start");
        Assert.Contains(snapshot.Commands, command => command.Command == "/status");
        Assert.Contains(snapshot.Commands, command => command.Command == "/help");
        Assert.False(context.Service.IsApprovalAvailable);
        Assert.Equal(TelegramPairingOutcome.NotConfigured, context.Service.TryLinkChat("ABCD2345", ChatId, "Родитель"));
        Assert.Throws<InvalidOperationException>(() => context.Service.CreatePairingCode());
    }

    [Fact]
    public void SetToken_saves_token_and_returns_checking_status_without_network_call()
    {
        using var context = new TelegramBotTestContext();

        context.Service.SetToken("  " + TokenA + "  ");

        var snapshot = context.Service.GetSnapshot();
        Assert.True(snapshot.TokenConfigured);
        Assert.Equal(TelegramBotStatus.Checking, snapshot.Status);
        Assert.Null(snapshot.BotUsername);
        Assert.Null(snapshot.LastError);
        Assert.Equal(TelegramPollingState.Starting, snapshot.PollingState);
        Assert.Null(snapshot.LastPollingSuccessAtUtc);
        Assert.Null(snapshot.LastPollingError);
        Assert.False(snapshot.IsChatLinked);
        Assert.Equal(TokenA, context.LoadSettings().Token);
        Assert.Empty(context.Client.GetMeTokens);

        Assert.Throws<ArgumentException>(() => context.Service.SetToken("not-a-token"));
        Assert.Throws<ArgumentException>(() => context.Service.SetToken("   "));
        Assert.Equal(TokenA, context.LoadSettings().Token);
    }

    [Fact]
    public void Pairing_code_lives_ten_minutes_and_expired_code_is_rejected()
    {
        using var context = new TelegramBotTestContext();
        context.Service.SetToken(TokenA);

        var snapshot = context.Service.CreatePairingCode();

        Assert.NotNull(snapshot.PairingCode);
        Assert.Equal(8, snapshot.PairingCode!.Length);
        Assert.Matches("^[A-Z2-9]{8}$", snapshot.PairingCode);
        var expiresAt = context.Time.UtcNow.AddMinutes(10);
        Assert.Equal(expiresAt, snapshot.PairingCodeExpiresAtUtc);
        Assert.Equal(snapshot.PairingCode, context.Service.GetSnapshot().PairingCode);

        context.Time.Advance(TimeSpan.FromMinutes(9).Add(TimeSpan.FromSeconds(59)));
        Assert.Equal(snapshot.PairingCode, context.Service.GetSnapshot().PairingCode);

        context.Time.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(
            TelegramPairingOutcome.ExpiredCode,
            context.Service.TryLinkChat(snapshot.PairingCode, ChatId, "Родитель"));
        var expired = context.Service.GetSnapshot();
        Assert.Null(expired.PairingCode);
        Assert.Null(expired.PairingCodeExpiresAtUtc);
        Assert.False(expired.IsChatLinked);
        Assert.Null(context.LoadSettings().ChatId);
    }

    [Fact]
    public void Valid_code_links_one_chat_and_is_single_use()
    {
        using var context = new TelegramBotTestContext();
        context.Service.SetToken(TokenA);
        var code = context.Service.CreatePairingCode().PairingCode!;

        Assert.Equal(
            TelegramPairingOutcome.InvalidCode,
            context.Service.TryLinkChat("WRONG234", ChatId, "Родитель"));
        Assert.False(context.Service.GetSnapshot().IsChatLinked);
        Assert.Equal(code, context.Service.GetSnapshot().PairingCode);

        var linked = context.Service.TryLinkChat("  " + code.ToLowerInvariant() + "  ", ChatId, "  Родитель  ");

        Assert.Equal(TelegramPairingOutcome.Linked, linked);
        var snapshot = context.Service.GetSnapshot();
        Assert.True(snapshot.IsChatLinked);
        Assert.Equal("Родитель", snapshot.LinkedChatTitle);
        Assert.Null(snapshot.PairingCode);
        Assert.Null(snapshot.PairingCodeExpiresAtUtc);
        var stored = context.LoadSettings();
        Assert.Equal(TokenA, stored.Token);
        Assert.Equal(ChatId, stored.ChatId);
        Assert.Equal("Родитель", stored.ChatTitle);

        Assert.Equal(
            TelegramPairingOutcome.AlreadyLinked,
            context.Service.TryLinkChat(code, ChatId, "Родитель"));
        Assert.Equal(
            TelegramPairingOutcome.InvalidCode,
            context.Service.TryLinkChat(code, ChatId + 1, "Чужой чат"));
        var afterRetry = context.Service.GetSnapshot();
        Assert.Equal(ChatId, context.LoadSettings().ChatId);
        Assert.Equal("Родитель", afterRetry.LinkedChatTitle);
    }

    [Fact]
    public void SetToken_change_and_remove_reset_pairing_and_cancel_only_pending_requests()
    {
        using var context = new TelegramBotTestContext(
            initialSettings: LinkedSettings(),
            initialRequests: RequestsWithPendingAndApproved(
                new DateTimeOffset(2026, 12, 28, 10, 0, 0, TimeSpan.Zero)));

        context.Service.SetToken(TokenB);

        var snapshot = context.Service.GetSnapshot();
        Assert.True(snapshot.TokenConfigured);
        Assert.Equal(TelegramBotStatus.Checking, snapshot.Status);
        Assert.Null(snapshot.BotUsername);
        Assert.False(snapshot.IsChatLinked);
        Assert.Null(snapshot.LinkedChatTitle);
        var stored = context.LoadSettings();
        Assert.Equal(TokenB, stored.Token);
        Assert.Null(stored.BotUsername);
        Assert.Null(stored.ChatId);
        Assert.Null(stored.ChatTitle);

        var requests = context.LoadRequests();
        Assert.Equal(ExtraTimeRequestStatus.Cancelled, requests.Requests[0].Request.Status);
        Assert.Equal(context.Time.UtcNow, requests.Requests[0].Request.DecidedAtUtc);
        Assert.Equal(ExtraTimeRequestStatus.Approved, requests.Requests[1].Request.Status);

        var code = context.Service.CreatePairingCode().PairingCode!;
        context.Service.SetToken(TokenA);
        Assert.Null(context.Service.GetSnapshot().PairingCode);
        Assert.Equal(
            TelegramPairingOutcome.InvalidCode,
            context.Service.TryLinkChat(code, ChatId, "Родитель"));
        Assert.False(context.Service.GetSnapshot().IsChatLinked);
    }

    [Fact]
    public void RemoveToken_clears_token_chat_code_and_cancels_pending()
    {
        var now = new DateTimeOffset(2026, 12, 28, 10, 0, 0, TimeSpan.Zero);
        using var context = new TelegramBotTestContext(
            initialSettings: LinkedSettings(),
            initialRequests: RequestsWithPendingAndApproved(now));

        context.Service.RemoveToken();

        var snapshot = context.Service.GetSnapshot();
        Assert.False(snapshot.TokenConfigured);
        Assert.Equal(TelegramBotStatus.NotConfigured, snapshot.Status);
        Assert.Null(snapshot.BotUsername);
        Assert.False(snapshot.IsChatLinked);
        Assert.Null(snapshot.PairingCode);
        var stored = context.LoadSettings();
        Assert.Null(stored.Token);
        Assert.Null(stored.BotUsername);
        Assert.Null(stored.ChatId);
        Assert.Null(stored.ChatTitle);
        var requests = context.LoadRequests();
        Assert.Equal(ExtraTimeRequestStatus.Cancelled, requests.Requests[0].Request.Status);
        Assert.Equal(ExtraTimeRequestStatus.Approved, requests.Requests[1].Request.Status);
    }

    [Fact]
    public void UnlinkChat_resets_link_and_cancels_active_requests_but_keeps_token()
    {
        var now = new DateTimeOffset(2026, 12, 28, 10, 0, 0, TimeSpan.Zero);
        using var context = new TelegramBotTestContext(
            initialSettings: LinkedSettings(),
            initialRequests: RequestsWithPendingAndApproved(now));

        context.Service.UnlinkChat();

        var snapshot = context.Service.GetSnapshot();
        Assert.True(snapshot.TokenConfigured);
        Assert.False(snapshot.IsChatLinked);
        Assert.Null(snapshot.LinkedChatTitle);
        var stored = context.LoadSettings();
        Assert.Equal(TokenA, stored.Token);
        Assert.Equal("TimeGuardTestBot", stored.BotUsername);
        Assert.Null(stored.ChatId);
        Assert.Null(stored.ChatTitle);
        var requests = context.LoadRequests();
        Assert.Equal(ExtraTimeRequestStatus.Cancelled, requests.Requests[0].Request.Status);
        Assert.Equal(now, requests.Requests[0].Request.DecidedAtUtc);
        Assert.Equal(ExtraTimeRequestStatus.Approved, requests.Requests[1].Request.Status);
    }

    [Fact]
    public void Approval_available_requires_ready_status_and_linked_chat_and_errors_are_redacted()
    {
        using var context = new TelegramBotTestContext();
        context.Service.SetToken(TokenA);
        var code = context.Service.CreatePairingCode().PairingCode!;
        Assert.Equal(TelegramPairingOutcome.Linked, context.Service.TryLinkChat(code, ChatId, "Родитель"));
        Assert.False(context.Service.IsApprovalAvailable);

        Assert.True(context.Service.ReportTokenValid(TokenA, "TimeGuardTestBot"));
        var ready = context.Service.GetSnapshot();
        Assert.Equal(TelegramBotStatus.Ready, ready.Status);
        Assert.Equal("TimeGuardTestBot", ready.BotUsername);
        Assert.Null(ready.LastError);
        Assert.Equal(TelegramPollingState.Starting, ready.PollingState);
        Assert.True(context.Service.IsApprovalAvailable);

        context.Service.ReportError(TokenA, $"Сбой запроса с токеном {TokenA}");
        var failed = context.Service.GetSnapshot();
        Assert.Equal(TelegramBotStatus.Error, failed.Status);
        Assert.Equal(TelegramPollingState.Stopped, failed.PollingState);
        Assert.NotNull(failed.LastError);
        Assert.DoesNotContain(TokenA, failed.LastError);
        Assert.Contains("***", failed.LastError);
        Assert.False(context.Service.IsApprovalAvailable);

        context.Service.ReportPollingRecovered(TokenA);
        var recovered = context.Service.GetSnapshot();
        Assert.Equal(TelegramBotStatus.Ready, recovered.Status);
        Assert.Equal(TelegramPollingState.Active, recovered.PollingState);
        Assert.Equal(context.Time.UtcNow, recovered.LastPollingSuccessAtUtc);
        Assert.Null(recovered.LastError);
        Assert.True(context.Service.IsApprovalAvailable);
    }

    [Fact]
    public void Polling_error_records_time_and_survives_recovery_until_token_changes()
    {
        using var context = new TelegramBotTestContext(initialSettings: LinkedSettings());
        context.Service.ReportTokenValid(TokenA, "TimeGuardTestBot");

        context.Service.ReportPollingRecovered(TokenA);
        var firstSuccessAt = context.Time.UtcNow;
        var active = context.Service.GetSnapshot();
        Assert.Equal(TelegramPollingState.Active, active.PollingState);
        Assert.Equal(firstSuccessAt, active.LastPollingSuccessAtUtc);
        Assert.Null(active.LastPollingError);
        Assert.Null(active.LastPollingErrorAtUtc);

        context.Time.Advance(TimeSpan.FromSeconds(30));
        context.Service.ReportPollingError(TokenA, $"Нет связи с токеном {TokenA}");
        var failed = context.Service.GetSnapshot();
        Assert.Equal(TelegramBotStatus.Error, failed.Status);
        Assert.Equal(TelegramPollingState.Error, failed.PollingState);
        Assert.Equal(firstSuccessAt, failed.LastPollingSuccessAtUtc);
        Assert.NotNull(failed.LastPollingError);
        Assert.DoesNotContain(TokenA, failed.LastPollingError);
        Assert.Contains("***", failed.LastPollingError);
        Assert.Equal(context.Time.UtcNow, failed.LastPollingErrorAtUtc);
        Assert.False(context.Service.IsApprovalAvailable);

        context.Time.Advance(TimeSpan.FromSeconds(5));
        context.Service.ReportPollingRecovered(TokenA);
        var recovered = context.Service.GetSnapshot();
        Assert.Equal(TelegramBotStatus.Ready, recovered.Status);
        Assert.Equal(TelegramPollingState.Active, recovered.PollingState);
        Assert.Equal(context.Time.UtcNow, recovered.LastPollingSuccessAtUtc);
        Assert.Null(recovered.LastError);
        Assert.NotNull(recovered.LastPollingError);
        Assert.Contains("***", recovered.LastPollingError);
        Assert.Equal(failed.LastPollingErrorAtUtc, recovered.LastPollingErrorAtUtc);
        Assert.True(context.Service.IsApprovalAvailable);

        context.Service.SetToken(TokenB);
        var afterTokenChange = context.Service.GetSnapshot();
        Assert.Equal(TelegramPollingState.Starting, afterTokenChange.PollingState);
        Assert.Null(afterTokenChange.LastPollingSuccessAtUtc);
        Assert.Null(afterTokenChange.LastPollingError);
        Assert.Null(afterTokenChange.LastPollingErrorAtUtc);
    }

    [Fact]
    public void UpdateNotificationSettings_persists_and_snapshot_reflects_values()
    {
        using var context = new TelegramBotTestContext(initialSettings: LinkedSettings());

        var defaults = context.Service.GetNotificationSettings();
        Assert.True(defaults.NotifyThresholds);
        Assert.Equal([10, 5, 1], defaults.ThresholdMinutes);
        Assert.True(defaults.NotifyLimitExhausted);
        Assert.True(defaults.NotifyDailySummary);
        Assert.Equal(21, defaults.DailySummaryHour);
        Assert.Equal(0, defaults.DailySummaryMinute);
        Assert.False(defaults.NotifyForbiddenLaunch);

        var updated = new TelegramNotificationSettings(
            NotifyThresholds: false,
            ThresholdMinutes: [30, 10],
            NotifyLimitExhausted: false,
            NotifyDailySummary: false,
            DailySummaryHour: 22,
            DailySummaryMinute: 15,
            NotifyForbiddenLaunch: true);
        context.Service.UpdateNotificationSettings(updated);

        var snapshot = context.Service.GetSnapshot();
        Assert.False(snapshot.NotifyThresholds);
        Assert.Equal([30, 10], snapshot.NotificationThresholdMinutes);
        Assert.False(snapshot.NotifyLimitExhausted);
        Assert.False(snapshot.NotifyDailySummary);
        Assert.Equal(22, snapshot.DailySummaryHour);
        Assert.Equal(15, snapshot.DailySummaryMinute);
        Assert.True(snapshot.NotifyForbiddenLaunch);

        var stored = context.LoadSettings();
        Assert.Equal(TokenA, stored.Token);
        Assert.Equal(ChatId, stored.ChatId);
        Assert.False(stored.NotifyThresholds);
        Assert.Equal([30, 10], stored.NotificationThresholdMinutes);
        Assert.Equal(22, stored.DailySummaryHour);
        Assert.Equal(15, stored.DailySummaryMinute);
        Assert.True(stored.NotifyForbiddenLaunch);

        var loaded = context.Service.GetNotificationSettings();
        Assert.Equal([30, 10], loaded.ThresholdMinutes);
        Assert.Equal(
            updated with { ThresholdMinutes = [] },
            loaded with { ThresholdMinutes = [] });

        Assert.Throws<InvalidDataException>(() => context.Service.UpdateNotificationSettings(
            updated with { ThresholdMinutes = [5, 10] }));
        Assert.Equal([30, 10], context.Service.GetNotificationSettings().ThresholdMinutes);
    }
}
