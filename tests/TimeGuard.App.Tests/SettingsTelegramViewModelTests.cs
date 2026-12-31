using TimeGuard.Agent;
using TimeGuard.App.Core.Services;
using TimeGuard.App.Core.ViewModels;
using TimeGuard.Ipc;
using TimeGuard.Ipc.Contracts;

namespace TimeGuard.App.Tests;

public sealed class SettingsTelegramViewModelTests
{
    private const string ValidToken = "123456789:ABCDEFGHIJKLMNOPQRSTUVWXYZ_abcdefghi-123";
    private const string PairingCode = "ABCD2345";

    private static SettingsTelegramViewModel Create(
        FakeAgentServiceClient client,
        FakeClipboardService? clipboard = null,
        ManualAppTimeProvider? time = null,
        FakeExternalLinkService? links = null) =>
        new(
            client,
            clipboard ?? new FakeClipboardService(),
            time ?? new ManualAppTimeProvider(),
            links ?? new FakeExternalLinkService());

    [Fact]
    public void Initialize_without_token_shows_empty_state_and_disables_actions()
    {
        var client = new FakeAgentServiceClient();
        using var vm = Create(client);

        vm.Initialize(AppTestData.Telegram(), "4826");

        Assert.False(vm.IsTokenConfigured);
        Assert.Equal(TelegramBotStatus.NotConfigured, vm.Status);
        Assert.Equal("Токен не задан", vm.TokenStatusTitle);
        Assert.False(vm.IsCheckingToken);
        Assert.False(vm.IsReady);
        Assert.False(vm.HasTokenError);
        Assert.Equal(string.Empty, vm.TokenErrorText);
        Assert.False(vm.HasBotUsername);
        Assert.Equal(string.Empty, vm.BotUsernameText);
        Assert.False(vm.IsChatLinked);
        Assert.True(vm.IsChatUnlinked);
        Assert.False(vm.HasPairingCode);
        Assert.Equal(string.Empty, vm.PairingCode);
        Assert.Equal(string.Empty, vm.PairingCommandText);
        Assert.Equal(string.Empty, vm.PairingDeepLink);
        Assert.Equal(string.Empty, vm.PairingLinkText);
        Assert.False(vm.HasPairingDeepLink);
        Assert.False(vm.CanCreatePairingCode);
        Assert.False(vm.OpenPairingLinkCommand.CanExecute(null));
        Assert.Equal(string.Empty, vm.Token);
        Assert.True(vm.SaveTokenCommand.CanExecute(null));
        Assert.False(vm.RemoveTokenCommand.CanExecute(null));
        Assert.False(vm.CreatePairingCodeCommand.CanExecute(null));
        Assert.False(vm.CopyPairingCodeCommand.CanExecute(null));
        Assert.False(vm.UnlinkChatCommand.CanExecute(null));
        Assert.True(vm.NotifyThresholds);
        Assert.Equal("10, 5, 1", vm.NotificationThresholdsText);
        Assert.True(vm.NotifyLimitExhausted);
        Assert.True(vm.NotifyDailySummary);
        Assert.Equal("21:00", vm.DailySummaryTimeText);
        Assert.False(vm.NotifyForbiddenLaunch);
        Assert.True(vm.SaveNotificationSettingsCommand.CanExecute(null));
        Assert.False(vm.CanSendTestMessage);
        Assert.False(vm.SendTestMessageCommand.CanExecute(null));
        Assert.Equal(TelegramPollingState.Stopped, vm.PollingState);
        Assert.False(vm.IsPollingActive);
        Assert.Equal("Polling не запущен", vm.PollingStatusTitle);
        Assert.Contains("ещё не было", vm.LastPollingSuccessText);
        Assert.Contains("нет", vm.LastPollingErrorText);
        Assert.False(vm.HasLastPollingError);
        Assert.False(vm.HasAvailableCommands);
        Assert.Contains("недоступно", vm.ApproverText);
        Assert.Contains("PIN", vm.ApproverText);
        Assert.Empty(client.Requests);
    }

    [Fact]
    public async Task Save_notification_settings_parses_values_sends_pin_and_applies_snapshot()
    {
        var client = new FakeAgentServiceClient();
        using var vm = Create(client);
        vm.Initialize(AppTestData.Telegram(tokenConfigured: true, status: TelegramBotStatus.Ready), "4826");
        vm.NotifyThresholds = true;
        vm.NotificationThresholdsText = " 5, 15, 1 ";
        vm.NotifyLimitExhausted = false;
        vm.NotifyDailySummary = true;
        vm.DailySummaryTimeText = "20:45";
        vm.NotifyForbiddenLaunch = true;

        Assert.True(await vm.SaveNotificationSettingsAsync());

        var request = Assert.IsType<SetTelegramNotificationSettingsRequest>(
            Assert.Single(client.Requests.OfType<SetTelegramNotificationSettingsRequest>()));
        Assert.Equal("4826", request.Pin);
        Assert.True(request.NotifyThresholds);
        Assert.Equal([15, 5, 1], request.NotificationThresholdMinutes);
        Assert.False(request.NotifyLimitExhausted);
        Assert.True(request.NotifyDailySummary);
        Assert.Equal(20, request.DailySummaryHour);
        Assert.Equal(45, request.DailySummaryMinute);
        Assert.True(request.NotifyForbiddenLaunch);
        Assert.Equal("Настройки уведомлений сохранены.", vm.StatusMessage);
        Assert.Equal(StatusMessageKind.Success, vm.StatusKind);
        Assert.Equal("15, 5, 1", vm.NotificationThresholdsText);
        Assert.False(vm.NotifyLimitExhausted);
        Assert.True(vm.NotifyForbiddenLaunch);
    }

