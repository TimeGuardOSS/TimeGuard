using System.Text;
using TimeGuard.Core;
using TimeGuard.Ipc;
using TimeGuard.Ipc.Contracts;
using TimeGuard.Ipc.Serialization;
using TimeGuard.Service.Ipc;

namespace TimeGuard.Service.Tests.Ipc;

public sealed class TelegramAndApprovalProtocolTests
{
    [Fact]
    public void Telegram_settings_requests_roundtrip_with_expected_commands_and_pin_access()
    {
        var requests = new (IpcRequest Request, string Command)[]
        {
            (new TelegramSettingsRequest(), "telegram-settings"),
            (new SetTelegramTokenRequest { Token = "123456:ABC-def_ghi" }, "set-telegram-token"),
            (new RemoveTelegramTokenRequest(), "remove-telegram-token"),
            (new CreateTelegramPairingCodeRequest(), "create-telegram-pairing-code"),
            (new UnlinkTelegramChatRequest(), "unlink-telegram-chat"),
            (new SendTelegramTestMessageRequest(), "send-telegram-test-message"),
        };

        foreach (var (request, command) in requests)
        {
            var bytes = IpcMessageSerializer.SerializeRequest(request);
            var json = Encoding.UTF8.GetString(bytes);

            Assert.Contains($"\"command\": \"{command}\"", json);
            Assert.DoesNotContain("accessLevel", json);
            Assert.Equal(IpcAccessLevel.AdministratorOrPin, request.AccessLevel);
            Assert.Equal(request, IpcMessageSerializer.DeserializeRequest(bytes));
        }

        var withPin = new SetTelegramTokenRequest { Token = "123456:ABC-def_ghi", Pin = "4826" };
        var withPinJson = Encoding.UTF8.GetString(IpcMessageSerializer.SerializeRequest(withPin));
        Assert.Contains("\"pin\": \"4826\"", withPinJson);
        Assert.Contains("\"token\": \"123456:ABC-def_ghi\"", withPinJson);

        Assert.False(new TelegramSettingsRequest().LogSuccessfulExecution);
        Assert.True(new SetTelegramTokenRequest().LogSuccessfulExecution);

        var notificationSettings = new SetTelegramNotificationSettingsRequest
        {
            Pin = "4826",
            NotifyThresholds = false,
            NotificationThresholdMinutes = [30, 10],
            NotifyLimitExhausted = false,
            NotifyDailySummary = false,
            DailySummaryHour = 22,
            DailySummaryMinute = 15,
            NotifyForbiddenLaunch = true,
        };
        var notificationBytes = IpcMessageSerializer.SerializeRequest(notificationSettings);
        var notificationJson = Encoding.UTF8.GetString(notificationBytes);
        Assert.Contains("\"command\": \"set-telegram-notification-settings\"", notificationJson);
        Assert.Contains("\"notificationThresholdMinutes\": [", notificationJson);
        Assert.Contains("\"dailySummaryHour\": 22", notificationJson);
        Assert.Contains("\"pin\": \"4826\"", notificationJson);
        Assert.DoesNotContain("accessLevel", notificationJson);
        Assert.Equal(IpcAccessLevel.AdministratorOrPin, notificationSettings.AccessLevel);
        Assert.True(notificationSettings.LogSuccessfulExecution);
        var parsedNotification = Assert.IsType<SetTelegramNotificationSettingsRequest>(
            IpcMessageSerializer.DeserializeRequest(notificationBytes));
        Assert.Equal("4826", parsedNotification.Pin);
        Assert.False(parsedNotification.NotifyThresholds);
        Assert.Equal([30, 10], parsedNotification.NotificationThresholdMinutes);
        Assert.False(parsedNotification.NotifyLimitExhausted);
        Assert.False(parsedNotification.NotifyDailySummary);
        Assert.Equal(22, parsedNotification.DailySummaryHour);
        Assert.Equal(15, parsedNotification.DailySummaryMinute);
        Assert.True(parsedNotification.NotifyForbiddenLaunch);
    }

