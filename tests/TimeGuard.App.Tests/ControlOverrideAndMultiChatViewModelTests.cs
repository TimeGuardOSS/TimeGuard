using TimeGuard.Agent;
using TimeGuard.App.Core.Services;
using TimeGuard.App.Core.ViewModels;
using TimeGuard.Core;
using TimeGuard.Ipc.Contracts;

namespace TimeGuard.App.Tests;

public sealed class ControlOverrideAndMultiChatViewModelTests
{
    [Fact]
    public async Task Limits_override_commands_send_pin_and_validate_pause_hours()
    {
        var client = new FakeAgentServiceClient();
        var vm = new SettingsLimitsViewModel(client);
        vm.Initialize(
            AppTestData.Status(
                controlOverride: ControlOverrideKind.Pause,
                controlOverrideExpiresLocal: new DateTime(2026, 12, 26, 15, 30, 0)),
            "4826");

        Assert.True(vm.HasControlOverride);
        Assert.True(vm.IsControlPaused);
        Assert.Contains("до 26.12 в 15:30", vm.ControlOverrideText);
        Assert.True(vm.CancelControlOverrideCommand.CanExecute(null));

        vm.PauseHoursText = "0";
        Assert.False(await vm.GrantControlPauseAsync());
        Assert.Contains("от 1 до 72", vm.StatusMessage);
        vm.PauseHoursText = "73";
        Assert.False(await vm.GrantControlPauseAsync());
        Assert.Empty(client.Requests);

        vm.PauseHoursText = "3";
        Assert.True(await vm.GrantControlPauseAsync());
        var pause = Assert.IsType<GrantControlPauseRequest>(
            Assert.Single(client.Requests.OfType<GrantControlPauseRequest>()));
        Assert.Equal(180, pause.Minutes);
        Assert.Equal("4826", pause.Pin);

        Assert.True(await vm.GrantBonusDayAsync());
        Assert.Equal("4826", Assert.Single(client.Requests.OfType<GrantBonusDayRequest>()).Pin);

        Assert.True(await vm.CancelControlOverrideAsync());
        Assert.Equal(
            "4826",
            Assert.Single(client.Requests.OfType<CancelControlOverrideRequest>()).Pin);
    }

    [Fact]
    public void Agent_status_shows_active_override_without_exhausted_alert()
    {
        var vm = new AgentStatusViewModel(
            new AgentSessionInfo(2, @"TESTPC\TestChild", "S-1-5-21-1", IsAdministrator: false),
            new FakeAgentServiceClient(),
            new FakePinPromptService(),
            new FakeNotificationService(),
            new FakeNavigation(),
            new FakeSettingsAccessService());
        var status = AppTestData.Summary(
            controlOverride: ControlOverrideKind.BonusDay,
            controlOverrideExpiresLocal: new DateTime(2026, 12, 27, 4, 0, 0));

        vm.ApplyStatus(status);

        Assert.True(vm.HasControlOverride);
        Assert.True(vm.IsBonusDay);
        Assert.Equal("Безлимит на сегодня до 04:00", vm.ControlOverrideText);
        Assert.Contains("Безлимит на сегодня", vm.StatusSummary);
        Assert.Contains("до 04:00", vm.StatusSummary);
    }

    [Fact]
    public async Task Telegram_view_model_lists_multiple_chats_and_unlinks_selected_chat()
    {
        var client = new FakeAgentServiceClient();
        using var vm = new SettingsTelegramViewModel(client, new FakeClipboardService());
        vm.Initialize(
            AppTestData.Telegram(
                tokenConfigured: true,
                status: TelegramBotStatus.Ready,
                botUsername: "tg_bot",
                linkedChats:
                [
                    new IpcTelegramChatSnapshot
                    {
                        LinkId = "primary",
                        Title = "Родитель",
                        Role = TelegramChatRole.Parent,
                    },
                    new IpcTelegramChatSnapshot
                    {
                        LinkId = "obs-1",
                        Title = "Бабушка",
                        Role = TelegramChatRole.Observer,
                    },
                ],
                isChatLinked: true,
                linkedChatTitle: "Родитель"),
            "4826");

        Assert.Equal(2, vm.LinkedChats.Count);
        Assert.True(vm.HasMultipleChats);
        Assert.True(vm.HasParentChat);
        Assert.Contains(vm.LinkedChats, chat => chat.RoleText.Contains("Наблюдатель"));
        Assert.True(vm.UnlinkChatLinkCommand.CanExecute("obs-1"));

        Assert.True(await vm.UnlinkChatAsync("obs-1"));
        var unlink = Assert.IsType<UnlinkTelegramChatRequest>(
            Assert.Single(client.Requests.OfType<UnlinkTelegramChatRequest>()));
        Assert.Equal("obs-1", unlink.LinkId);
        Assert.Equal("4826", unlink.Pin);
    }

    [Fact]
    public async Task Telegram_view_model_creates_observer_code_and_respects_chat_limit()
    {
        var client = new FakeAgentServiceClient();
        using var vm = new SettingsTelegramViewModel(client, new FakeClipboardService());
        vm.Initialize(
            AppTestData.Telegram(
                tokenConfigured: true,
                status: TelegramBotStatus.Ready,
                botUsername: "tg_bot",
                isChatLinked: true,
                linkedChats:
                [
                    new IpcTelegramChatSnapshot
                    {
                        LinkId = "primary",
                        Title = "Родитель",
                        Role = TelegramChatRole.Parent,
                    },
                ]),
            "4826");

        Assert.True(await vm.CreatePairingCodeAsync(TelegramChatRole.Observer));
        var request = Assert.IsType<CreateTelegramPairingCodeRequest>(
            Assert.Single(client.Requests.OfType<CreateTelegramPairingCodeRequest>()));
        Assert.Equal(TelegramChatRole.Observer, request.Role);
        Assert.Equal("4826", request.Pin);
        Assert.Contains("наблюдателя", vm.StatusMessage);

        vm.Initialize(
            AppTestData.Telegram(
                tokenConfigured: true,
                status: TelegramBotStatus.Ready,
                botUsername: "tg_bot",
                isChatLinked: true,
                linkedChats:
                [
                    new IpcTelegramChatSnapshot { LinkId = "1", Title = "1", Role = TelegramChatRole.Parent },
                    new IpcTelegramChatSnapshot { LinkId = "2", Title = "2", Role = TelegramChatRole.Parent },
                    new IpcTelegramChatSnapshot { LinkId = "3", Title = "3", Role = TelegramChatRole.Observer },
                    new IpcTelegramChatSnapshot { LinkId = "4", Title = "4", Role = TelegramChatRole.Observer },
                ]),
            "4826");

        Assert.True(vm.IsChatLimitReached);
        Assert.False(vm.CanCreatePairingCode);
        Assert.False(await vm.CreatePairingCodeAsync(TelegramChatRole.Parent));
        Assert.Contains("максимальное число чатов", vm.StatusMessage);
    }
}