    [Fact]
    public async Task Save_notification_settings_validates_thresholds_and_time_locally()
    {
        var client = new FakeAgentServiceClient();
        using var vm = Create(client);
        vm.Initialize(AppTestData.Telegram(), "4826");

        vm.NotificationThresholdsText = "10, десять";
        Assert.False(await vm.SaveNotificationSettingsAsync());
        Assert.Contains("целыми числами", vm.StatusMessage);
        Assert.Equal(StatusMessageKind.Warning, vm.StatusKind);
        Assert.Empty(client.Requests);

        vm.NotificationThresholdsText = "10, 10";
        Assert.False(await vm.SaveNotificationSettingsAsync());
        Assert.Contains("не должны повторяться", vm.StatusMessage);

        vm.NotificationThresholdsText = "0";
        Assert.False(await vm.SaveNotificationSettingsAsync());
        Assert.Contains("от 1 до 1440", vm.StatusMessage);

        vm.NotificationThresholdsText = "";
        Assert.False(await vm.SaveNotificationSettingsAsync());
        Assert.Contains("хотя бы один порог", vm.StatusMessage);

        vm.NotificationThresholdsText = "10, 5, 1";
        vm.DailySummaryTimeText = "24:00";
        Assert.False(await vm.SaveNotificationSettingsAsync());
        Assert.Contains("ЧЧ:ММ", vm.StatusMessage);
        Assert.Empty(client.Requests);

        vm.NotifyThresholds = false;
        vm.NotificationThresholdsText = "";
        vm.DailySummaryTimeText = "9:05";
        Assert.True(await vm.SaveNotificationSettingsAsync());
        var request = Assert.Single(client.Requests.OfType<SetTelegramNotificationSettingsRequest>());
        Assert.Empty(request.NotificationThresholdMinutes);
        Assert.Equal(9, request.DailySummaryHour);
        Assert.Equal(5, request.DailySummaryMinute);
    }

    [Fact]
    public void Snapshot_notification_fields_are_loadable_and_legacy_defaults_apply()
    {
        var client = new FakeAgentServiceClient();
        using var vm = Create(client);

        vm.Initialize(
            AppTestData.Telegram(
                tokenConfigured: true,
                status: TelegramBotStatus.Ready,
                notifyThresholds: false,
                notificationThresholds: [30, 10],
                notifyLimitExhausted: false,
                notifyDailySummary: false,
                dailySummaryHour: 22,
                dailySummaryMinute: 15,
                notifyForbiddenLaunch: true),
            "4826");

        Assert.False(vm.NotifyThresholds);
        Assert.Equal("30, 10", vm.NotificationThresholdsText);
        Assert.False(vm.NotifyLimitExhausted);
        Assert.False(vm.NotifyDailySummary);
        Assert.Equal("22:15", vm.DailySummaryTimeText);
        Assert.True(vm.NotifyForbiddenLaunch);

        vm.Initialize(new IpcTelegramSettingsSnapshot(), "4826");
        Assert.True(vm.NotifyThresholds);
        Assert.Equal("10, 5, 1", vm.NotificationThresholdsText);
        Assert.True(vm.NotifyLimitExhausted);
        Assert.True(vm.NotifyDailySummary);
        Assert.Equal("21:00", vm.DailySummaryTimeText);
        Assert.False(vm.NotifyForbiddenLaunch);
    }

    [Fact]
    public async Task Polling_status_last_success_and_late_error_are_auto_refreshed()
    {
        var time = new ManualAppTimeProvider();
        var ready = AppTestData.Telegram(
            tokenConfigured: true,
            status: TelegramBotStatus.Ready,
            botUsername: "tg_bot",
            isChatLinked: true,
            linkedChatTitle: "Семья",
            pollingState: TelegramPollingState.Active,
            lastPollingSuccessAtUtc: time.GetUtcNow().AddSeconds(-10),
            commands:
            [
                new IpcTelegramBotCommand("/status", "Остаток и прогноз"),
                new IpcTelegramBotCommand("/help", "Справка"),
            ]);
        var failed = ready with
        {
            Status = TelegramBotStatus.Error,
            PollingState = TelegramPollingState.Error,
            LastError = "Сетевая ошибка Telegram",
            LastPollingError = "Сетевая ошибка Telegram",
            LastPollingErrorAtUtc = time.GetUtcNow().AddSeconds(2),
        };
        var client = new FakeAgentServiceClient
        {
            TelegramSettingsHandler = (_, _) =>
                Task.FromResult(AppTestData.OkTelegramSettings(failed)),
        };
        using var vm = Create(client, time: time);
        vm.Initialize(ready, "4826");

        Assert.Equal(TelegramPollingState.Active, vm.PollingState);
        Assert.True(vm.IsPollingActive);
        Assert.False(vm.HasPollingError);
        Assert.Equal("Polling активен", vm.PollingStatusTitle);
        Assert.Equal("Последнее успешное обновление: 09:59:50.", vm.LastPollingSuccessText);
        Assert.Equal("Последняя ошибка polling: нет.", vm.LastPollingErrorText);
        Assert.False(vm.HasLastPollingError);
        Assert.True(vm.CanSendTestMessage);
        Assert.True(vm.SendTestMessageCommand.CanExecute(null));
        Assert.Equal(
            ["/status", "/help"],
            vm.AvailableCommands.Select(command => command.Command).ToArray());
        Assert.True(vm.HasAvailableCommands);
        Assert.Contains("«Семья»", vm.ApproverText);
        Assert.Contains("участники", vm.ApproverText);
        Assert.Contains("PIN", vm.ApproverText);

        time.Advance(SettingsTelegramViewModel.RefreshInterval);
        await WaitUntil(() => vm.PollingState == TelegramPollingState.Error);

        Assert.True(vm.HasPollingError);
        Assert.False(vm.HasTokenError);
        Assert.Equal("Ошибка связи с Telegram", vm.TokenStatusTitle);
        Assert.Equal("Ошибка polling", vm.PollingStatusTitle);
        Assert.Equal(string.Empty, vm.TokenErrorText);
        Assert.True(vm.HasLastPollingError);
        Assert.Contains("Сетевая ошибка Telegram", vm.LastPollingErrorText);
        Assert.Contains("10:00:02", vm.LastPollingErrorText);
        Assert.Equal("Последнее успешное обновление: 09:59:50.", vm.LastPollingSuccessText);
        Assert.False(vm.CanSendTestMessage);
        Assert.False(vm.SendTestMessageCommand.CanExecute(null));
    }

