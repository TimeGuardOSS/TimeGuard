using TimeGuard.Ipc;
using TimeGuard.Ipc.Contracts;
using TimeGuard.Service.Ipc.Commands;

namespace TimeGuard.Service.Tests.Ipc;

public sealed class TelegramSettingsCommandHandlerTests
{
    private const string Token = "123456789:ABCDEFGHIJKLMNOPQRSTUVWXYZ_abcdefghi-123";

    [Fact]
    public void Telegram_settings_handler_returns_safe_snapshot_from_service()
    {
        var service = new FakeTelegramBotService
        {
            Snapshot = new IpcTelegramSettingsSnapshot
            {
                TokenConfigured = true,
                Status = TelegramBotStatus.Ready,
                BotUsername = "TimeGuardTestBot",
                IsChatLinked = true,
                LinkedChatTitle = "Родитель",
            },
        };
        var handler = new TelegramSettingsCommandHandler(service);

        var response = handler.Handle(
            new TelegramSettingsRequest(),
            FakeClientIdentityProvider.Admin);

        Assert.True(response.Success);
        Assert.Same(service.Snapshot, response.TelegramSettings);
        Assert.Equal(typeof(TelegramSettingsRequest), handler.RequestType);
    }

    [Fact]
    public void Set_token_handler_delegates_and_returns_immediate_snapshot()
    {
        var service = new FakeTelegramBotService
        {
            Snapshot = new IpcTelegramSettingsSnapshot
            {
                TokenConfigured = true,
                Status = TelegramBotStatus.Checking,
            },
        };
        var handler = new SetTelegramTokenCommandHandler(service);

        var response = handler.Handle(
            new SetTelegramTokenRequest { Token = "  " + Token + "  " },
            FakeClientIdentityProvider.Admin);

        Assert.True(response.Success);
        Assert.Equal("  " + Token + "  ", service.LastSetToken);
        Assert.Equal(TelegramBotStatus.Checking, response.TelegramSettings!.Status);
        Assert.Equal(typeof(SetTelegramTokenRequest), handler.RequestType);
    }

    [Fact]
    public void Remove_token_and_unlink_chat_handlers_delegate_and_return_snapshot()
    {
        var service = new FakeTelegramBotService();
        var remove = new RemoveTelegramTokenCommandHandler(service);
        var unlink = new UnlinkTelegramChatCommandHandler(service);

        var removeResponse = remove.Handle(
            new RemoveTelegramTokenRequest(),
            FakeClientIdentityProvider.Admin);
        var unlinkResponse = unlink.Handle(
            new UnlinkTelegramChatRequest(),
            FakeClientIdentityProvider.Admin);

        Assert.True(removeResponse.Success);
        Assert.True(unlinkResponse.Success);
        Assert.Equal(1, service.RemoveCalls);
        Assert.Equal(1, service.UnlinkCalls);
        Assert.Same(service.Snapshot, removeResponse.TelegramSettings);
        Assert.Same(service.Snapshot, unlinkResponse.TelegramSettings);
        Assert.Equal(typeof(RemoveTelegramTokenRequest), remove.RequestType);
        Assert.Equal(typeof(UnlinkTelegramChatRequest), unlink.RequestType);
    }

    [Fact]
    public void Set_notification_settings_handler_delegates_and_returns_snapshot()
    {
        var service = new FakeTelegramBotService();
        var handler = new SetTelegramNotificationSettingsCommandHandler(service);

        var response = handler.Handle(
            new SetTelegramNotificationSettingsRequest
            {
                Pin = "4826",
                NotifyThresholds = false,
                NotificationThresholdMinutes = [30, 10],
                NotifyLimitExhausted = false,
                NotifyDailySummary = false,
                DailySummaryHour = 22,
                DailySummaryMinute = 15,
                NotifyForbiddenLaunch = true,
            },
            FakeClientIdentityProvider.Admin);

        Assert.True(response.Success);
        var saved = Assert.IsType<TimeGuard.Service.Telegram.TelegramNotificationSettings>(
            service.LastNotificationSettings);
        Assert.False(saved.NotifyThresholds);
        Assert.Equal([30, 10], saved.ThresholdMinutes);
        Assert.False(saved.NotifyLimitExhausted);
        Assert.False(saved.NotifyDailySummary);
        Assert.Equal(22, saved.DailySummaryHour);
        Assert.Equal(15, saved.DailySummaryMinute);
        Assert.True(saved.NotifyForbiddenLaunch);
        Assert.Equal(30, Assert.Single(response.TelegramSettings!.NotificationThresholdMinutes, value => value == 30));
        Assert.True(response.TelegramSettings.NotifyForbiddenLaunch);
        Assert.Equal(typeof(SetTelegramNotificationSettingsRequest), handler.RequestType);

        Assert.Throws<ArgumentException>(() => handler.Handle(
            new SetTelegramNotificationSettingsRequest { NotificationThresholdMinutes = null! },
            FakeClientIdentityProvider.Admin));
    }

    [Fact]
    public void Create_pairing_code_handler_returns_snapshot_or_invalid_request_error()
    {
        var service = new FakeTelegramBotService
        {
            Snapshot = new IpcTelegramSettingsSnapshot
            {
                TokenConfigured = true,
                Status = TelegramBotStatus.Ready,
                PairingCode = "ABCD2345",
            },
        };
        var handler = new CreateTelegramPairingCodeCommandHandler(service);

        var success = handler.Handle(
            new CreateTelegramPairingCodeRequest(),
            FakeClientIdentityProvider.Admin);

        Assert.True(success.Success);
        Assert.Equal("ABCD2345", success.TelegramSettings!.PairingCode);

        service.PairingCodeError = () => new InvalidOperationException("Сначала задайте токен.");
        var failed = handler.Handle(
            new CreateTelegramPairingCodeRequest(),
            FakeClientIdentityProvider.Admin);

        Assert.False(failed.Success);
        Assert.Equal(IpcErrorCodes.InvalidRequest, failed.ErrorCode);
        Assert.Contains("токен", failed.ErrorMessage);
        Assert.Equal(2, service.CreatePairingCodeCalls);
        Assert.Equal(typeof(CreateTelegramPairingCodeRequest), handler.RequestType);
    }
}
