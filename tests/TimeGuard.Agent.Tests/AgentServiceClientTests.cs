using TimeGuard.Agent;
using TimeGuard.Core;
using TimeGuard.Ipc.Contracts;

namespace TimeGuard.Agent.Tests;

public sealed class AgentServiceClientTests
{
    private static (AgentServiceClient Client, FakeAgentServiceTransport Transport) Create()
    {
        var transport = new FakeAgentServiceTransport();
        return (new AgentServiceClient(transport), transport);
    }

    [Fact]
    public async Task GetStatus_sends_status_request()
    {
        var (client, transport) = Create();
        var response = AgentTestData.OkStatus();
        transport.Handler = _ => response;

        var result = await client.GetStatusAsync();

        Assert.Same(response, result);
        Assert.IsType<StatusRequest>(Assert.Single(transport.Requests));
    }

    [Fact]
    public async Task GetStatusSummary_sends_status_summary_request()
    {
        var (client, transport) = Create();
        var response = AgentTestData.OkSummary();
        transport.Handler = _ => response;

        var result = await client.GetStatusSummaryAsync();

        Assert.Same(response, result);
        Assert.IsType<StatusSummaryRequest>(Assert.Single(transport.Requests));
    }

    [Fact]
    public async Task SendTelemetry_sends_request_as_is()
    {
        var (client, transport) = Create();
        var request = new AgentTelemetryRequest
        {
            ForegroundPath = @"C:\Games\game.exe",
            ForegroundSha256 = new string('a', 64),
            ScreenLocked = true,
        };

        var result = await client.SendTelemetryAsync(request);

        Assert.Same(request, Assert.Single(transport.Requests));
        Assert.True(result.Success);
    }

    [Fact]
    public async Task GrantExtraTime_uses_15_minutes_by_default_and_passes_values()
    {
        var (client, transport) = Create();

        await client.GrantExtraTimeAsync();
        await client.GrantExtraTimeAsync(30, "4826");

        var first = Assert.IsType<GrantExtraTimeRequest>(transport.Requests[0]);
        Assert.Equal(15, first.Minutes);
        Assert.Null(first.Pin);

        var second = Assert.IsType<GrantExtraTimeRequest>(transport.Requests[1]);
        Assert.Equal(30, second.Minutes);
        Assert.Equal("4826", second.Pin);
    }

    [Fact]
    public async Task VerifyPin_sends_pin_without_validation()
    {
        var (client, transport) = Create();

        await client.VerifyPinAsync("4826");
        await client.VerifyPinAsync(null);

        var first = Assert.IsType<VerifyPinRequest>(transport.Requests[0]);
        Assert.Equal("4826", first.Pin);
        var second = Assert.IsType<VerifyPinRequest>(transport.Requests[1]);
        Assert.Null(second.Pin);
    }

    [Fact]
    public async Task Settings_commands_build_requests_with_pin()
    {
        var (client, transport) = Create();

        await client.SetLimitAsync(DayOfWeek.Monday, 90, "4826");
        await client.SetResetHourAsync(5);
        await client.AddRuleAsync(@"C:\Games\bad.exe", null, AppStatus.Forbidden, pin: "4826");
        await client.RemoveRuleAsync(null, new string('a', 64), AppStatus.Unlimited);
        await client.SetWarningThresholdsAsync([15, 5, 1], "4826");
        await client.SetPinAsync("4826", "1357");

        var setLimit = Assert.IsType<SetLimitRequest>(transport.Requests[0]);
        Assert.Equal(DayOfWeek.Monday, setLimit.Day);
        Assert.Equal(90, setLimit.Minutes);
        Assert.Equal("4826", setLimit.Pin);

        var setResetHour = Assert.IsType<SetResetHourRequest>(transport.Requests[1]);
        Assert.Equal(5, setResetHour.ResetHour);
        Assert.Null(setResetHour.Pin);

        var addRule = Assert.IsType<AddRuleRequest>(transport.Requests[2]);
        Assert.Equal(@"C:\Games\bad.exe", addRule.Path);
        Assert.Null(addRule.Sha256);
        Assert.Equal(AppStatus.Forbidden, addRule.Status);
        Assert.Equal(ChildInheritanceMode.None, addRule.ChildInheritance);
        Assert.Equal("4826", addRule.Pin);

        var removeRule = Assert.IsType<RemoveRuleRequest>(transport.Requests[3]);
        Assert.Null(removeRule.Path);
        Assert.Equal(new string('a', 64), removeRule.Sha256);
        Assert.Equal(AppStatus.Unlimited, removeRule.Status);
        Assert.Null(removeRule.Pin);

        var thresholds = Assert.IsType<SetWarningThresholdsRequest>(transport.Requests[4]);
        Assert.Equal([15, 5, 1], thresholds.Minutes);
        Assert.Equal("4826", thresholds.Pin);

        var setPin = Assert.IsType<SetPinRequest>(transport.Requests[5]);
        Assert.Equal("4826", setPin.CurrentPin);
        Assert.Equal("1357", setPin.NewPin);
    }