    [Fact]
    public async Task Auto_refresh_preserves_unsaved_notification_edits()
    {
        var time = new ManualAppTimeProvider();
        var client = new FakeAgentServiceClient
        {
            TelegramSettingsHandler = (_, _) => Task.FromResult(
                AppTestData.OkTelegramSettings(
                    AppTestData.Telegram(
                        tokenConfigured: true,
                        status: TelegramBotStatus.Ready,
                        pollingState: TelegramPollingState.Active,
                        lastPollingSuccessAtUtc: time.GetUtcNow(),
                        notifyThresholds: true,
                        notificationThresholds: [10, 5, 1],
                        notifyDailySummary: true,
                        dailySummaryHour: 21,
                        dailySummaryMinute: 0))),
        };
        using var vm = Create(client, time: time);
        vm.Initialize(
            AppTestData.Telegram(
                tokenConfigured: true,
                status: TelegramBotStatus.Ready,
                pollingState: TelegramPollingState.Active),
            "4826");
        vm.NotifyThresholds = false;
        vm.NotificationThresholdsText = "30, 10";
        vm.NotifyDailySummary = false;
        vm.DailySummaryTimeText = "22:15";
        vm.NotifyForbiddenLaunch = true;

        time.Advance(SettingsTelegramViewModel.RefreshInterval);
        await WaitUntil(() => client.TelegramSettingsCalls == 1);

        Assert.False(vm.NotifyThresholds);
        Assert.Equal("30, 10", vm.NotificationThresholdsText);
        Assert.False(vm.NotifyDailySummary);
        Assert.Equal("22:15", vm.DailySummaryTimeText);
        Assert.True(vm.NotifyForbiddenLaunch);
    }

    [Fact]
    public async Task Send_test_message_requires_ready_linked_chat_and_reports_result()
    {
        var client = new FakeAgentServiceClient();
        using var vm = Create(client);
        vm.Initialize(
            AppTestData.Telegram(
                tokenConfigured: true,
                status: TelegramBotStatus.Ready,
                botUsername: "tg_bot",
                pollingState: TelegramPollingState.Active),
            "4826");

        Assert.False(vm.CanSendTestMessage);
        Assert.False(vm.SendTestMessageCommand.CanExecute(null));
        Assert.False(await vm.SendTestMessageAsync());
        Assert.Contains("привяжите", vm.StatusMessage);
        Assert.Equal(StatusMessageKind.Warning, vm.StatusKind);
        Assert.Empty(client.Requests);

        client.SendTelegramTestMessageHandler = (_, _) => Task.FromResult(
            AppTestData.OkTelegramSettings(
                AppTestData.Telegram(
                    tokenConfigured: true,
                    status: TelegramBotStatus.Ready,
                    botUsername: "tg_bot",
                    isChatLinked: true,
                    linkedChatTitle: "Семья",
                    pollingState: TelegramPollingState.Active)));
        vm.Initialize(
            AppTestData.Telegram(
                tokenConfigured: true,
                status: TelegramBotStatus.Ready,
                botUsername: "tg_bot",
                isChatLinked: true,
                linkedChatTitle: "Семья",
                pollingState: TelegramPollingState.Active),
            "4826");

        Assert.True(vm.CanSendTestMessage);
        Assert.True(vm.SendTestMessageCommand.CanExecute(null));
        Assert.True(await vm.SendTestMessageAsync());

        var request = Assert.IsType<SendTelegramTestMessageRequest>(
            Assert.Single(client.Requests.OfType<SendTelegramTestMessageRequest>()));
        Assert.Equal("4826", request.Pin);
        Assert.Equal("Тестовое сообщение отправлено в привязанный чат.", vm.StatusMessage);
        Assert.Equal(StatusMessageKind.Success, vm.StatusKind);

        client.SendTelegramTestMessageHandler = (_, _) => Task.FromResult(
            IpcResponse.Error(
                IpcErrorCodes.TelegramUnavailable,
                "Не удалось отправить сообщение в Telegram."));
        Assert.False(await vm.SendTestMessageAsync());
        Assert.Equal("Не удалось отправить сообщение в Telegram.", vm.StatusMessage);
        Assert.Equal(StatusMessageKind.Error, vm.StatusKind);
    }

    [Fact]
    public async Task Polling_runs_while_section_is_open_even_without_token()
    {
        var time = new ManualAppTimeProvider();
        var client = new FakeAgentServiceClient();
        using var vm = Create(client, time: time);
        vm.Initialize(AppTestData.Telegram(), "4826");

        time.Advance(SettingsTelegramViewModel.RefreshInterval);
        await WaitUntil(() => client.TelegramSettingsCalls == 1);

        vm.SetActive(false);
        var callsWhenInactive = client.TelegramSettingsCalls;
        time.Advance(SettingsTelegramViewModel.RefreshInterval);
        await Task.Delay(30);
        Assert.Equal(callsWhenInactive, client.TelegramSettingsCalls);

        vm.SetActive(true);
        time.Advance(SettingsTelegramViewModel.RefreshInterval);
        await WaitUntil(() => client.TelegramSettingsCalls == callsWhenInactive + 1);
    }