    [Fact]
    public void Extra_time_approval_requests_are_authenticated_and_do_not_require_pin()
    {
        var request = new RequestExtraTimeApprovalRequest();
        var requestBytes = IpcMessageSerializer.SerializeRequest(request);
        var requestJson = Encoding.UTF8.GetString(requestBytes);

        Assert.Contains("\"command\": \"request-extra-time-approval\"", requestJson);
        Assert.Contains($"\"minutes\": {ExtraTimeRequestRules.DefaultMinutes}", requestJson);
        Assert.DoesNotContain("\"pin\":", requestJson);
        Assert.DoesNotContain("accessLevel", requestJson);
        Assert.Equal(IpcAccessLevel.Authenticated, request.AccessLevel);
        Assert.True(request.LogSuccessfulExecution);
        var deserializedRequest = Assert.IsType<RequestExtraTimeApprovalRequest>(
            IpcMessageSerializer.DeserializeRequest(requestBytes));
        Assert.Equal(ExtraTimeRequestRules.DefaultMinutes, deserializedRequest.Minutes);
        Assert.Equal(15, deserializedRequest.Minutes);

        var statusRequest = new ExtraTimeApprovalStatusRequest { RequestId = "req-42" };
        var statusBytes = IpcMessageSerializer.SerializeRequest(statusRequest);
        var statusJson = Encoding.UTF8.GetString(statusBytes);

        Assert.Contains("\"command\": \"extra-time-approval-status\"", statusJson);
        Assert.Contains("\"requestId\": \"req-42\"", statusJson);
        Assert.DoesNotContain("\"pin\":", statusJson);
        Assert.Equal(IpcAccessLevel.Authenticated, statusRequest.AccessLevel);
        Assert.False(statusRequest.LogSuccessfulExecution);
        Assert.Equal(
            statusRequest,
            IpcMessageSerializer.DeserializeRequest(statusBytes));

        var cancelRequest = new CancelExtraTimeApprovalRequest { RequestId = "req-42" };
        var cancelBytes = IpcMessageSerializer.SerializeRequest(cancelRequest);
        var cancelJson = Encoding.UTF8.GetString(cancelBytes);
        Assert.Contains("\"command\": \"cancel-extra-time-approval\"", cancelJson);
        Assert.Contains("\"requestId\": \"req-42\"", cancelJson);
        Assert.DoesNotContain("\"pin\":", cancelJson);
        Assert.Equal(IpcAccessLevel.Authenticated, cancelRequest.AccessLevel);
        Assert.Equal(cancelRequest, IpcMessageSerializer.DeserializeRequest(cancelBytes));
    }