    [Fact]
    public async Task SetWarningThresholds_copies_list_and_rejects_null()
    {
        var (client, transport) = Create();
        var minutes = new List<int> { 10, 5, 1 };

        await client.SetWarningThresholdsAsync(minutes);
        minutes[0] = 20;

        var request = Assert.IsType<SetWarningThresholdsRequest>(Assert.Single(transport.Requests));
        Assert.Equal([10, 5, 1], request.Minutes);
        await Assert.ThrowsAsync<ArgumentNullException>(
            () => client.SetWarningThresholdsAsync(null!));
        Assert.Single(transport.Requests);
    }

    [Fact]
    public async Task AddRule_passes_child_inheritance_mode_and_pin()
    {
        var (client, transport) = Create();

        await client.AddRuleAsync(
            @"C:\Apps\opencode.exe",
            null,
            AppStatus.Unlimited,
            ChildInheritanceMode.AllDescendants,
            "4826");

        var request = Assert.IsType<AddRuleRequest>(Assert.Single(transport.Requests));
        Assert.Equal(@"C:\Apps\opencode.exe", request.Path);
        Assert.Null(request.Sha256);
        Assert.Equal(AppStatus.Unlimited, request.Status);
        Assert.Equal(ChildInheritanceMode.AllDescendants, request.ChildInheritance);
        Assert.Equal("4826", request.Pin);
    }

    [Fact]
    public async Task RemoveRule_passes_optional_status_and_pin()
    {
        var (client, transport) = Create();

        await client.RemoveRuleAsync(@"C:\Games\game.exe", null, status: null, pin: "4826");

        var request = Assert.IsType<RemoveRuleRequest>(Assert.Single(transport.Requests));
        Assert.Equal(@"C:\Games\game.exe", request.Path);
        Assert.Null(request.Sha256);
        Assert.Null(request.Status);
        Assert.Equal("4826", request.Pin);
    }

    [Fact]
    public async Task Statistics_and_applications_use_expected_defaults()
    {
        var (client, transport) = Create();

        await client.GetStatisticsAsync();
        await client.GetStatisticsAsync(14);
        await client.GetApplicationsAsync();

        var defaultStatistics = Assert.IsType<StatisticsRequest>(transport.Requests[0]);
        Assert.Equal(7, defaultStatistics.Days);
        var customStatistics = Assert.IsType<StatisticsRequest>(transport.Requests[1]);
        Assert.Equal(14, customStatistics.Days);
        Assert.IsType<ApplicationsRequest>(transport.Requests[2]);
    }