    [Fact]
    public async Task Refresh_updates_checking_state_to_ready_with_bot_username()
    {
        var client = new FakeAgentServiceClient
        {
            TelegramSettingsHandler = (_, _) => Task.FromResult(AppTestData.OkTelegramSettings(
                AppTestData.Telegram(
                    tokenConfigured: true,
                    status: TelegramBotStatus.Ready,
                    botUsername: "tg_bot"))),
        };
        using var vm = Create(client);
        vm.Initialize(
            AppTestData.Telegram(tokenConfigured: true, status: TelegramBotStatus.Checking),
            "4826");

        Assert.True(vm.IsCheckingToken);
        Assert.Equal("Проверка токена…", vm.TokenStatusTitle);
        Assert.False(vm.CanCreatePairingCode);

        Assert.True(await vm.RefreshAsync());

        var request = Assert.IsType<TelegramSettingsRequest>(
            Assert.Single(client.Requests));
        Assert.Equal("4826", request.Pin);
        Assert.True(vm.IsReady);
        Assert.False(vm.IsCheckingToken);
        Assert.Equal("Бот готов к работе", vm.TokenStatusTitle);
        Assert.Equal("@tg_bot", vm.BotUsernameText);
        Assert.True(vm.HasBotUsername);
        Assert.True(vm.CanCreatePairingCode);
        Assert.True(vm.CreatePairingCodeCommand.CanExecute(null));
    }

    [Fact]
    public void Initialize_shows_error_details_from_snapshot_without_token()
    {
        var client = new FakeAgentServiceClient();
        using var vm = Create(client);

        vm.Initialize(
            AppTestData.Telegram(
                tokenConfigured: true,
                status: TelegramBotStatus.Error,
                lastError: "Unauthorized: токен отклонён Telegram."),
            "4826");

        Assert.True(vm.HasTokenError);
        Assert.Equal("Ошибка проверки токена", vm.TokenStatusTitle);
        Assert.Equal("Unauthorized: токен отклонён Telegram.", vm.TokenErrorText);
        Assert.False(vm.IsReady);
        Assert.False(vm.CanCreatePairingCode);
    }

    [Fact]
    public void Initialize_without_snapshot_shows_load_error()
    {
        var client = new FakeAgentServiceClient();
        using var vm = Create(client);

        vm.Initialize(null, "4826", "Telegram не прочитан.");

        Assert.False(vm.IsTokenConfigured);
        Assert.Equal("Telegram не прочитан.", vm.StatusMessage);
        Assert.Equal(StatusMessageKind.Error, vm.StatusKind);
        Assert.False(vm.HasTokenError);
        Assert.Empty(client.Requests);
    }

    [Fact]
    public async Task Save_token_validates_input_locally_without_leaking_token()
    {
        var client = new FakeAgentServiceClient();
        using var vm = Create(client);
        vm.Initialize(AppTestData.Telegram(), "4826");

        vm.Token = "   ";
        Assert.False(await vm.SaveTokenAsync());
        Assert.Equal("Введите токен Telegram-бота.", vm.StatusMessage);
        Assert.Equal(StatusMessageKind.Warning, vm.StatusKind);

        vm.Token = "not-a-valid-token";
        Assert.False(await vm.SaveTokenAsync());
        Assert.Contains("неверный формат", vm.StatusMessage);
        Assert.Equal(StatusMessageKind.Warning, vm.StatusKind);
        Assert.DoesNotContain("not-a-valid-token", vm.StatusMessage);
        Assert.Equal("not-a-valid-token", vm.Token);
        Assert.Empty(client.Requests);
    }

    [Fact]
    public async Task Save_token_sends_trimmed_token_with_pin_and_clears_input()
    {
        var client = new FakeAgentServiceClient
        {
            SetTelegramTokenHandler = (_, _, _) => Task.FromResult(
                AppTestData.OkTelegramSettings(
                    AppTestData.Telegram(
                        tokenConfigured: true,
                        status: TelegramBotStatus.Checking))),
        };
        using var vm = Create(client);
        vm.Initialize(AppTestData.Telegram(), "4826");
        vm.Token = $"  {ValidToken}  ";

        Assert.True(await vm.SaveTokenAsync());

        var request = Assert.IsType<SetTelegramTokenRequest>(
            Assert.Single(client.Requests));
        Assert.Equal(ValidToken, request.Token);
        Assert.Equal("4826", request.Pin);
        Assert.Equal(string.Empty, vm.Token);
        Assert.True(vm.IsTokenConfigured);
        Assert.True(vm.IsCheckingToken);
        Assert.Equal("Токен сохранён.", vm.StatusMessage);
        Assert.Equal(StatusMessageKind.Success, vm.StatusKind);
        Assert.True(vm.RemoveTokenCommand.CanExecute(null));
    }

    [Fact]
    public async Task Save_token_failure_keeps_input_and_redacts_token_in_error()
    {
        var client = new FakeAgentServiceClient
        {
            SetTelegramTokenHandler = (_, _, _) => Task.FromResult(
                IpcResponse.Error(
                    IpcErrorCodes.InvalidRequest,
                    $"Служба отклонила токен {ValidToken}.")),
        };
        using var vm = Create(client);
        vm.Initialize(AppTestData.Telegram(), "4826");
        vm.Token = ValidToken;

        Assert.False(await vm.SaveTokenAsync());

        Assert.Equal(ValidToken, vm.Token);
        Assert.False(vm.IsTokenConfigured);
        Assert.Equal(StatusMessageKind.Error, vm.StatusKind);
        Assert.Equal("Служба отклонила токен ***.", vm.StatusMessage);
        Assert.DoesNotContain(ValidToken, vm.StatusMessage);
    }