    [Fact]
    public void Telegram_settings_snapshot_roundtrips_without_token_or_chat_id()
    {
        var snapshot = new IpcTelegramSettingsSnapshot
        {
            TokenConfigured = true,
            Status = TelegramBotStatus.Ready,
            BotUsername = "TimeGuardTestBot",
            LastError = null,
            IsChatLinked = true,
            LinkedChatTitle = "Родитель",
            LinkedChats =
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
            PairingCode = "ABCD2345",
            PairingCodeRole = TelegramChatRole.Observer,
            PairingCodeExpiresAtUtc = new DateTimeOffset(2026, 12, 28, 10, 10, 0, TimeSpan.Zero),
            PollingState = TelegramPollingState.Error,
            LastPollingSuccessAtUtc = new DateTimeOffset(2026, 12, 28, 10, 5, 0, TimeSpan.Zero),
            LastPollingError = "Сетевая ошибка Telegram.",
            LastPollingErrorAtUtc = new DateTimeOffset(2026, 12, 28, 10, 6, 0, TimeSpan.Zero),
            Commands =
            [
                new IpcTelegramBotCommand("/status", "Остаток и прогноз"),
                new IpcTelegramBotCommand("/help", "Справка"),
            ],
        };

        var bytes = IpcMessageSerializer.SerializeResponse(IpcResponse.OkTelegramSettings(snapshot));
        var json = Encoding.UTF8.GetString(bytes);

        Assert.Contains("\"telegramSettings\":", json);
        Assert.Contains("\"tokenConfigured\": true", json);
        Assert.Contains("\"status\": \"Ready\"", json);
        Assert.Contains("\"botUsername\": \"TimeGuardTestBot\"", json);
        Assert.Contains("\"isChatLinked\": true", json);
        Assert.Contains("\"pairingCode\": \"ABCD2345\"", json);
        Assert.Contains("\"linkedChats\": [", json);
        Assert.Contains("\"linkId\": \"obs-1\"", json);
        Assert.Contains("\"role\": \"Observer\"", json);
        Assert.Contains("\"notifyThresholds\": true", json);
        Assert.Contains("\"notificationThresholdMinutes\": [", json);
        Assert.Contains("\"dailySummaryHour\": 21", json);
        Assert.Contains("\"pollingState\": \"Error\"", json);
        Assert.Contains("\"lastPollingSuccessAtUtc\": \"2026-12-28T10:05:00+00:00\"", json);
        Assert.Contains("\"lastPollingError\": \"Сетевая ошибка Telegram.\"", json);
        Assert.Contains("\"commands\": [", json);
        Assert.DoesNotContain("\"token\":", json);
        Assert.DoesNotContain("chatId", json);
        Assert.DoesNotContain("chat_id", json);

        var response = IpcMessageSerializer.DeserializeResponse(bytes);
        Assert.True(response.Success);
        Assert.Null(response.Status);
        Assert.Null(response.ExtraTimeRequest);
        var loaded = response.TelegramSettings!;
        Assert.Equal(
            snapshot with
            {
                NotificationThresholdMinutes = loaded.NotificationThresholdMinutes,
                Commands = loaded.Commands,
                LinkedChats = loaded.LinkedChats,
            },
            loaded);
        Assert.Equal(
            snapshot.NotificationThresholdMinutes,
            loaded.NotificationThresholdMinutes);
        Assert.Equal(snapshot.Commands, loaded.Commands);
    }

    [Fact]
    public void Extra_time_request_snapshot_roundtrips_all_statuses()
    {
        var created = new DateTimeOffset(2026, 12, 28, 10, 0, 0, TimeSpan.Zero);
        var snapshot = new IpcExtraTimeRequestSnapshot
        {
            Id = "req-1",
            Minutes = 30,
            Status = ExtraTimeRequestStatus.Pending,
            CreatedAtUtc = created,
            ExpiresAtUtc = created.AddMinutes(10),
        };

        var bytes = IpcMessageSerializer.SerializeResponse(IpcResponse.OkExtraTimeRequest(snapshot));
        var json = Encoding.UTF8.GetString(bytes);

        Assert.Contains("\"extraTimeRequest\":", json);
        Assert.Contains("\"status\": \"Pending\"", json);
        Assert.DoesNotContain("requesterSid", json);
        Assert.DoesNotContain("sid", json);

        var response = IpcMessageSerializer.DeserializeResponse(bytes);
        Assert.True(response.Success);
        Assert.Equal(snapshot, response.ExtraTimeRequest);
        Assert.Null(response.TelegramSettings);

        var approved = snapshot with
        {
            Status = ExtraTimeRequestStatus.Approved,
            DecidedAtUtc = created.AddMinutes(1),
        };
        var approvedResponse = IpcMessageSerializer.DeserializeResponse(
            IpcMessageSerializer.SerializeResponse(IpcResponse.OkExtraTimeRequest(approved)));
        Assert.Equal(approved, approvedResponse.ExtraTimeRequest);
        Assert.Equal(ExtraTimeRequestStatus.Approved, approvedResponse.ExtraTimeRequest!.Status);
    }

