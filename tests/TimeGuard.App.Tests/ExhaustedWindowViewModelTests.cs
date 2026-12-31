using TimeGuard.Agent;
using TimeGuard.App.Core.Services;
using TimeGuard.App.Core.ViewModels;
using TimeGuard.Ipc;
using TimeGuard.Ipc.Contracts;

namespace TimeGuard.App.Tests;

public sealed class ExhaustedWindowViewModelTests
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

    private static void MarkExhausted(AgentStatusViewModel status) =>
        status.ApplyStatus(AppTestData.Summary(isExhausted: true, remainingMs: 0));

    [Fact]
    public async Task Child_grant_uses_inline_pin_without_modal_prompt_and_retries_in_place()
    {
        var client = new FakeAgentServiceClient
        {
            GrantHandler = (minutes, pin, _) => Task.FromResult(pin == "4826"
                ? AppTestData.OkStatus(
                    limitMs: 195 * 60_000L,
                    remainingMs: 15 * 60_000L,
                    isExhausted: false)
                : IpcResponse.Error(IpcErrorCodes.PinInvalid, "Неверный PIN. Осталось попыток: 4.")),
        };
        var prompt = new FakePinPromptService();
        var notifications = new FakeNotificationService();
        var status = CreateStatus(client: client, prompt: prompt, notifications: notifications);
        MarkExhausted(status);
        var vm = new ExhaustedWindowViewModel(status, notifications);

        Assert.True(vm.Form.RequiresPin);
        Assert.Equal("15", vm.Form.MinutesText);
        Assert.False(vm.Form.HasError);

        var empty = await vm.GrantExtraTimeAsync();
        Assert.False(empty.Succeeded);
        Assert.Equal("Введите PIN.", vm.Form.Error);
        Assert.True(vm.Form.HasError);
        Assert.Empty(client.Requests);

        vm.Form.Pin = "0000";
        var wrong = await vm.GrantExtraTimeAsync();
        Assert.False(wrong.Succeeded);
        Assert.Contains("4", vm.Form.Error);
        Assert.True(vm.Form.HasError);
        Assert.Empty(prompt.Requests);
        Assert.Empty(notifications.Errors);
        var firstRequest = Assert.IsType<GrantExtraTimeRequest>(Assert.Single(client.Requests));
        Assert.Equal(15, firstRequest.Minutes);
        Assert.Equal("0000", firstRequest.Pin);

        vm.Form.ShowPin = true;
        vm.Form.Pin = "4826";
        var success = await vm.GrantExtraTimeAsync();

        Assert.True(success.Succeeded);
        Assert.False(vm.Form.HasError);
        Assert.Equal(string.Empty, vm.Form.Error);
        Assert.Equal(string.Empty, vm.Form.Pin);
        Assert.False(vm.Form.ShowPin);
        Assert.False(status.IsExhausted);
        Assert.Equal("15 мин", status.RemainingText);
        Assert.Empty(prompt.Requests);
        Assert.Empty(notifications.Errors);
        Assert.Contains("Добавлено 15 минут", Assert.Single(notifications.Infos).Message);
        var secondRequest = Assert.IsType<GrantExtraTimeRequest>(client.Requests[1]);
        Assert.Equal(15, secondRequest.Minutes);
        Assert.Equal("4826", secondRequest.Pin);
    }

    [Fact]
    public async Task Admin_grant_does_not_require_pin_or_prompt()
    {
        var client = new FakeAgentServiceClient
        {
            GrantHandler = (_, pin, _) =>
            {
                Assert.Null(pin);
                return Task.FromResult(AppTestData.OkStatus(
                    limitMs: 195 * 60_000L,
                    remainingMs: 15 * 60_000L,
                    isExhausted: false));
            },
        };
        var prompt = new FakePinPromptService();
        var notifications = new FakeNotificationService();
        var status = CreateStatus(admin: true, client: client, prompt: prompt, notifications: notifications);
        MarkExhausted(status);
        var vm = new ExhaustedWindowViewModel(status, notifications);

        Assert.False(vm.Form.RequiresPin);
        var result = await vm.GrantExtraTimeAsync();

        Assert.True(result.Succeeded);
        Assert.Empty(prompt.Requests);
        Assert.False(status.IsExhausted);
        var request = Assert.IsType<GrantExtraTimeRequest>(Assert.Single(client.Requests));
        Assert.Equal(15, request.Minutes);
        Assert.Null(request.Pin);
        Assert.Single(notifications.Infos);
        Assert.Empty(notifications.Errors);
    }

    [Fact]
    public void Minutes_form_controls_step_presets_and_clamp_to_bounds()
    {
        var status = CreateStatus();
        var vm = new ExhaustedWindowViewModel(status, new FakeNotificationService());
        var form = vm.Form;

        Assert.Equal("15", form.MinutesText);

        form.IncreaseMinutesCommand.Execute(null);
        Assert.Equal("20", form.MinutesText);
        form.DecreaseMinutesCommand.Execute(null);
        Assert.Equal("15", form.MinutesText);

        form.Preset30Command.Execute(null);
        Assert.Equal("30", form.MinutesText);
        form.Preset60Command.Execute(null);
        Assert.Equal("60", form.MinutesText);
        form.Preset15Command.Execute(null);
        Assert.Equal("15", form.MinutesText);

        form.MinutesText = "1438";
        form.IncreaseMinutesCommand.Execute(null);
        Assert.Equal("1440", form.MinutesText);
        form.IncreaseMinutesCommand.Execute(null);
        Assert.Equal("1440", form.MinutesText);

        form.MinutesText = "3";
        form.DecreaseMinutesCommand.Execute(null);
        Assert.Equal("1", form.MinutesText);
        form.DecreaseMinutesCommand.Execute(null);
        Assert.Equal("1", form.MinutesText);

        form.MinutesText = "1a5";
        Assert.Equal("15", form.MinutesText);
        form.SetMinutes(0);
        Assert.Equal("1", form.MinutesText);
        form.SetMinutes(9999);
        Assert.Equal("1440", form.MinutesText);
    }

    [Fact]
    public async Task Child_custom_minutes_keep_values_on_validation_errors_and_grant()
    {
        var client = new FakeAgentServiceClient
        {
            GrantHandler = (minutes, pin, _) =>
                Task.FromResult(AppTestData.OkStatus(
                    limitMs: (180 + minutes) * 60_000L,
                    remainingMs: minutes * 60_000L,
                    isExhausted: false)),
        };
        var notifications = new FakeNotificationService();
        var status = CreateStatus(client: client, notifications: notifications);
        MarkExhausted(status);
        var vm = new ExhaustedWindowViewModel(status, notifications);

        vm.Form.MinutesText = "0";
        var invalidMinutes = await vm.GrantExtraTimeAsync();
        Assert.False(invalidMinutes.Succeeded);
        Assert.Contains("1 до 1440", vm.Form.Error);
        Assert.Equal("0", vm.Form.MinutesText);
        Assert.Empty(client.Requests);

        vm.Form.MinutesText = "30";
        var emptyPin = await vm.GrantExtraTimeAsync();
        Assert.False(emptyPin.Succeeded);
        Assert.Equal("Введите PIN.", vm.Form.Error);
        Assert.Equal("30", vm.Form.MinutesText);
        Assert.Empty(client.Requests);

        vm.Form.Pin = "12";
        var shortPin = await vm.GrantExtraTimeAsync();
        Assert.False(shortPin.Succeeded);
        Assert.Contains("4–8", vm.Form.Error);
        Assert.Equal("30", vm.Form.MinutesText);
        Assert.Equal("12", vm.Form.Pin);
        Assert.Empty(client.Requests);

        vm.Form.Pin = "4826";
        var success = await vm.GrantExtraTimeAsync();

        Assert.True(success.Succeeded);
        Assert.Equal("30", vm.Form.MinutesText);
        Assert.Equal("30 мин", status.RemainingText);
        var request = Assert.IsType<GrantExtraTimeRequest>(Assert.Single(client.Requests));
        Assert.Equal(30, request.Minutes);
        Assert.Equal("4826", request.Pin);
        Assert.Contains("Добавлено 30 минут.", Assert.Single(notifications.Infos).Message);
    }

    [Fact]
    public async Task Admin_can_grant_custom_minutes_without_pin()
    {
        var client = new FakeAgentServiceClient
        {
            GrantHandler = (_, pin, _) =>
            {
                Assert.Null(pin);
                return Task.FromResult(AppTestData.OkStatus(
                    limitMs: 300 * 60_000L,
                    remainingMs: 120 * 60_000L,
                    isExhausted: false));
            },
        };
        var notifications = new FakeNotificationService();
        var status = CreateStatus(admin: true, client: client, notifications: notifications);
        MarkExhausted(status);
        var vm = new ExhaustedWindowViewModel(status, notifications);
        vm.Form.MinutesText = "120";

        var result = await vm.GrantExtraTimeAsync();

        Assert.True(result.Succeeded);
        var request = Assert.IsType<GrantExtraTimeRequest>(Assert.Single(client.Requests));
        Assert.Equal(120, request.Minutes);
        Assert.Null(request.Pin);
        Assert.Contains("Добавлено 120 минут.", Assert.Single(notifications.Infos).Message);
    }

    [Theory]
    [InlineData(1, "Добавлено 1 минуту.")]
    [InlineData(2, "Добавлено 2 минуты.")]
    [InlineData(5, "Добавлено 5 минут.")]
    [InlineData(11, "Добавлено 11 минут.")]
    [InlineData(21, "Добавлено 21 минуту.")]
    public async Task Notification_uses_correct_minutes_declension(int minutes, string expected)
    {
        var client = new FakeAgentServiceClient
        {
            GrantHandler = (_, _, _) => Task.FromResult(AppTestData.OkStatus(
                limitMs: (180 + minutes) * 60_000L,
                remainingMs: minutes * 60_000L,
                isExhausted: false)),
        };
        var notifications = new FakeNotificationService();
        var status = CreateStatus(admin: true, client: client, notifications: notifications);
        MarkExhausted(status);
        var vm = new ExhaustedWindowViewModel(status, notifications);
        vm.Form.MinutesText = minutes.ToString();

        var result = await vm.GrantExtraTimeAsync();

        Assert.True(result.Succeeded);
        Assert.Equal(expected, Assert.Single(notifications.Infos).Message);
    }

    [Fact]
    public async Task Locked_pin_error_stays_inline_and_keeps_selected_minutes()
    {
        var client = new FakeAgentServiceClient
        {
            GrantHandler = (_, _, _) => Task.FromResult(
                IpcResponse.Error(IpcErrorCodes.PinLocked, "Повторите через 120 с.")),
        };
        var prompt = new FakePinPromptService();
        var notifications = new FakeNotificationService();
        var status = CreateStatus(client: client, prompt: prompt, notifications: notifications);
        MarkExhausted(status);
        var vm = new ExhaustedWindowViewModel(status, notifications);
        vm.Form.MinutesText = "45";
        vm.Form.Pin = "4826";

        var result = await vm.GrantExtraTimeAsync();

        Assert.False(result.Succeeded);
        Assert.Contains("120", vm.Form.Error);
        Assert.True(vm.Form.HasError);
        Assert.Equal("45", vm.Form.MinutesText);
        Assert.Equal("4826", vm.Form.Pin);
        Assert.True(status.IsExhausted);
        Assert.Empty(prompt.Requests);
        Assert.Empty(notifications.Errors);
        Assert.Empty(notifications.Infos);
    }

    [Fact]
    public async Task Pin_validation_and_clear_input_are_local()
    {
        var client = new FakeAgentServiceClient();
        var notifications = new FakeNotificationService();
        var status = CreateStatus(client: client, notifications: notifications);
        MarkExhausted(status);
        var vm = new ExhaustedWindowViewModel(status, notifications);

        vm.Form.Pin = "12ab3456789";
        Assert.Equal("12345678", vm.Form.Pin);

        var tooShort = await status.GrantExtraTimeWithPinAsync("12");
        Assert.False(tooShort.Succeeded);
        Assert.Contains("4–8", tooShort.ErrorMessage);
        var invalidMinutes = await status.GrantExtraTimeWithPinAsync("4826", 0);
        Assert.False(invalidMinutes.Succeeded);
        Assert.Contains("1440", invalidMinutes.ErrorMessage);
        Assert.Empty(client.Requests);

        vm.Form.MinutesText = "45";
        vm.Form.ShowPin = true;
        vm.Form.Pin = "0000";
        await vm.GrantExtraTimeAsync();
        vm.ClearInput();
        Assert.Equal("15", vm.Form.MinutesText);
        Assert.Equal(string.Empty, vm.Form.Pin);
        Assert.False(vm.Form.ShowPin);
        Assert.False(vm.Form.HasError);
    }
}
