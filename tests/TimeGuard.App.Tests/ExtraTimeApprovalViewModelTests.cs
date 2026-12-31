using TimeGuard.Agent;
using TimeGuard.App.Core.ViewModels;
using TimeGuard.Core;
using TimeGuard.Ipc;
using TimeGuard.Ipc.Contracts;

namespace TimeGuard.App.Tests;

public sealed class ExtraTimeApprovalViewModelTests
{
    private static AgentStatusViewModel CreateStatus(
        bool admin = false,
        FakeAgentServiceClient? client = null,
        FakeNotificationService? notifications = null)
    {
        client ??= new FakeAgentServiceClient();
        notifications ??= new FakeNotificationService();
        var session = new AgentSessionInfo(
            admin ? 1 : 2,
            admin ? @"TESTPC\TestAdmin" : @"TESTPC\TestChild",
            "S-1",
            admin);
        return new AgentStatusViewModel(
            session,
            client,
            new FakePinPromptService(),
            notifications,
            new FakeNavigation(),
            new FakeSettingsAccessService());
    }

    private static AgentStatusViewModel ApplyStatus(
        AgentStatusViewModel status,
        bool telegramApprovalAvailable,
        bool isExhausted = false,
        long remainingMs = 600_000)
    {
        status.ApplyStatus(AppTestData.Summary(
            isExhausted: isExhausted,
            remainingMs: remainingMs,
            telegramApprovalAvailable: telegramApprovalAvailable));
        return status;
    }

    [Fact]
    public async Task Request_button_is_available_only_for_child_with_telegram_approval()
    {
        var client = new FakeAgentServiceClient();
        var notifications = new FakeNotificationService();
        var status = CreateStatus(client: client, notifications: notifications);
        using var vm = new ExtraTimeDialogViewModel(status, notifications);

        Assert.False(vm.CanRequestParentApproval);
        Assert.False(vm.RequestApprovalCommand.CanExecute(null));
        var unavailable = await vm.RequestApprovalAsync();
        Assert.False(unavailable.Succeeded);
        Assert.Contains("недоступно", unavailable.ErrorMessage);
        Assert.Empty(client.Requests);
        Assert.False(vm.Form.IsWaitingForApproval);

        var changed = new List<string?>();
        vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        ApplyStatus(status, telegramApprovalAvailable: true);

        Assert.True(vm.CanRequestParentApproval);
        Assert.True(vm.RequestApprovalCommand.CanExecute(null));
        Assert.Contains(nameof(ExtraTimeGrantViewModel.CanRequestParentApproval), changed);

        ApplyStatus(status, telegramApprovalAvailable: false);
        Assert.False(vm.CanRequestParentApproval);
        Assert.False(vm.RequestApprovalCommand.CanExecute(null));

        var adminStatus = ApplyStatus(
            CreateStatus(admin: true, client: client, notifications: notifications),
            telegramApprovalAvailable: true);
        using var adminVm = new ExtraTimeDialogViewModel(adminStatus, notifications);
        Assert.False(adminVm.CanRequestParentApproval);
        Assert.False(adminVm.RequestApprovalCommand.CanExecute(null));

        var childStatus = ApplyStatus(
            CreateStatus(client: client, notifications: notifications),
            telegramApprovalAvailable: true);
        using var childVm = new ExtraTimeDialogViewModel(childStatus, notifications);
        Assert.True(childVm.CanRequestParentApproval);
        childVm.Form.MinutesText = "0";
        var invalid = await childVm.RequestApprovalAsync();
        Assert.False(invalid.Succeeded);
        Assert.Contains("1 до 1440", childVm.Form.Error);
        Assert.Empty(client.Requests);
        Assert.False(childVm.Form.IsWaitingForApproval);
    }