    [Fact]
    public async Task Remove_token_sends_pin_and_resets_snapshot()
    {
        var client = new FakeAgentServiceClient
        {
            RemoveTelegramTokenHandler = (_, _) => Task.FromResult(
                AppTestData.OkTelegramSettings(AppTestData.Telegram())),
        };
        using var vm = Create(client);
        vm.Initialize(
            AppTestData.Telegram(
                tokenConfigured: true,
                status: TelegramBotStatus.Ready,
                botUsername: "tg_bot"),
            "4826");
        vm.Token = "leftover";

        Assert.True(vm.RemoveTokenCommand.CanExecute(null));
        Assert.True(await vm.RemoveTokenAsync());

        var request = Assert.IsType<RemoveTelegramTokenRequest>(
            Assert.Single(client.Requests));
        Assert.Equal("4826", request.Pin);
        Assert.False(vm.IsTokenConfigured);
        Assert.Equal(TelegramBotStatus.NotConfigured, vm.Status);
        Assert.Equal(string.Empty, vm.Token);
        Assert.Equal("Токен удалён, привязка чата сброшена.", vm.StatusMessage);
        Assert.Equal(StatusMessageKind.Success, vm.StatusKind);
    }

    [Fact]
    public async Task Remove_token_without_token_is_informational_without_request()
    {
        var client = new FakeAgentServiceClient();
        using var vm = Create(client);
        vm.Initialize(AppTestData.Telegram(), "4826");

        Assert.False(await vm.RemoveTokenAsync());

        Assert.Equal("Токен ещё не задан.", vm.StatusMessage);
        Assert.Equal(StatusMessageKind.Info, vm.StatusKind);
        Assert.Empty(client.Requests);
    }

    [Fact]
    public async Task Create_pairing_code_shows_code_hint_expiry_and_polls_until_linked()
    {
        var time = new ManualAppTimeProvider();
        var client = new FakeAgentServiceClient
        {
            CreateTelegramPairingCodeHandler = (_, _, _) => Task.FromResult(
                AppTestData.OkTelegramSettings(
                    AppTestData.Telegram(
                        tokenConfigured: true,
                        status: TelegramBotStatus.Ready,
                        botUsername: "tg_bot",
                        pairingCode: PairingCode,
                        pairingCodeExpiresAtUtc: time.GetUtcNow().AddMinutes(10)))),
            TelegramSettingsHandler = (_, _) => Task.FromResult(
                AppTestData.OkTelegramSettings(
                    AppTestData.Telegram(
                        tokenConfigured: true,
                        status: TelegramBotStatus.Ready,
                        botUsername: "tg_bot",
                        isChatLinked: true,
                        linkedChatTitle: "Семья"))),
        };
        var links = new FakeExternalLinkService();
        using var vm = Create(client, time: time, links: links);
        vm.Initialize(
            AppTestData.Telegram(
                tokenConfigured: true,
                status: TelegramBotStatus.Ready,
                botUsername: "tg_bot"),
            "4826");

        Assert.True(vm.CanCreatePairingCode);
        Assert.True(await vm.CreatePairingCodeAsync());

        var request = Assert.IsType<CreateTelegramPairingCodeRequest>(
            Assert.Single(client.Requests.OfType<CreateTelegramPairingCodeRequest>()));
        Assert.Equal("4826", request.Pin);
        Assert.Equal(PairingCode, vm.PairingCode);
        Assert.True(vm.HasPairingCode);
        Assert.Equal($"/start {PairingCode}", vm.PairingCommandText);
        Assert.Equal($"https://t.me/tg_bot?start={PairingCode}", vm.PairingDeepLink);
        Assert.Equal($"t.me/tg_bot?start={PairingCode}", vm.PairingLinkText);
        Assert.True(vm.HasPairingDeepLink);
        Assert.True(vm.OpenPairingLinkCommand.CanExecute(null));
        Assert.Contains("/start " + PairingCode, vm.PairingHintText);
        Assert.Contains("@tg_bot", vm.PairingHintText);
        Assert.Contains(vm.PairingLinkText, vm.PairingHintText);
        Assert.Contains("10 мин", vm.PairingCodeExpiryText);
        Assert.Contains("10:10", vm.PairingCodeExpiryText);
        Assert.True(vm.CopyPairingCodeCommand.CanExecute(null));
        Assert.Equal("Код привязки родительского чата создан.", vm.StatusMessage);
        Assert.Equal(StatusMessageKind.Success, vm.StatusKind);

        time.Advance(SettingsTelegramViewModel.RefreshInterval);
        await WaitUntil(() => vm.IsChatLinked);

        Assert.Equal("Чат привязан: Семья", vm.LinkedChatText);
        Assert.False(vm.HasPairingCode);
        Assert.Equal(string.Empty, vm.PairingCode);
        Assert.Equal(string.Empty, vm.PairingCommandText);
        Assert.Equal(string.Empty, vm.PairingDeepLink);
        Assert.Equal(string.Empty, vm.PairingLinkText);
        Assert.False(vm.HasPairingDeepLink);
        Assert.False(vm.IsChatUnlinked);
        Assert.False(vm.CopyPairingCodeCommand.CanExecute(null));
        Assert.False(vm.OpenPairingLinkCommand.CanExecute(null));
        Assert.True(vm.UnlinkChatCommand.CanExecute(null));

        var calls = client.TelegramSettingsCalls;
        time.Advance(SettingsTelegramViewModel.RefreshInterval);
        await WaitUntil(() => client.TelegramSettingsCalls > calls);
    }