    [Fact]
    public async Task Telegram_commands_build_requests_with_pin_and_token()
    {
        var (client, transport) = Create();

        await client.GetTelegramSettingsAsync("4826");
        await client.SetTelegramTokenAsync("123456789:ABCDEFGHIJKLMNOPQRSTUVWXYZ_abcdefghi-123", "4826");
        await client.RemoveTelegramTokenAsync("4826");
        await client.CreateTelegramPairingCodeAsync(TelegramChatRole.Observer, "4826");
        await client.UnlinkTelegramChatAsync("link-1", "4826");

        var settings = Assert.IsType<TelegramSettingsRequest>(transport.Requests[0]);
        Assert.Equal("4826", settings.Pin);

        var setToken = Assert.IsType<SetTelegramTokenRequest>(transport.Requests[1]);
        Assert.Equal("123456789:ABCDEFGHIJKLMNOPQRSTUVWXYZ_abcdefghi-123", setToken.Token);
        Assert.Equal("4826", setToken.Pin);

        Assert.Equal("4826", Assert.IsType<RemoveTelegramTokenRequest>(transport.Requests[2]).Pin);
        var pairing = Assert.IsType<CreateTelegramPairingCodeRequest>(transport.Requests[3]);
        Assert.Equal("4826", pairing.Pin);
        Assert.Equal(TelegramChatRole.Observer, pairing.Role);
        var unlink = Assert.IsType<UnlinkTelegramChatRequest>(transport.Requests[4]);
        Assert.Equal("4826", unlink.Pin);
        Assert.Equal("link-1", unlink.LinkId);
        Assert.Equal(5, transport.Requests.Count);

        var notificationSettings = new SetTelegramNotificationSettingsRequest
        {
            Pin = "4826",
            NotifyThresholds = false,
            NotificationThresholdMinutes = [30, 10],
            NotifyForbiddenLaunch = true,
        };
        await client.SetTelegramNotificationSettingsAsync(notificationSettings);
        Assert.Same(notificationSettings, Assert.IsType<SetTelegramNotificationSettingsRequest>(
            transport.Requests[5]));
        await Assert.ThrowsAsync<ArgumentNullException>(
            () => client.SetTelegramNotificationSettingsAsync(null!));

        await client.SendTelegramTestMessageAsync("4826");
        var testMessage = Assert.IsType<SendTelegramTestMessageRequest>(transport.Requests[6]);
        Assert.Equal("4826", testMessage.Pin);
    }

    [Fact]
    public async Task Approval_commands_build_request_and_status_requests()
    {
        var (client, transport) = Create();

        await client.RequestExtraTimeApprovalAsync();
        await client.RequestExtraTimeApprovalAsync(30);
        await client.GetExtraTimeApprovalStatusAsync("req-123");
        await client.CancelExtraTimeApprovalAsync("req-123");

        var defaultRequest = Assert.IsType<RequestExtraTimeApprovalRequest>(transport.Requests[0]);
        Assert.Equal(15, defaultRequest.Minutes);
        var customRequest = Assert.IsType<RequestExtraTimeApprovalRequest>(transport.Requests[1]);
        Assert.Equal(30, customRequest.Minutes);
        var statusRequest = Assert.IsType<ExtraTimeApprovalStatusRequest>(transport.Requests[2]);
        Assert.Equal("req-123", statusRequest.RequestId);
        var cancelRequest = Assert.IsType<CancelExtraTimeApprovalRequest>(transport.Requests[3]);
        Assert.Equal("req-123", cancelRequest.RequestId);
        Assert.Equal(4, transport.Requests.Count);
    }

    [Fact]
    public async Task Sends_same_cancellation_token_and_returns_same_response()
    {
        var (client, transport) = Create();
        using var cts = new CancellationTokenSource();
        var response = IpcResponse.Accepted();
        transport.Handler = _ => response;

        var result = await client.GetStatusAsync(cts.Token);

        Assert.Same(response, result);
        Assert.Equal(cts.Token, Assert.Single(transport.Tokens));
    }

    [Fact]
    public async Task Null_arguments_are_rejected_before_sending()
    {
        Assert.Throws<ArgumentNullException>(() => new AgentServiceClient(null!));
        var (client, transport) = Create();

        await Assert.ThrowsAsync<ArgumentNullException>(
            () => client.SendTelemetryAsync(null!));
        Assert.Empty(transport.Requests);
    }
}