    [Fact]
    public async Task Request_approval_sends_minutes_without_pin_and_polls_until_approved()
    {
        var time = new ManualAppTimeProvider();
        var statusCalls = 0;
        var client = new FakeAgentServiceClient
        {
            RequestExtraTimeApprovalHandler = (minutes, _) => Task.FromResult(
                IpcResponse.OkExtraTimeRequest(
                    AppTestData.ExtraTimeRequest(id: "req-1", minutes: minutes))),
            GetExtraTimeApprovalStatusHandler = (requestId, _) =>
            {
                statusCalls++;
                Assert.Equal("req-1", requestId);
                var status = statusCalls < 2
                    ? ExtraTimeRequestStatus.Pending
                    : ExtraTimeRequestStatus.Approved;
                return Task.FromResult(IpcResponse.OkExtraTimeRequest(
                    AppTestData.ExtraTimeRequest(
                        id: requestId,
                        minutes: 30,
                        status: status,
                        decidedAtUtc: status == ExtraTimeRequestStatus.Approved
                            ? time.GetUtcNow()
                            : null)));
            },
            SummaryStatusHandler = _ => Task.FromResult(AppTestData.OkSummary(
                limitMs: 210 * 60_000L,
                remainingMs: 30 * 60_000L,
                isExhausted: false,
                telegramApprovalAvailable: true)),
        };
        var notifications = new FakeNotificationService();
        var status = ApplyStatus(
            CreateStatus(client: client, notifications: notifications),
            telegramApprovalAvailable: true,
            isExhausted: true,
            remainingMs: 0);
        using var vm = new ExhaustedWindowViewModel(status, notifications, time);
        vm.Form.MinutesText = "30";
        vm.Form.Pin = "0000";

        var result = await vm.RequestApprovalAsync();

        Assert.True(result.Succeeded);
        var request = Assert.IsType<RequestExtraTimeApprovalRequest>(
            Assert.Single(client.Requests));
        Assert.Equal(30, request.Minutes);
        Assert.True(vm.Form.IsWaitingForApproval);
        Assert.Equal("Ожидает подтверждения родителя…", vm.Form.WaitingMessage);
        Assert.False(vm.Form.HasError);
        Assert.False(vm.GrantCommand.CanExecute(null));
        Assert.False(vm.RequestApprovalCommand.CanExecute(null));
        Assert.Equal(0, client.ApprovalStatusCalls);
        Assert.Empty(notifications.Infos);

        time.Advance(TimeSpan.FromSeconds(1));
        await Task.Delay(30);
        Assert.Equal(0, client.ApprovalStatusCalls);

        time.Advance(TimeSpan.FromSeconds(1));
        await WaitUntil(() => client.ApprovalStatusCalls == 1);
        Assert.True(vm.Form.IsWaitingForApproval);
        await WaitUntil(() => time.HasPendingTimer);

        time.Advance(ExtraTimeGrantViewModel.ApprovalPollInterval);
        await WaitUntil(() => !vm.Form.IsWaitingForApproval);

        Assert.Equal(2, client.ApprovalStatusCalls);
        Assert.Equal(1, client.SummaryStatusCalls);
        Assert.True(status.HasStatus);
        Assert.False(status.IsExhausted);
        Assert.Equal("30 мин", status.RemainingText);
        Assert.True(vm.GrantCommand.CanExecute(null));
        Assert.True(vm.RequestApprovalCommand.CanExecute(null));
        var info = Assert.Single(notifications.Infos);
        Assert.Contains("Родитель одобрил", info.Message);
        Assert.Contains("30 минут", info.Message);
        Assert.Empty(notifications.Errors);
        Assert.Equal(string.Empty, vm.Form.Pin);

        time.Advance(TimeSpan.FromSeconds(10));
        await Task.Delay(30);
        Assert.Equal(2, client.ApprovalStatusCalls);
    }