    [Fact]
    public async Task Create_pairing_code_requires_ready_unlinked_token()
    {
        var client = new FakeAgentServiceClient();
        using var vm = Create(client);

        vm.Initialize(AppTestData.Telegram(), "4826");
        Assert.False(await vm.CreatePairingCodeAsync());
        Assert.Equal("Сначала сохраните токен Telegram-бота.", vm.StatusMessage);
        Assert.Equal(StatusMessageKind.Warning, vm.StatusKind);
        Assert.Empty(client.Requests);

        vm.Initialize(
            AppTestData.Telegram(tokenConfigured: true, status: TelegramBotStatus.Checking),
            "4826");
        Assert.False(vm.CanCreatePairingCode);
        Assert.False(vm.CreatePairingCodeCommand.CanExecute(null));
        Assert.False(await vm.CreatePairingCodeAsync());
        Assert.Contains("после успешной проверки", vm.StatusMessage);
        Assert.Empty(client.Requests);

        vm.Initialize(
            AppTestData.Telegram(
                tokenConfigured: true,
                status: TelegramBotStatus.Ready,
                botUsername: "tg_bot",
                isChatLinked: true,
                linkedChatTitle: "Семья"),
            "4826");
        Assert.True(vm.CanCreatePairingCode);
        Assert.True(await vm.CreatePairingCodeAsync());
        var request = Assert.Single(client.Requests.OfType<CreateTelegramPairingCodeRequest>());
        Assert.Equal(TelegramChatRole.Parent, request.Role);
    }

    [Fact]
    public async Task Pairing_code_expires_and_status_polling_continues()
    {
        var time = new ManualAppTimeProvider();
        var client = new FakeAgentServiceClient
        {
            CreateTelegramPairingCodeHandler = (_, _, _) => Task.FromResult(
                AppTestData.OkTelegramSettings(
                    AppTestData.Telegram(
                        tokenConfigured: true,
                        status: TelegramBotStatus.Ready,
                        botUsername: "tg_bot",
                        pairingCode: PairingCode,
                        pairingCodeExpiresAtUtc: time.GetUtcNow().AddMinutes(10)))),
            TelegramSettingsHandler = (_, _) => Task.FromResult(
                AppTestData.OkTelegramSettings(
                    AppTestData.Telegram(
                        tokenConfigured: true,
                        status: TelegramBotStatus.Ready,
                        botUsername: "tg_bot",
                        pairingCode: PairingCode,
                        pairingCodeExpiresAtUtc: time.GetUtcNow().AddMinutes(-1)))),
        };
        using var vm = Create(client, time: time);
        vm.Initialize(
            AppTestData.Telegram(
                tokenConfigured: true,
                status: TelegramBotStatus.Ready,
                botUsername: "tg_bot"),
            "4826");
        Assert.True(await vm.CreatePairingCodeAsync());
        Assert.True(vm.HasPairingCode);

        time.Advance(TimeSpan.FromMinutes(10));
        await WaitUntil(() => !vm.HasPairingCode);

        Assert.Equal(string.Empty, vm.PairingCode);
        Assert.Equal(string.Empty, vm.PairingCommandText);
        Assert.Equal(string.Empty, vm.PairingDeepLink);
        Assert.Equal(string.Empty, vm.PairingLinkText);
        Assert.False(vm.HasPairingDeepLink);
        Assert.Equal(string.Empty, vm.PairingCodeExpiryText);
        Assert.False(vm.CopyPairingCodeCommand.CanExecute(null));
        Assert.False(vm.OpenPairingLinkCommand.CanExecute(null));
        var calls = client.TelegramSettingsCalls;
        time.Advance(SettingsTelegramViewModel.RefreshInterval);
        await WaitUntil(() => client.TelegramSettingsCalls > calls);
    }

    [Fact]
    public async Task Pairing_code_purges_locally_when_expired_even_if_refresh_would_fail()
    {
        var time = new ManualAppTimeProvider();
        var client = new FakeAgentServiceClient
        {
            CreateTelegramPairingCodeHandler = (_, _, _) => Task.FromResult(
                AppTestData.OkTelegramSettings(
                    AppTestData.Telegram(
                        tokenConfigured: true,
                        status: TelegramBotStatus.Ready,
                        botUsername: "tg_bot",
                        pairingCode: PairingCode,
                        pairingCodeExpiresAtUtc: time.GetUtcNow().AddMinutes(10)))),
            TelegramSettingsHandler = (_, _) => Task.FromResult(
                IpcResponse.Error(IpcErrorCodes.StorageError, "Служба недоступна.")),
        };
        using var vm = Create(client, time: time);
        vm.Initialize(
            AppTestData.Telegram(
                tokenConfigured: true,
                status: TelegramBotStatus.Ready,
                botUsername: "tg_bot"),
            "4826");
        Assert.True(await vm.CreatePairingCodeAsync());
        var callsAfterCreate = client.TelegramSettingsCalls;

        time.Advance(TimeSpan.FromMinutes(10));
        await WaitUntil(() => !vm.HasPairingCode);
        await WaitUntil(() => client.TelegramSettingsCalls > callsAfterCreate);

        Assert.Equal(string.Empty, vm.PairingCode);
        Assert.False(vm.HasPairingCode);
    }

    [Fact]
    public async Task Open_pairing_link_uses_link_service_and_handles_errors()
    {
        var links = new FakeExternalLinkService();
        var client = new FakeAgentServiceClient
        {
            CreateTelegramPairingCodeHandler = (_, _, _) => Task.FromResult(
                AppTestData.OkTelegramSettings(
                    AppTestData.Telegram(
                        tokenConfigured: true,
                        status: TelegramBotStatus.Ready,
                        botUsername: "tg_bot",
                        pairingCode: PairingCode,
                        pairingCodeExpiresAtUtc: AppTestData.Now.AddMinutes(10)))),
        };
        using var vm = Create(client, links: links);
        vm.Initialize(
            AppTestData.Telegram(
                tokenConfigured: true,
                status: TelegramBotStatus.Ready,
                botUsername: "tg_bot"),
            "4826");

        Assert.False(vm.OpenPairingLink());
        Assert.Equal(StatusMessageKind.Warning, vm.StatusKind);
        Assert.Contains("не создана или срок", vm.StatusMessage);
        Assert.Empty(links.OpenedUrls);

        Assert.True(await vm.CreatePairingCodeAsync());
        Assert.True(vm.OpenPairingLink());
        Assert.Equal([$"https://t.me/tg_bot?start={PairingCode}"], links.OpenedUrls);
        Assert.Equal("Ссылка для привязки открыта.", vm.StatusMessage);
        Assert.Equal(StatusMessageKind.Success, vm.StatusKind);

        links.Result = false;
        Assert.False(vm.OpenPairingLink());
        Assert.Equal(StatusMessageKind.Error, vm.StatusKind);
        Assert.Contains("Не удалось открыть ссылку", vm.StatusMessage);
        Assert.Single(links.OpenedUrls);

        links.Result = true;
        links.Error = new InvalidOperationException("Обработчик ссылок недоступен.");
        Assert.False(vm.OpenPairingLink());
        Assert.Equal(StatusMessageKind.Error, vm.StatusKind);
        Assert.Single(links.OpenedUrls);
    }