    [Fact]
    public void Status_summary_contains_only_safe_telegram_approval_flag()
    {
        var summary = new IpcStatusSummarySnapshot
        {
            Accounting = new IpcAccountingSummarySnapshot
            {
                LogicalDay = "2026-12-28",
                LimitMs = 180 * 60 * 1000,
                RemainingMs = 90 * 60 * 1000,
            },
            WarningThresholdMinutes = [10, 5, 1],
            TelegramApprovalAvailable = true,
        };

        var bytes = IpcMessageSerializer.SerializeResponse(IpcResponse.OkSummary(summary));
        var json = Encoding.UTF8.GetString(bytes);

        Assert.Contains("\"telegramApprovalAvailable\": true", json);
        Assert.DoesNotContain("token", json);
        Assert.DoesNotContain("botUsername", json);
        Assert.DoesNotContain("pairingCode", json);
        Assert.DoesNotContain("chatId", json);

        var response = IpcMessageSerializer.DeserializeResponse(bytes);
        Assert.NotNull(response.StatusSummary);
        Assert.True(response.StatusSummary.TelegramApprovalAvailable);

        var defaultSummary = IpcMessageSerializer.DeserializeResponse(
            IpcMessageSerializer.SerializeResponse(IpcResponse.OkSummary(
                new IpcStatusSummarySnapshot
                {
                    Accounting = new IpcAccountingSummarySnapshot(),
                })));
        Assert.False(defaultSummary.StatusSummary!.TelegramApprovalAvailable);
    }

    [Fact]
    public void New_response_factories_reject_null_snapshots()
    {
        Assert.Throws<ArgumentNullException>(() => IpcResponse.OkTelegramSettings(null!));
        Assert.Throws<ArgumentNullException>(() => IpcResponse.OkExtraTimeRequest(null!));
    }

    [Fact]
    public void Authorization_matrix_matches_telegram_settings_and_approval_rules()
    {
        var child = FakeClientIdentityProvider.Child;
        var admin = FakeClientIdentityProvider.Admin;

        // Настройки Telegram — как остальные настройки: администратор или PIN.
        var settingsRequests = new IpcRequest[]
        {
            new TelegramSettingsRequest(),
            new SetTelegramTokenRequest { Token = "123456:ABC" },
            new RemoveTelegramTokenRequest(),
            new CreateTelegramPairingCodeRequest(),
            new UnlinkTelegramChatRequest(),
            new SetTelegramNotificationSettingsRequest(),
            new SendTelegramTestMessageRequest(),
        };
        foreach (var request in settingsRequests)
        {
            Assert.False(IpcAuthorization.CanExecute(child, request));
            Assert.True(IpcAuthorization.CanExecute(child, request, pinVerified: true));
            Assert.True(IpcAuthorization.CanExecute(admin, request));
        }

        // Создание заявки доступно любому опознанному пользователю, в том числе ребёнку без PIN.
        var create = new RequestExtraTimeApprovalRequest { Minutes = 15 };
        Assert.True(IpcAuthorization.CanExecute(child, create));
        Assert.True(IpcAuthorization.CanExecute(admin, create));
        Assert.False(IpcAuthorization.CanExecute(child with { Sid = null }, create));

        var cancel = new CancelExtraTimeApprovalRequest { RequestId = "req-1" };
        Assert.True(IpcAuthorization.CanExecute(child, cancel));
        Assert.True(IpcAuthorization.CanExecute(admin, cancel));
        Assert.False(IpcAuthorization.CanExecute(child with { Sid = null }, cancel));

        // Статус заявки доступен только создателю (по SID) или администратору.
        var childSid = child.Sid!;
        Assert.True(IpcAuthorization.CanAccessExtraTimeRequest(child, childSid));
        Assert.True(IpcAuthorization.CanAccessExtraTimeRequest(child, childSid.ToLowerInvariant()));
        Assert.False(IpcAuthorization.CanAccessExtraTimeRequest(child, admin.Sid));
        Assert.True(IpcAuthorization.CanAccessExtraTimeRequest(admin, childSid));
        Assert.False(IpcAuthorization.CanAccessExtraTimeRequest(child with { Sid = null }, childSid));
        Assert.False(IpcAuthorization.CanAccessExtraTimeRequest(child, null));
        Assert.False(IpcAuthorization.CanAccessExtraTimeRequest(child, " "));
        Assert.False(IpcAuthorization.CanAccessExtraTimeRequest(null, childSid));
    }
}