    [Fact]
    public async Task Approved_window_closed_by_status_update_still_receives_notification()
    {
        var time = new ManualAppTimeProvider();
        var client = new FakeAgentServiceClient
        {
            RequestExtraTimeApprovalHandler = (minutes, _) => Task.FromResult(
                AppTestData.OkExtraTimeRequest(minutes: minutes)),
            GetExtraTimeApprovalStatusHandler = (requestId, _) => Task.FromResult(
                IpcResponse.OkExtraTimeRequest(
                    AppTestData.ExtraTimeRequest(
                        id: requestId,
                        minutes: 15,
                        status: ExtraTimeRequestStatus.Approved,
                        decidedAtUtc: time.GetUtcNow()))),
            SummaryStatusHandler = _ => Task.FromResult(AppTestData.OkSummary(
                remainingMs: 15 * 60_000L,
                isExhausted: false,
                telegramApprovalAvailable: true)),
        };
        var notifications = new FakeNotificationService();
        var status = ApplyStatus(
            CreateStatus(client: client, notifications: notifications),
            telegramApprovalAvailable: true,
            isExhausted: true,
            remainingMs: 0);
        var vm = new ExhaustedWindowViewModel(status, notifications, time);
        status.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(AgentStatusViewModel.IsExhausted) && !status.IsExhausted)
            {
                // WpfNavigationService закрывает окно «Время вышло» при снятии исчерпания.
                vm.Dispose();
            }
        };

        Assert.True((await vm.RequestApprovalAsync()).Succeeded);
        time.Advance(ExtraTimeGrantViewModel.ApprovalPollInterval);
        await WaitUntil(() => notifications.Infos.Count == 1);

        Assert.False(status.IsExhausted);
        Assert.Contains("Родитель одобрил", Assert.Single(notifications.Infos).Message);
        Assert.Equal(1, client.SummaryStatusCalls);
    }

    [Fact]
    public async Task Approved_dialog_requests_close_after_status_refresh()
    {
        var time = new ManualAppTimeProvider();
        var client = new FakeAgentServiceClient
        {
            RequestExtraTimeApprovalHandler = (minutes, _) => Task.FromResult(
                AppTestData.OkExtraTimeRequest(minutes: minutes)),
            GetExtraTimeApprovalStatusHandler = (requestId, _) => Task.FromResult(
                IpcResponse.OkExtraTimeRequest(
                    AppTestData.ExtraTimeRequest(
                        id: requestId,
                        status: ExtraTimeRequestStatus.Approved,
                        decidedAtUtc: time.GetUtcNow()))),
        };
        var notifications = new FakeNotificationService();
        var status = ApplyStatus(
            CreateStatus(client: client, notifications: notifications),
            telegramApprovalAvailable: true);
        using var vm = new ExtraTimeDialogViewModel(status, notifications, time);
        var closeRequests = 0;
        vm.CloseRequested += () => closeRequests++;

        Assert.True((await vm.RequestApprovalAsync()).Succeeded);
        time.Advance(ExtraTimeGrantViewModel.ApprovalPollInterval);

        await WaitUntil(() => closeRequests == 1);

        Assert.False(vm.Form.IsWaitingForApproval);
        Assert.Equal(1, client.SummaryStatusCalls);
        Assert.Contains("Родитель одобрил", Assert.Single(notifications.Infos).Message);
        Assert.Empty(notifications.Errors);
    }

    [Theory]
    [InlineData(ExtraTimeRequestStatus.Denied, "отклонил")]
    [InlineData(ExtraTimeRequestStatus.Expired, "истёк")]
    [InlineData(ExtraTimeRequestStatus.Cancelled, "отменена")]
    public async Task Denied_expired_or_cancelled_request_allows_retry_or_pin(
        ExtraTimeRequestStatus outcome,
        string expectedMessagePart)
    {
        var time = new ManualAppTimeProvider();
        var client = new FakeAgentServiceClient
        {
            RequestExtraTimeApprovalHandler = (minutes, _) => Task.FromResult(
                AppTestData.OkExtraTimeRequest(minutes: minutes)),
            GetExtraTimeApprovalStatusHandler = (requestId, _) => Task.FromResult(
                IpcResponse.OkExtraTimeRequest(
                    AppTestData.ExtraTimeRequest(
                        id: requestId,
                        status: outcome,
                        decidedAtUtc: time.GetUtcNow()))),
        };
        var notifications = new FakeNotificationService();
        var status = ApplyStatus(
            CreateStatus(client: client, notifications: notifications),
            telegramApprovalAvailable: true);
        using var vm = new ExhaustedWindowViewModel(status, notifications, time);

        Assert.True((await vm.RequestApprovalAsync()).Succeeded);
        time.Advance(ExtraTimeGrantViewModel.ApprovalPollInterval);
        await WaitUntil(() => !vm.Form.IsWaitingForApproval);

        Assert.True(vm.Form.HasError);
        Assert.Contains(expectedMessagePart, vm.Form.Error);
        Assert.Contains("Время не добавлено", vm.Form.Error);
        Assert.Contains("PIN", vm.Form.Error);
        Assert.True(vm.GrantCommand.CanExecute(null));
        Assert.True(vm.RequestApprovalCommand.CanExecute(null));
        Assert.Empty(notifications.Infos);
        Assert.Equal(1, client.ApprovalStatusCalls);

        Assert.True((await vm.RequestApprovalAsync()).Succeeded);
        Assert.True(vm.Form.IsWaitingForApproval);
        Assert.Equal(2, client.Requests.OfType<RequestExtraTimeApprovalRequest>().Count());

        vm.ClearInput();
        time.Advance(TimeSpan.FromSeconds(10));
        await Task.Delay(30);
        Assert.Equal(1, client.ApprovalStatusCalls);
    }

    [Fact]
    public async Task After_denied_child_can_grant_with_pin()
    {
        var time = new ManualAppTimeProvider();
        var client = new FakeAgentServiceClient
        {
            RequestExtraTimeApprovalHandler = (minutes, _) => Task.FromResult(
                AppTestData.OkExtraTimeRequest(minutes: minutes)),
            GetExtraTimeApprovalStatusHandler = (requestId, _) => Task.FromResult(
                IpcResponse.OkExtraTimeRequest(
                    AppTestData.ExtraTimeRequest(
                        id: requestId,
                        status: ExtraTimeRequestStatus.Denied,
                        decidedAtUtc: time.GetUtcNow()))),
            GrantHandler = (minutes, pin, _) => Task.FromResult(pin == "4826"
                ? AppTestData.OkStatus(
                    limitMs: (180 + minutes) * 60_000L,
                    remainingMs: minutes * 60_000L,
                    isExhausted: false)
                : IpcResponse.Error(IpcErrorCodes.PinInvalid, "Неверный PIN.")),
        };
        var notifications = new FakeNotificationService();
        var status = ApplyStatus(
            CreateStatus(client: client, notifications: notifications),
            telegramApprovalAvailable: true,
            isExhausted: true,
            remainingMs: 0);
        using var vm = new ExhaustedWindowViewModel(status, notifications, time);

        Assert.True((await vm.RequestApprovalAsync()).Succeeded);
        time.Advance(ExtraTimeGrantViewModel.ApprovalPollInterval);
        await WaitUntil(() => !vm.Form.IsWaitingForApproval);
        Assert.True(vm.Form.HasError);

        vm.Form.MinutesText = "20";
        vm.Form.Pin = "4826";
        var granted = await vm.GrantExtraTimeAsync();

        Assert.True(granted.Succeeded);
        Assert.False(vm.Form.HasError);
        Assert.Equal(string.Empty, vm.Form.Pin);
        Assert.False(status.IsExhausted);
        Assert.Equal("20 мин", status.RemainingText);
        var grant = Assert.IsType<GrantExtraTimeRequest>(
            Assert.Single(client.Requests.OfType<GrantExtraTimeRequest>()));
        Assert.Equal(20, grant.Minutes);
        Assert.Equal("4826", grant.Pin);
        Assert.Contains("Добавлено 20 минут.", Assert.Single(notifications.Infos).Message);
    }

    [Fact]
    public async Task Service_error_on_request_keeps_form_editable_and_retryable()
    {
        var time = new ManualAppTimeProvider();
        var attempts = 0;
        var client = new FakeAgentServiceClient
        {
            RequestExtraTimeApprovalHandler = (minutes, _) =>
            {
                attempts++;
                return Task.FromResult(attempts == 1
                    ? IpcResponse.Error(
                        IpcErrorCodes.InvalidRequest,
                        "Превышен лимит заявок на дополнительное время: не более 3 в час.")
                    : AppTestData.OkExtraTimeRequest(minutes: minutes));
            },
        };
        var notifications = new FakeNotificationService();
        var status = ApplyStatus(
            CreateStatus(client: client, notifications: notifications),
            telegramApprovalAvailable: true);
        using var vm = new ExtraTimeDialogViewModel(status, notifications, time);
        vm.Form.MinutesText = "25";

        var failed = await vm.RequestApprovalAsync();

        Assert.False(failed.Succeeded);
        Assert.Contains("не более 3 в час", vm.Form.Error);
        Assert.False(vm.Form.IsWaitingForApproval);
        Assert.True(vm.GrantCommand.CanExecute(null));
        Assert.True(vm.RequestApprovalCommand.CanExecute(null));
        Assert.Single(client.Requests);
        time.Advance(TimeSpan.FromSeconds(10));
        await Task.Delay(30);
        Assert.Equal(0, client.ApprovalStatusCalls);

        var retried = await vm.RequestApprovalAsync();

        Assert.True(retried.Succeeded);
        Assert.False(vm.Form.HasError);
        Assert.True(vm.Form.IsWaitingForApproval);
        Assert.Equal(2, client.Requests.OfType<RequestExtraTimeApprovalRequest>().Count());
    }

    [Fact]
    public async Task Service_error_on_status_poll_stops_waiting_and_shows_error()
    {
        var time = new ManualAppTimeProvider();
        var client = new FakeAgentServiceClient
        {
            RequestExtraTimeApprovalHandler = (minutes, _) => Task.FromResult(
                AppTestData.OkExtraTimeRequest(minutes: minutes)),
            GetExtraTimeApprovalStatusHandler = (_, _) => Task.FromResult(
                IpcResponse.Error(IpcErrorCodes.InvalidRequest, "Заявка не найдена.")),
        };
        var notifications = new FakeNotificationService();
        var status = ApplyStatus(
            CreateStatus(client: client, notifications: notifications),
            telegramApprovalAvailable: true);
        using var vm = new ExtraTimeDialogViewModel(status, notifications, time);

        Assert.True((await vm.RequestApprovalAsync()).Succeeded);
        time.Advance(ExtraTimeGrantViewModel.ApprovalPollInterval);
        await WaitUntil(() => !vm.Form.IsWaitingForApproval);

        Assert.True(vm.Form.HasError);
        Assert.Contains("Заявка не найдена.", vm.Form.Error);
        Assert.True(vm.GrantCommand.CanExecute(null));
        Assert.True(vm.RequestApprovalCommand.CanExecute(null));
        Assert.Empty(notifications.Infos);

        time.Advance(TimeSpan.FromSeconds(10));
        await Task.Delay(30);
        Assert.Equal(1, client.ApprovalStatusCalls);
    }

    [Fact]
    public async Task Waiting_window_shows_countdown_and_ticks_every_second()
    {
        var time = new ManualAppTimeProvider();
        var client = new FakeAgentServiceClient
        {
            RequestExtraTimeApprovalHandler = (minutes, _) => Task.FromResult(
                IpcResponse.OkExtraTimeRequest(
                    AppTestData.ExtraTimeRequest(
                        id: "req-countdown",
                        minutes: minutes,
                        expiresAtUtc: time.GetUtcNow().AddMinutes(10)))),
        };
        var notifications = new FakeNotificationService();
        var status = ApplyStatus(
            CreateStatus(client: client, notifications: notifications),
            telegramApprovalAvailable: true);
        using var vm = new ExhaustedWindowViewModel(status, notifications, time);

        Assert.True((await vm.RequestApprovalAsync()).Succeeded);
        Assert.True(vm.Form.IsWaitingForApproval);
        Assert.Equal("До истечения заявки: 10:00", vm.Form.ApprovalCountdownText);
        Assert.True(vm.CancelApprovalCommand.CanExecute(null));

        time.Advance(TimeSpan.FromSeconds(1));
        await WaitUntil(() => vm.Form.ApprovalCountdownText == "До истечения заявки: 09:59");
        Assert.Equal(0, client.ApprovalStatusCalls);

        time.Advance(TimeSpan.FromSeconds(59));
        await WaitUntil(() => vm.Form.ApprovalCountdownText == "До истечения заявки: 09:00");

        vm.Dispose();
        Assert.False(vm.Form.IsWaitingForApproval);
        Assert.Equal(string.Empty, vm.Form.ApprovalCountdownText);
        Assert.False(vm.CancelApprovalCommand.CanExecute(null));
    }

    [Fact]
    public async Task Cancel_button_calls_service_stops_waiting_and_explains_outcome()
    {
        var time = new ManualAppTimeProvider();
        var client = new FakeAgentServiceClient
        {
            RequestExtraTimeApprovalHandler = (minutes, _) => Task.FromResult(
                IpcResponse.OkExtraTimeRequest(
                    AppTestData.ExtraTimeRequest(
                        id: "req-cancel",
                        minutes: minutes,
                        expiresAtUtc: time.GetUtcNow().AddMinutes(10)))),
            CancelExtraTimeApprovalHandler = (requestId, _) => Task.FromResult(
                IpcResponse.OkExtraTimeRequest(
                    AppTestData.ExtraTimeRequest(
                        id: requestId,
                        minutes: 15,
                        status: ExtraTimeRequestStatus.Cancelled,
                        decidedAtUtc: time.GetUtcNow()))),
        };
        var notifications = new FakeNotificationService();
        var status = ApplyStatus(
            CreateStatus(client: client, notifications: notifications),
            telegramApprovalAvailable: true);
        using var vm = new ExhaustedWindowViewModel(status, notifications, time);

        Assert.True((await vm.RequestApprovalAsync()).Succeeded);
        Assert.True(vm.Form.IsWaitingForApproval);

        var result = await vm.CancelApprovalAsync();

        Assert.True(result.Succeeded);
        Assert.Equal(1, client.CancelApprovalCalls);
        var cancelRequest = Assert.IsType<CancelExtraTimeApprovalRequest>(
            Assert.Single(client.Requests.OfType<CancelExtraTimeApprovalRequest>()));
        Assert.Equal("req-cancel", cancelRequest.RequestId);
        Assert.False(vm.Form.IsWaitingForApproval);
        Assert.True(vm.Form.HasError);
        Assert.Contains("Заявка отменена", vm.Form.Error);
        Assert.Contains("Время не добавлено", vm.Form.Error);
        Assert.Equal(string.Empty, vm.Form.ApprovalCountdownText);
        Assert.True(vm.GrantCommand.CanExecute(null));
        Assert.True(vm.RequestApprovalCommand.CanExecute(null));
        Assert.False(vm.CancelApprovalCommand.CanExecute(null));
        Assert.Empty(notifications.Infos);
        Assert.Equal(0, client.ApprovalStatusCalls);

        time.Advance(TimeSpan.FromSeconds(10));
        await Task.Delay(30);
        Assert.Equal(0, client.ApprovalStatusCalls);
    }

    [Fact]
    public async Task Cancel_failure_keeps_waiting_and_allows_retry()
    {
        var time = new ManualAppTimeProvider();
        var client = new FakeAgentServiceClient
        {
            RequestExtraTimeApprovalHandler = (minutes, _) => Task.FromResult(
                IpcResponse.OkExtraTimeRequest(
                    AppTestData.ExtraTimeRequest(
                        id: "req-cancel-fail",
                        minutes: minutes,
                        expiresAtUtc: time.GetUtcNow().AddMinutes(10)))),
            CancelExtraTimeApprovalHandler = (_, _) => Task.FromResult(
                IpcResponse.Error(IpcErrorCodes.InvalidRequest, "Служба недоступна.")),
        };
        var notifications = new FakeNotificationService();
        var status = ApplyStatus(
            CreateStatus(client: client, notifications: notifications),
            telegramApprovalAvailable: true);
        using var vm = new ExhaustedWindowViewModel(status, notifications, time);

        Assert.True((await vm.RequestApprovalAsync()).Succeeded);
        var failed = await vm.CancelApprovalAsync();

        Assert.False(failed.Succeeded);
        Assert.True(vm.Form.IsWaitingForApproval);
        Assert.Contains("Служба недоступна", vm.Form.Error);
        Assert.True(vm.CancelApprovalCommand.CanExecute(null));
        Assert.Equal(1, client.CancelApprovalCalls);
    }

    [Fact]
    public async Task Dispose_and_clear_input_cancel_polling()
    {
        var time = new ManualAppTimeProvider();
        var client = new FakeAgentServiceClient
        {
            RequestExtraTimeApprovalHandler = (minutes, _) => Task.FromResult(
                AppTestData.OkExtraTimeRequest(minutes: minutes)),
            GetExtraTimeApprovalStatusHandler = (requestId, _) => Task.FromResult(
                IpcResponse.OkExtraTimeRequest(AppTestData.ExtraTimeRequest(id: requestId))),
        };
        var notifications = new FakeNotificationService();
        var status = ApplyStatus(
            CreateStatus(client: client, notifications: notifications),
            telegramApprovalAvailable: true);
        var disposedVm = new ExhaustedWindowViewModel(status, notifications, time);

        Assert.True((await disposedVm.RequestApprovalAsync()).Succeeded);
        Assert.True(disposedVm.Form.IsWaitingForApproval);
        time.Advance(ExtraTimeGrantViewModel.ApprovalPollInterval);
        await WaitUntil(() => client.ApprovalStatusCalls == 1);

        disposedVm.Dispose();
        disposedVm.Dispose();

        Assert.False(disposedVm.Form.IsWaitingForApproval);
        Assert.False(disposedVm.GrantCommand.CanExecute(null));
        time.Advance(TimeSpan.FromSeconds(10));
        await Task.Delay(30);
        Assert.Equal(1, client.ApprovalStatusCalls);

        var clearedVm = new ExtraTimeDialogViewModel(status, notifications, time);
        clearedVm.Form.MinutesText = "45";
        clearedVm.Form.Pin = "4826";
        clearedVm.Form.SetError("Старая ошибка.");
        Assert.True((await clearedVm.RequestApprovalAsync()).Succeeded);
        Assert.True(clearedVm.Form.IsWaitingForApproval);

        clearedVm.ClearInput();

        Assert.False(clearedVm.Form.IsWaitingForApproval);
        Assert.Equal("15", clearedVm.Form.MinutesText);
        Assert.Equal(string.Empty, clearedVm.Form.Pin);
        Assert.False(clearedVm.Form.HasError);
        Assert.True(clearedVm.RequestApprovalCommand.CanExecute(null));
        time.Advance(TimeSpan.FromSeconds(10));
        await Task.Delay(30);
        Assert.Equal(1, client.ApprovalStatusCalls);
        clearedVm.Dispose();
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