    [Fact]
    public async Task Pairing_link_requires_bot_username()
    {
        var client = new FakeAgentServiceClient
        {
            CreateTelegramPairingCodeHandler = (_, _, _) => Task.FromResult(
                AppTestData.OkTelegramSettings(
                    AppTestData.Telegram(
                        tokenConfigured: true,
                        status: TelegramBotStatus.Ready,
                        botUsername: null,
                        pairingCode: PairingCode,
                        pairingCodeExpiresAtUtc: AppTestData.Now.AddMinutes(10)))),
        };
        using var vm = Create(client);
        vm.Initialize(
            AppTestData.Telegram(
                tokenConfigured: true,
                status: TelegramBotStatus.Ready),
            "4826");

        Assert.True(await vm.CreatePairingCodeAsync());
        Assert.True(vm.HasPairingCode);
        Assert.False(vm.HasPairingDeepLink);
        Assert.Equal(string.Empty, vm.PairingDeepLink);
        Assert.Equal(string.Empty, vm.PairingLinkText);
        Assert.False(vm.OpenPairingLinkCommand.CanExecute(null));
        Assert.False(vm.OpenPairingLink());
        Assert.Equal(StatusMessageKind.Warning, vm.StatusKind);
    }

    [Fact]
    public async Task Copy_pairing_code_uses_clipboard_and_handles_errors()
    {
        var clipboard = new FakeClipboardService();
        var client = new FakeAgentServiceClient
        {
            CreateTelegramPairingCodeHandler = (_, _, _) => Task.FromResult(
                AppTestData.OkTelegramSettings(
                    AppTestData.Telegram(
                        tokenConfigured: true,
                        status: TelegramBotStatus.Ready,
                        botUsername: "tg_bot",
                        pairingCode: PairingCode,
                        pairingCodeExpiresAtUtc: AppTestData.Now.AddMinutes(10)))),
        };
        using var vm = Create(client, clipboard);
        vm.Initialize(
            AppTestData.Telegram(
                tokenConfigured: true,
                status: TelegramBotStatus.Ready,
                botUsername: "tg_bot"),
            "4826");
        Assert.True(await vm.CreatePairingCodeAsync());

        Assert.True(vm.CopyPairingCode());
        Assert.Equal([PairingCode], clipboard.CopiedTexts);
        Assert.Equal("Код скопирован в буфер обмена.", vm.StatusMessage);
        Assert.Equal(StatusMessageKind.Success, vm.StatusKind);

        clipboard.Error = new InvalidOperationException("Буфер занят.");
        Assert.False(vm.CopyPairingCode());
        Assert.Equal("Не удалось скопировать код в буфер обмена.", vm.StatusMessage);
        Assert.Equal(StatusMessageKind.Error, vm.StatusKind);
        Assert.Equal([PairingCode], clipboard.CopiedTexts);
    }

    [Fact]
    public async Task Copy_expired_pairing_code_is_rejected_after_deactivation()
    {
        var time = new ManualAppTimeProvider();
        var clipboard = new FakeClipboardService();
        var client = new FakeAgentServiceClient
        {
            CreateTelegramPairingCodeHandler = (_, _, _) => Task.FromResult(
                AppTestData.OkTelegramSettings(
                    AppTestData.Telegram(
                        tokenConfigured: true,
                        status: TelegramBotStatus.Ready,
                        botUsername: "tg_bot",
                        pairingCode: PairingCode,
                        pairingCodeExpiresAtUtc: time.GetUtcNow().AddMinutes(10)))),
        };
        using var vm = Create(client, clipboard, time);
        vm.Initialize(
            AppTestData.Telegram(
                tokenConfigured: true,
                status: TelegramBotStatus.Ready,
                botUsername: "tg_bot"),
            "4826");
        Assert.True(await vm.CreatePairingCodeAsync());
        vm.SetActive(false);
        time.Advance(TimeSpan.FromMinutes(11));

        Assert.False(vm.CopyPairingCode());

        Assert.Empty(clipboard.CopiedTexts);
        Assert.Equal(StatusMessageKind.Warning, vm.StatusKind);
        Assert.Contains("истёк", vm.StatusMessage);
        Assert.False(vm.HasPairingCode);
    }

    [Fact]
    public async Task Unlink_chat_sends_pin_and_clears_linked_status()
    {
        var client = new FakeAgentServiceClient
        {
            UnlinkTelegramChatHandler = (_, _, _) => Task.FromResult(
                AppTestData.OkTelegramSettings(
                    AppTestData.Telegram(
                        tokenConfigured: true,
                        status: TelegramBotStatus.Ready,
                        botUsername: "tg_bot"))),
        };
        using var vm = Create(client);
        vm.Initialize(
            AppTestData.Telegram(
                tokenConfigured: true,
                status: TelegramBotStatus.Ready,
                botUsername: "tg_bot",
                isChatLinked: true,
                linkedChatTitle: "Семья"),
            "4826");
        Assert.True(vm.IsChatLinked);
        Assert.Equal("Чат привязан: Семья", vm.LinkedChatText);
        Assert.True(vm.UnlinkChatCommand.CanExecute(null));

        Assert.True(await vm.UnlinkChatAsync());

        var request = Assert.IsType<UnlinkTelegramChatRequest>(
            Assert.Single(client.Requests));
        Assert.Equal("4826", request.Pin);
        Assert.False(vm.IsChatLinked);
        Assert.Equal(string.Empty, vm.LinkedChatText);
        Assert.Equal("Все чаты Telegram отвязаны.", vm.StatusMessage);
        Assert.Equal(StatusMessageKind.Success, vm.StatusKind);
    }

