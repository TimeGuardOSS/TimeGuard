using TimeGuard.Agent;
using TimeGuard.App.Core.Services;
using TimeGuard.App.Core.ViewModels;
using TimeGuard.Ipc.Contracts;

namespace TimeGuard.App.Tests;

public sealed class ShellServicesTests
{
    private static AgentSessionInfo Session(bool admin = false) =>
        new(admin ? 1 : 2, admin ? @"TESTPC\TestAdmin" : @"TESTPC\TestChild", "S-1", admin);

    [Fact]
    public async Task Tray_settings_opens_main_window_section_without_modal_pin_prompt()
    {
        var client = new FakeAgentServiceClient();
        var notifications = new FakeNotificationService();
        var navigation = new FakeNavigation();
        var access = new SettingsAccessService(notifications, navigation);

        await access.OpenSettingsAsync(SettingsTab.Applications);

        Assert.Equal([SettingsTab.Applications], navigation.OpenedSettings);
        Assert.Empty(client.Requests);
        Assert.Empty(notifications.Errors);
    }

    [Fact]
    public async Task Tray_settings_for_child_does_not_call_verify_pin_before_window()
    {
        var client = new FakeAgentServiceClient();
        var notifications = new FakeNotificationService();
        var navigation = new FakeNavigation();
        var access = new SettingsAccessService(notifications, navigation);

        await access.OpenSettingsAsync(SettingsTab.Limits);

        Assert.Equal([SettingsTab.Limits], navigation.OpenedSettings);
        Assert.Empty(client.Requests);
        Assert.DoesNotContain(
            client.Requests,
            request => request is VerifyPinRequest);
        Assert.Empty(notifications.Errors);
    }

    [Fact]
    public async Task Tray_statistics_opens_same_window_with_statistics_section()
    {
        var notifications = new FakeNotificationService();
        var navigation = new FakeNavigation();
        var access = new SettingsAccessService(notifications, navigation);

        await access.OpenSettingsAsync(SettingsTab.Statistics);

        Assert.Equal([SettingsTab.Statistics], navigation.OpenedSettings);
        Assert.Empty(notifications.Errors);
    }

    [Fact]
    public async Task Navigation_exception_is_reported_without_throwing()
    {
        var navigation = new FakeNavigation
        {
            OpenSettingsHandler = _ => Task.FromException(new InvalidOperationException("Окно не открылось.")),
        };
        var notifications = new FakeNotificationService();
        var access = new SettingsAccessService(notifications, navigation);

        await access.OpenSettingsAsync(SettingsTab.Limits);

        Assert.Contains("Окно не открылось.", Assert.Single(notifications.Errors).Message);
    }

    [Fact]
    public async Task Cancelled_open_is_silent()
    {
        var navigation = new FakeNavigation();
        var notifications = new FakeNotificationService();
        var access = new SettingsAccessService(notifications, navigation);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await access.OpenSettingsAsync(SettingsTab.Limits, cts.Token);

        Assert.Empty(navigation.OpenedSettings);
        Assert.Empty(notifications.Errors);
    }

    [Fact]
    public async Task Agent_loop_host_posts_ticks_to_ui_dispatcher()
    {
        var client = new FakeAgentServiceClient();
        var foreground = new TestForegroundSource();
        var screenLock = new TestScreenLockSource();
        using var cts = new CancellationTokenSource();
        var dispatcher = new ImmediateUiDispatcher();
        var session = Session();
        var status = new AgentStatusViewModel(
            session,
            client,
            new FakePinPromptService(),
            new FakeNotificationService(),
            new FakeNavigation(),
            new FakeSettingsAccessService());
        dispatcher.OnPost = () => cts.Cancel();
        var loop = new AgentLoop(client, foreground, screenLock, new AgentOptions
        {
            TelemetryInterval = TimeSpan.FromSeconds(1),
            StatusPollInterval = TimeSpan.FromSeconds(1),
        });
        var host = new AgentLoopHost(loop, status, dispatcher);

        await host.RunAsync(cts.Token);

        Assert.Equal(1, dispatcher.Posts);
        Assert.Equal(1, client.SummaryStatusCalls);
        Assert.Single(client.TelemetryRequests);
        Assert.True(status.HasStatus);
        Assert.True(status.IsServiceAvailable);
    }

    [Fact]
    public async Task Agent_loop_host_ignores_pre_cancelled_token()
    {
        var client = new FakeAgentServiceClient();
        var dispatcher = new ImmediateUiDispatcher();
        var status = new AgentStatusViewModel(
            Session(),
            client,
            new FakePinPromptService(),
            new FakeNotificationService(),
            new FakeNavigation(),
            new FakeSettingsAccessService());
        var loop = new AgentLoop(client, new TestForegroundSource(), new TestScreenLockSource());
        var host = new AgentLoopHost(loop, status, dispatcher);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await host.RunAsync(cts.Token);

        Assert.Equal(0, dispatcher.Posts);
        Assert.Equal(0, client.SummaryStatusCalls);
    }

    private sealed class TestForegroundSource : IForegroundApplicationSource
    {
        public ForegroundApplication? GetForegroundApplication() =>
            new(@"C:\Games\game.exe", new string('a', 64));
    }

    private sealed class TestScreenLockSource : IScreenLockSource
    {
        public bool IsScreenLocked() => false;
    }

    private sealed class ImmediateUiDispatcher : IUiDispatcher
    {
        public int Posts { get; private set; }

        public Action? OnPost { get; set; }

        public void Post(Action action)
        {
            Posts++;
            action();
            OnPost?.Invoke();
        }
    }
}
