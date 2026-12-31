using TimeGuard.Agent;
using TimeGuard.App.Core.ViewModels;
using TimeGuard.Ipc;
using TimeGuard.Ipc.Contracts;

namespace TimeGuard.App.Tests;

public sealed class ExtraTimeDialogViewModelTests
{
    private static AgentStatusViewModel CreateStatus(
        bool admin = false,
        FakeAgentServiceClient? client = null,
        FakePinPromptService? prompt = null,
        FakeNotificationService? notifications = null)
    {
        client ??= new FakeAgentServiceClient();
        prompt ??= new FakePinPromptService();
        notifications ??= new FakeNotificationService();
        var session = new AgentSessionInfo(
            admin ? 1 : 2,
            admin ? @"TESTPC\TestAdmin" : @"TESTPC\TestChild",
            "S-1",
            admin);
        return new AgentStatusViewModel(
            session,
            client,
            prompt,
            notifications,
            new FakeNavigation(),
            new FakeSettingsAccessService());
    }

    private static void ApplyNormalStatus(AgentStatusViewModel status) =>
        status.ApplyStatus(AppTestData.Summary(remainingMs: 90 * 60_000L));

    [Fact]
    public async Task Child_dialog_validates_minutes_then_pin_and_closes_only_after_success()
    {
        var client = new FakeAgentServiceClient
        {
            GrantHandler = (minutes, pin, _) => Task.FromResult(pin == "4826"
                ? AppTestData.OkStatus(
                    limitMs: (180 + minutes) * 60_000L,
                    remainingMs: minutes * 60_000L,
                    isExhausted: false)
                : IpcResponse.Error(IpcErrorCodes.PinInvalid, "Неверный PIN. Осталось попыток: 4.")),
        };
        var prompt = new FakePinPromptService();
        var notifications = new FakeNotificationService();
        var status = CreateStatus(client: client, prompt: prompt, notifications: notifications);
        ApplyNormalStatus(status);
        var vm = new ExtraTimeDialogViewModel(status, notifications);
        var closeRequests = 0;
        vm.CloseRequested += () => closeRequests++;

        Assert.True(vm.Form.RequiresPin);
        Assert.Equal("15", vm.Form.MinutesText);
        Assert.False(vm.Form.HasError);

        vm.Form.MinutesText = "0";
        var invalidMinutes = await vm.GrantExtraTimeAsync();
        Assert.False(invalidMinutes.Succeeded);
        Assert.Contains("1 до 1440", vm.Form.Error);
        Assert.Equal("0", vm.Form.MinutesText);
        Assert.Empty(client.Requests);
        Assert.Equal(0, closeRequests);

        vm.Form.MinutesText = "30";
        var emptyPin = await vm.GrantExtraTimeAsync();
        Assert.False(emptyPin.Succeeded);
        Assert.Equal("Введите PIN.", vm.Form.Error);
        Assert.Equal("30", vm.Form.MinutesText);
        Assert.Empty(client.Requests);
        Assert.Equal(0, closeRequests);

        vm.Form.Pin = "0000";
        var wrongPin = await vm.GrantExtraTimeAsync();
        Assert.False(wrongPin.Succeeded);
        Assert.Contains("4", vm.Form.Error);
        Assert.True(vm.Form.HasError);
        Assert.Equal("30", vm.Form.MinutesText);
        Assert.Equal("0000", vm.Form.Pin);
        Assert.Equal(0, closeRequests);
        var firstRequest = Assert.IsType<GrantExtraTimeRequest>(Assert.Single(client.Requests));
        Assert.Equal(30, firstRequest.Minutes);
        Assert.Equal("0000", firstRequest.Pin);
        Assert.Empty(prompt.Requests);
        Assert.Empty(notifications.Errors);

        vm.Form.ShowPin = true;
        vm.Form.Pin = "4826";
        var success = await vm.GrantExtraTimeAsync();

        Assert.True(success.Succeeded);
        Assert.False(vm.Form.HasError);
        Assert.Equal(string.Empty, vm.Form.Pin);
        Assert.False(vm.Form.ShowPin);
        Assert.Equal(1, closeRequests);
        Assert.Equal("30 мин", status.RemainingText);
        Assert.Empty(prompt.Requests);
        Assert.Empty(notifications.Errors);
        Assert.Contains("Добавлено 30 минут.", Assert.Single(notifications.Infos).Message);
        var secondRequest = Assert.IsType<GrantExtraTimeRequest>(client.Requests[1]);
        Assert.Equal(30, secondRequest.Minutes);
        Assert.Equal("4826", secondRequest.Pin);
    }

    [Fact]
    public async Task Admin_dialog_accepts_presets_and_custom_minutes_without_pin()
    {
        var client = new FakeAgentServiceClient
        {
            GrantHandler = (minutes, pin, _) =>
            {
                Assert.Null(pin);
                return Task.FromResult(AppTestData.OkStatus(
                    limitMs: (180 + minutes) * 60_000L,
                    remainingMs: minutes * 60_000L,
                    isExhausted: false));
            },
        };
        var prompt = new FakePinPromptService();
        var notifications = new FakeNotificationService();
        var status = CreateStatus(admin: true, client: client, prompt: prompt, notifications: notifications);
        ApplyNormalStatus(status);
        var vm = new ExtraTimeDialogViewModel(status, notifications);
        var closeRequests = 0;
        vm.CloseRequested += () => closeRequests++;

        Assert.False(vm.Form.RequiresPin);
        vm.Form.Preset60Command.Execute(null);
        Assert.Equal("60", vm.Form.MinutesText);
        vm.Form.MinutesText = "45";

        var result = await vm.GrantExtraTimeAsync();

        Assert.True(result.Succeeded);
        Assert.Equal(1, closeRequests);
        Assert.Empty(prompt.Requests);
        Assert.Empty(notifications.Errors);
        var request = Assert.IsType<GrantExtraTimeRequest>(Assert.Single(client.Requests));
        Assert.Equal(45, request.Minutes);
        Assert.Null(request.Pin);
        Assert.Contains("Добавлено 45 минут.", Assert.Single(notifications.Infos).Message);
    }

    [Fact]
    public async Task Locked_pin_keeps_dialog_open_and_values_for_retry()
    {
        var client = new FakeAgentServiceClient
        {
            GrantHandler = (_, _, _) => Task.FromResult(
                IpcResponse.Error(IpcErrorCodes.PinLocked, "Повторите через 120 с.")),
        };
        var notifications = new FakeNotificationService();
        var status = CreateStatus(client: client, notifications: notifications);
        ApplyNormalStatus(status);
        var vm = new ExtraTimeDialogViewModel(status, notifications);
        vm.Form.MinutesText = "45";
        vm.Form.Pin = "4826";
        var closeRequests = 0;
        vm.CloseRequested += () => closeRequests++;

        var result = await vm.GrantExtraTimeAsync();
        vm.ClearInput();

        Assert.False(result.Succeeded);
        Assert.Contains("120", result.ErrorMessage);
        Assert.Equal(0, closeRequests);
        Assert.Empty(notifications.Infos);
        Assert.Empty(notifications.Errors);
        Assert.Equal("15", vm.Form.MinutesText);
        Assert.Equal(string.Empty, vm.Form.Pin);
        Assert.False(vm.Form.HasError);
    }
}