    [Fact]
    public async Task Unlink_without_linked_chat_is_informational_without_request()
    {
        var client = new FakeAgentServiceClient();
        using var vm = Create(client);
        vm.Initialize(
            AppTestData.Telegram(
                tokenConfigured: true,
                status: TelegramBotStatus.Ready,
                botUsername: "tg_bot"),
            "4826");

        Assert.False(await vm.UnlinkChatAsync());

        Assert.Equal("Чат Telegram ещё не привязан.", vm.StatusMessage);
        Assert.Equal(StatusMessageKind.Info, vm.StatusKind);
        Assert.Empty(client.Requests);
    }

    [Fact]
    public async Task Polling_stops_when_inactive_and_disposed_and_resumes_when_active()
    {
        var time = new ManualAppTimeProvider();
        var client = new FakeAgentServiceClient
        {
            TelegramSettingsHandler = (_, _) => Task.FromResult(
                AppTestData.OkTelegramSettings(
                    AppTestData.Telegram(
                        tokenConfigured: true,
                        status: TelegramBotStatus.Checking))),
        };
        var vm = Create(client, time: time);
        vm.Initialize(
            AppTestData.Telegram(tokenConfigured: true, status: TelegramBotStatus.Checking),
            "4826");

        time.Advance(SettingsTelegramViewModel.RefreshInterval);
        await WaitUntil(() => client.TelegramSettingsCalls == 1);
        await Task.Delay(20);

        vm.SetActive(false);
        var callsWhileInactive = client.TelegramSettingsCalls;
        time.Advance(TimeSpan.FromSeconds(5));
        await Task.Delay(30);
        Assert.Equal(callsWhileInactive, client.TelegramSettingsCalls);

        vm.SetActive(true);
        time.Advance(SettingsTelegramViewModel.RefreshInterval);
        await WaitUntil(() => client.TelegramSettingsCalls == callsWhileInactive + 1);
        await Task.Delay(20);

        vm.Dispose();
        var callsAfterDispose = client.TelegramSettingsCalls;
        time.Advance(TimeSpan.FromSeconds(5));
        await Task.Delay(30);
        Assert.Equal(callsAfterDispose, client.TelegramSettingsCalls);
    }

    [Fact]
    public async Task Settings_sections_load_telegram_snapshot_with_verified_pin()
    {
        var client = new FakeAgentServiceClient
        {
            TelegramSettingsHandler = (_, _) => Task.FromResult(
                AppTestData.OkTelegramSettings(
                    AppTestData.Telegram(
                        tokenConfigured: true,
                        status: TelegramBotStatus.Ready,
                        botUsername: "tg_bot"))),
            SetTelegramTokenHandler = (_, _, _) => Task.FromResult(
                AppTestData.OkTelegramSettings(
                    AppTestData.Telegram(
                        tokenConfigured: true,
                        status: TelegramBotStatus.Checking))),
        };
        var time = new ManualAppTimeProvider();
        using var sections = new SettingsSectionsViewModel(
            new AgentSessionInfo(2, @"TESTPC\TestChild", "S-2", false),
            client,
            new FakeFilePickerService(),
            new FakeApplicationIconProvider(),
            new FakeClipboardService(),
            time);

        Assert.True(await sections.InitializeAsync("4826"));

        var initial = Assert.Single(client.Requests.OfType<TelegramSettingsRequest>());
        Assert.Equal("4826", initial.Pin);
        Assert.True(sections.Telegram.IsReady);
        Assert.Equal("@tg_bot", sections.Telegram.BotUsernameText);

        sections.Telegram.Token = ValidToken;
        Assert.True(await sections.Telegram.SaveTokenAsync());
        var saved = Assert.IsType<SetTelegramTokenRequest>(
            Assert.Single(client.Requests.OfType<SetTelegramTokenRequest>()));
        Assert.Equal("4826", saved.Pin);
        Assert.Equal(ValidToken, saved.Token);
        Assert.True(sections.Telegram.IsCheckingToken);
    }

    [Fact]
    public async Task Settings_sections_report_telegram_load_error_as_partial_failure()
    {
        var client = new FakeAgentServiceClient
        {
            TelegramSettingsHandler = (_, _) => Task.FromResult(
                IpcResponse.Error(IpcErrorCodes.StorageError, "Telegram не прочитан.")),
        };
        using var sections = new SettingsSectionsViewModel(
            new AgentSessionInfo(1, @"TESTPC\TestAdmin", "S-1", true),
            client,
            new FakeFilePickerService(),
            new FakeApplicationIconProvider(),
            new FakeClipboardService(),
            new ManualAppTimeProvider());

        Assert.True(await sections.InitializeAsync(null));

        Assert.True(sections.IsLoaded);
        Assert.Contains("Telegram не прочитан.", sections.LoadError);
        Assert.Equal("Telegram не прочитан.", sections.Telegram.StatusMessage);
        Assert.Equal(StatusMessageKind.Error, sections.Telegram.StatusKind);
        Assert.False(sections.Telegram.IsTokenConfigured);
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(2);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException("Условие не выполнилось за отведённое время.");
            }

            await Task.Delay(10);
        }
    }
}
