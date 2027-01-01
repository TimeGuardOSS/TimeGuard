using TimeGuard.Agent;
using TimeGuard.App.Core.Services;
using TimeGuard.App.Core.ViewModels;
using TimeGuard.Core;
using TimeGuard.Ipc;
using TimeGuard.Ipc.Contracts;

namespace TimeGuard.App.Tests;

public sealed class MainWindowViewModelTests
{
    private static AgentSessionInfo Session(bool admin = false) =>
        new(admin ? 1 : 2, admin ? @"TESTPC\TestAdmin" : @"TESTPC\TestChild", "S-1", admin);

    private static AgentStatusViewModel CreateStatus(
        AgentSessionInfo session,
        FakeAgentServiceClient client) =>
        new(
            session,
            client,
            new FakePinPromptService(),
            new FakeNotificationService(),
            new FakeNavigation(),
            new FakeSettingsAccessService());

    private static MainWindowViewModel Create(
        AgentSessionInfo session,
        FakeAgentServiceClient? client = null,
        IConfirmationService? confirmations = null)
    {
        client ??= new FakeAgentServiceClient();
        return new MainWindowViewModel(
            session,
            client,
            CreateStatus(session, client),
            new SettingsSectionsViewModel(
                session,
                client,
                new FakeFilePickerService(),
                new FakeApplicationIconProvider()),
            confirmations);
    }

    private static FakeAgentServiceClient CreateSettingsClient() =>
        new()
        {
            ApplicationsHandler = _ => Task.FromResult(AppTestData.OkApplications(
                AppTestData.App(@"C:\Games\game.exe", AppStatus.Normal, isRunning: true))),
            StatisticsHandler = (_, _) => Task.FromResult(AppTestData.OkStatistics()),
        };

    [Fact]
    public void Default_section_is_overview_with_all_navigation_items()
    {
        var vm = Create(Session());

        Assert.Equal(MainWindowSection.Overview, vm.SelectedSection);
        Assert.Equal(MainWindowSection.Overview, vm.SelectedSectionItem.Section);
        Assert.False(vm.IsAdministrator);
        Assert.False(vm.IsUnlocked);
        Assert.False(vm.RequiresPinUnlock);
        Assert.Null(vm.VerifiedPin);
        Assert.Equal("Ребёнок", vm.RoleText);
        Assert.Equal(@"TESTPC\TestChild · сеанс 2", vm.SessionTitle);
        Assert.Equal(
            ["Обзор", "Лимиты", "Приложения", "Статистика", "Telegram", "PIN"],
            vm.Sections.Select(item => item.Title));
        Assert.Equal(
            ["Обзор", "Лимиты", "Приложения", "Статистика", "Telegram", "PIN"],
            vm.Sections.Select(item => item.ToString()));
        Assert.Equal(
            [false, true, true, true, true, true],
            vm.Sections.Select(item => item.IsProtected));
    }

    [Fact]
    public async Task Updates_section_is_visible_and_loaded_only_for_administrator()
    {
        var adminClient = new FakeAgentServiceClient();
        using var admin = Create(Session(admin: true), adminClient);

        var adminSection = Assert.Single(
            admin.Sections,
            item => item.Section == MainWindowSection.Updates);
        Assert.Equal("Updates", adminSection.Title);
        Assert.False(adminSection.IsProtected);
        Assert.Equal(7, admin.Sections.Count);
        admin.SelectSettingsTab(SettingsTab.Updates);
        Assert.Equal(MainWindowSection.Updates, admin.SelectedSection);
        Assert.True(admin.Settings.Updates.CanManageUpdates);
        Assert.True(await admin.InitializeAsync());
        Assert.Equal(1, adminClient.UpdateStatusCalls);
        Assert.Contains(adminClient.Requests, request => request is UpdateStatusRequest);
        Assert.True(admin.Settings.Updates.CheckForUpdatesCommand.CanExecute(null));

        var childClient = new FakeAgentServiceClient();
        using var child = Create(Session(), childClient);

        Assert.DoesNotContain(
            child.Sections,
            item => item.Section == MainWindowSection.Updates);
        Assert.Equal(6, child.Sections.Count);
        child.SelectedSection = MainWindowSection.Updates;
        Assert.Equal(MainWindowSection.Overview, child.SelectedSection);
        child.SelectSettingsTab(SettingsTab.Updates);
        Assert.Equal(MainWindowSection.Overview, child.SelectedSection);
        Assert.False(child.Settings.Updates.CanManageUpdates);
        Assert.False(child.Settings.Updates.CheckForUpdatesCommand.CanExecute(null));
        Assert.False(child.Settings.Updates.DownloadAndInstallCommand.CanExecute(null));
        Assert.False(await child.InitializeAsync());
        Assert.DoesNotContain(
            childClient.Requests,
            request => request is UpdateStatusRequest
                or CheckForUpdatesRequest
                or SetUpdateAutoCheckRequest);
    }

    [Fact]
    public async Task Selecting_protected_section_requires_pin_for_child_only()
    {
        var client = CreateSettingsClient();
        var child = Create(Session(), client);
        child.SelectedSection = MainWindowSection.Limits;

        Assert.Equal(MainWindowSection.Limits, child.SelectedSectionItem.Section);
        Assert.True(child.RequiresPinUnlock);
        Assert.False(child.IsUnlocked);
        Assert.Empty(client.Requests);

        child.SelectedSection = MainWindowSection.Overview;
        Assert.False(child.RequiresPinUnlock);

        var admin = Create(Session(admin: true), client);
        Assert.True(admin.IsAdministrator);
        Assert.True(admin.IsUnlocked);
        Assert.Equal("Родитель-администратор", admin.RoleText);

        admin.SelectedSection = MainWindowSection.Statistics;
        await admin.InitializeAsync();

        Assert.False(admin.RequiresPinUnlock);
        Assert.Equal(MainWindowSection.Statistics, admin.SelectedSectionItem.Section);
        Assert.True(admin.Settings.IsLoaded);
        Assert.DoesNotContain(client.Requests, request => request is VerifyPinRequest);
    }

    [Fact]
    public void Select_settings_tab_maps_tray_requests_to_sections()
    {
        var vm = Create(Session());
        var changed = new List<string?>();
        vm.PropertyChanged += (_, args) => changed.Add(args.PropertyName);

        vm.SelectSettingsTab(SettingsTab.Limits);
        Assert.Equal(MainWindowSection.Limits, vm.SelectedSection);

        vm.SelectSettingsTab(SettingsTab.Applications);
        Assert.Equal(MainWindowSection.Applications, vm.SelectedSection);

        vm.SelectSettingsTab(SettingsTab.Statistics);
        Assert.Equal(MainWindowSection.Statistics, vm.SelectedSection);

        vm.SelectSettingsTab(SettingsTab.Telegram);
        Assert.Equal(MainWindowSection.Telegram, vm.SelectedSection);

        vm.SelectSettingsTab(SettingsTab.Pin);
        Assert.Equal(MainWindowSection.Pin, vm.SelectedSection);

        Assert.Contains(nameof(MainWindowViewModel.SelectedSection), changed);
        Assert.Contains(nameof(MainWindowViewModel.SelectedSectionItem), changed);
        Assert.Contains(nameof(MainWindowViewModel.RequiresPinUnlock), changed);
        Assert.True(vm.RequiresPinUnlock);
    }

    [Fact]
    public async Task Valid_pin_unlocks_all_protected_sections_and_loads_sections_with_pin()
    {
        var client = CreateSettingsClient();
        client.VerifyHandler = (pin, _) => Task.FromResult(pin == "4826"
            ? IpcResponse.Accepted()
            : IpcResponse.Error(IpcErrorCodes.PinInvalid, "Неверный PIN."));
        var vm = Create(Session(), client);
        vm.SelectedSection = MainWindowSection.Limits;
        var changed = new List<string?>();
        vm.PropertyChanged += (_, args) => changed.Add(args.PropertyName);

        var unlocked = await vm.UnlockAsync("4826");

        Assert.True(unlocked);
        Assert.True(vm.IsUnlocked);
        Assert.False(vm.RequiresPinUnlock);
        Assert.Equal("4826", vm.VerifiedPin);
        Assert.Equal(string.Empty, vm.UnlockError);
        Assert.True(vm.Settings.IsLoaded);
        Assert.Contains(nameof(MainWindowViewModel.IsUnlocked), changed);
        Assert.Contains(nameof(MainWindowViewModel.RequiresPinUnlock), changed);
        Assert.Contains(nameof(MainWindowViewModel.VerifiedPin), changed);
        Assert.Contains(nameof(MainWindowViewModel.IsUnlocking), changed);
        var request = Assert.IsType<VerifyPinRequest>(
            Assert.Single(client.Requests.OfType<VerifyPinRequest>()));
        Assert.Equal("4826", request.Pin);

        // Подтверждённый PIN передаётся в защищённые команды секции.
        vm.Settings.Limits.Days[0].HoursText = "2";
        vm.Settings.Limits.Days[0].MinutesText = "30";
        Assert.True(await vm.Settings.Limits.SaveAsync());
        var limit = Assert.IsType<SetLimitRequest>(
            client.Requests.OfType<SetLimitRequest>().Single());
        Assert.Equal("4826", limit.Pin);

        vm.SelectedSection = MainWindowSection.Telegram;
        Assert.False(vm.RequiresPinUnlock);
        Assert.Equal(MainWindowSection.Telegram, vm.SelectedSectionItem.Section);

        vm.SelectedSection = MainWindowSection.Pin;
        Assert.False(vm.RequiresPinUnlock);

        Assert.True(await vm.UnlockAsync(null));
        Assert.Single(client.Requests.OfType<VerifyPinRequest>());
    }

    [Fact]
    public async Task Admin_is_already_unlocked_and_initialize_does_not_verify_pin()
    {
        var client = CreateSettingsClient();
        var vm = Create(Session(admin: true), client);

        Assert.True(await vm.InitializeAsync());

        Assert.True(vm.IsUnlocked);
        Assert.False(vm.RequiresPinUnlock);
        Assert.Null(vm.VerifiedPin);
        Assert.True(vm.Settings.IsLoaded);
        Assert.Empty(client.Requests.OfType<VerifyPinRequest>());
        Assert.Equal(1, client.StatusCalls);

        Assert.True(await vm.InitializeAsync());
        Assert.Equal(1, client.StatusCalls);

        vm.SelectedSection = MainWindowSection.Pin;
        Assert.False(vm.RequiresPinUnlock);
        Assert.Empty(client.Requests.OfType<VerifyPinRequest>());
    }

    [Fact]
    public async Task Empty_pin_is_rejected_locally_without_service_call()
    {
        var client = new FakeAgentServiceClient();
        var vm = Create(Session(), client);
        vm.SelectedSection = MainWindowSection.Applications;

        Assert.False(await vm.UnlockAsync("   "));

        Assert.Equal("Введите PIN.", vm.UnlockError);
        Assert.False(vm.IsUnlocked);
        Assert.True(vm.RequiresPinUnlock);
        Assert.Null(vm.VerifiedPin);
        Assert.Empty(client.Requests);
    }

    [Theory]
    [InlineData("12")]
    [InlineData("12a4")]
    [InlineData("123456789")]
    public async Task Invalid_pin_format_is_rejected_locally_without_service_call(string pin)
    {
        var client = new FakeAgentServiceClient();
        var vm = Create(Session(), client);
        vm.SelectedSection = MainWindowSection.Limits;

        Assert.False(await vm.UnlockAsync(pin));

        Assert.Equal("PIN должен содержать 4–8 цифр.", vm.UnlockError);
        Assert.False(vm.IsUnlocked);
        Assert.Empty(client.Requests);
    }

    [Theory]
    [InlineData(IpcErrorCodes.PinInvalid, "Неверный PIN. Осталось попыток: 4.")]
    [InlineData(IpcErrorCodes.PinLocked, "Повторите ввод через 120 с.")]
    public async Task Invalid_or_locked_pin_shows_service_error_and_stays_locked(
        string errorCode,
        string errorMessage)
    {
        var client = new FakeAgentServiceClient
        {
            VerifyHandler = (_, _) => Task.FromResult(IpcResponse.Error(errorCode, errorMessage)),
        };
        var vm = Create(Session(), client);
        vm.SelectedSection = MainWindowSection.Pin;

        Assert.False(await vm.UnlockAsync("0000"));

        Assert.Equal(errorMessage, vm.UnlockError);
        Assert.False(vm.IsUnlocked);
        Assert.True(vm.RequiresPinUnlock);
        Assert.Null(vm.VerifiedPin);
        Assert.False(vm.Settings.IsLoaded);
        var request = Assert.IsType<VerifyPinRequest>(Assert.Single(client.Requests));
        Assert.Equal("0000", request.Pin);
    }

    [Fact]
    public async Task Invalid_pin_error_is_cleared_after_successful_retry()
    {
        var client = CreateSettingsClient();
        client.VerifyHandler = (pin, _) => Task.FromResult(pin == "4826"
            ? IpcResponse.Accepted()
            : IpcResponse.Error(IpcErrorCodes.PinInvalid, "Неверный PIN."));
        var vm = Create(Session(), client);
        vm.SelectedSection = MainWindowSection.Limits;

        Assert.False(await vm.UnlockAsync("0000"));
        Assert.Equal("Неверный PIN.", vm.UnlockError);

        Assert.True(await vm.UnlockAsync("4826"));
        Assert.Equal(string.Empty, vm.UnlockError);
        Assert.Equal(2, client.Requests.OfType<VerifyPinRequest>().Count());
    }

    [Fact]
    public async Task Transport_failure_shows_error_and_stays_locked()
    {
        var client = new FakeAgentServiceClient
        {
            VerifyHandler = (_, _) => Task.FromException<IpcResponse>(
                new InvalidOperationException("Канал недоступен.")),
        };
        var vm = Create(Session(), client);
        vm.SelectedSection = MainWindowSection.Limits;

        Assert.False(await vm.UnlockAsync("4826"));

        Assert.Contains("Канал недоступен.", vm.UnlockError);
        Assert.False(vm.IsUnlocked);
        Assert.True(vm.RequiresPinUnlock);
        Assert.False(vm.Settings.IsLoaded);
    }

    [Fact]
    public async Task Changing_section_clears_previous_unlock_error()
    {
        var client = new FakeAgentServiceClient
        {
            VerifyHandler = (_, _) => Task.FromResult(
                IpcResponse.Error(IpcErrorCodes.PinInvalid, "Неверный PIN.")),
        };
        var vm = Create(Session(), client);
        vm.SelectedSection = MainWindowSection.Limits;
        Assert.False(await vm.UnlockAsync("0000"));
        Assert.Equal("Неверный PIN.", vm.UnlockError);
        vm.UnlockPin = "1234";

        vm.SelectedSection = MainWindowSection.Applications;

        Assert.Equal(string.Empty, vm.UnlockError);
        Assert.Equal(string.Empty, vm.UnlockPin);
        Assert.True(vm.RequiresPinUnlock);
    }

    [Fact]
    public void Unlock_command_uses_input_pin_and_clears_it_after_success()
    {
        var client = CreateSettingsClient();
        client.VerifyHandler = (pin, _) => Task.FromResult(pin == "4826"
            ? IpcResponse.Accepted()
            : IpcResponse.Error(IpcErrorCodes.PinInvalid, "Неверный PIN."));
        var vm = Create(Session(), client);
        vm.SelectedSection = MainWindowSection.Limits;

        vm.UnlockPin = "   ";
        vm.UnlockCommand.Execute(null);
        Assert.Equal("Введите PIN.", vm.UnlockError);
        Assert.Empty(client.Requests.OfType<VerifyPinRequest>());

        vm.UnlockPin = "0000";
        vm.UnlockCommand.Execute(null);
        Assert.False(vm.IsUnlocked);
        Assert.Equal("Неверный PIN.", vm.UnlockError);
        Assert.Equal("0000", vm.UnlockPin);

        vm.UnlockPin = "4826";
        vm.UnlockCommand.Execute(null);
        Assert.True(vm.IsUnlocked);
        Assert.False(vm.RequiresPinUnlock);
        Assert.Equal("4826", vm.VerifiedPin);
        Assert.Equal(string.Empty, vm.UnlockError);
        Assert.Equal(string.Empty, vm.UnlockPin);
        Assert.Equal(2, client.Requests.OfType<VerifyPinRequest>().Count());
    }

    [Fact]
    public async Task New_window_view_model_starts_locked_without_shared_pin()
    {
        var client = CreateSettingsClient();
        client.VerifyHandler = (_, _) => Task.FromResult(IpcResponse.Accepted());
        var session = Session();
        var status = CreateStatus(session, client);
        var first = new MainWindowViewModel(
            session,
            client,
            status,
            new SettingsSectionsViewModel(
                session,
                client,
                new FakeFilePickerService(),
                new FakeApplicationIconProvider()));
        first.SelectedSection = MainWindowSection.Limits;
        Assert.True(await first.UnlockAsync("4826"));

        var second = new MainWindowViewModel(
            session,
            client,
            status,
            new SettingsSectionsViewModel(
                session,
                client,
                new FakeFilePickerService(),
                new FakeApplicationIconProvider()));
        second.SelectedSection = MainWindowSection.Limits;

        Assert.True(first.IsUnlocked);
        Assert.False(second.IsUnlocked);
        Assert.True(second.RequiresPinUnlock);
        Assert.Null(second.VerifiedPin);
        Assert.Single(client.Requests.OfType<VerifyPinRequest>());
    }

    [Fact]
    public async Task Lock_resets_unlock_and_requires_pin_again()
    {
        var client = CreateSettingsClient();
        client.VerifyHandler = (_, _) => Task.FromResult(IpcResponse.Accepted());
        var vm = Create(Session(), client);
        vm.SelectedSection = MainWindowSection.Statistics;
        Assert.True(await vm.UnlockAsync("4826"));

        vm.Lock();

        Assert.False(vm.IsUnlocked);
        Assert.True(vm.RequiresPinUnlock);
        Assert.Null(vm.VerifiedPin);
        Assert.Equal(string.Empty, vm.UnlockError);
        Assert.True(await vm.UnlockAsync("1111"));
        Assert.Equal(2, client.Requests.OfType<VerifyPinRequest>().Count());
    }

    [Fact]
    public async Task Leaving_limits_with_unsaved_changes_asks_confirmation()
    {
        var client = CreateSettingsClient();
        var confirmations = new FakeConfirmationService();
        var vm = Create(Session(admin: true), client, confirmations);
        await vm.InitializeAsync();
        vm.SelectedSection = MainWindowSection.Limits;
        vm.Settings.Limits.Days[0].HoursText = "2";
        vm.Settings.Limits.Days[0].MinutesText = "0";

        confirmations.Result = false;
        vm.SelectedSection = MainWindowSection.Applications;

        Assert.Equal(MainWindowSection.Limits, vm.SelectedSection);
        Assert.Single(confirmations.Requests);
        Assert.Contains("несохранённые", confirmations.Requests[0].Message);

        confirmations.Result = true;
        vm.SelectedSection = MainWindowSection.Applications;

        Assert.Equal(MainWindowSection.Applications, vm.SelectedSection);
        Assert.Equal(2, confirmations.Requests.Count);
    }

    [Fact]
    public async Task Leaving_limits_with_saved_values_does_not_ask_confirmation()
    {
        var client = CreateSettingsClient();
        var confirmations = new FakeConfirmationService();
        var vm = Create(Session(admin: true), client, confirmations);
        await vm.InitializeAsync();
        vm.SelectedSection = MainWindowSection.Limits;

        vm.SelectedSection = MainWindowSection.Overview;

        Assert.Equal(MainWindowSection.Overview, vm.SelectedSection);
        Assert.Empty(confirmations.Requests);
    }

    [Fact]
    public async Task Prepared_shutdown_does_not_ask_about_unsaved_limits()
    {
        var client = CreateSettingsClient();
        var confirmations = new FakeConfirmationService { Result = false };
        var vm = Create(Session(admin: true), client, confirmations);
        await vm.InitializeAsync();
        vm.SelectedSection = MainWindowSection.Limits;
        vm.Settings.Limits.Days[0].HoursText = "2";
        vm.Settings.Limits.Days[0].MinutesText = "0";

        vm.PrepareForShutdown();

        Assert.True(vm.ConfirmDiscardLimitsChanges("Close without saving?"));
        Assert.Empty(confirmations.Requests);
    }

    [Fact]
    public void Status_is_exposed_for_header_and_overview_and_updates_in_place()
    {
        var session = Session();
        var client = new FakeAgentServiceClient();
        var status = CreateStatus(session, client);
        var vm = new MainWindowViewModel(
            session,
            client,
            status,
            new SettingsSectionsViewModel(
                session,
                client,
                new FakeFilePickerService(),
                new FakeApplicationIconProvider()));
        var changed = new List<string?>();
        vm.Status.PropertyChanged += (_, args) => changed.Add(args.PropertyName);

        vm.Status.ApplyStatus(AppTestData.Summary(
            limitMs: 180 * 60_000L,
            bonusMs: 15 * 60_000L,
            remainingMs: 90 * 60_000L));

        Assert.Same(status, vm.Status);
        Assert.True(vm.Status.HasStatus);
        Assert.True(vm.Status.IsServiceAvailable);
        Assert.Equal("1 ч 30 мин", vm.Status.RemainingText);
        Assert.Equal("3 ч 00 мин", vm.Status.LimitText);
        Assert.Equal("1 ч 45 мин", vm.Status.SpentText);
        Assert.Equal("+15 мин", vm.Status.BonusDisplayText);
        Assert.Equal(50, vm.Status.RemainingPercent, 3);
        Assert.Contains("26.12.2026", vm.Status.LogicalDayText);
        Assert.Contains(nameof(AgentStatusViewModel.RemainingText), changed);
        Assert.Contains(nameof(AgentStatusViewModel.RemainingPercent), changed);
        Assert.Contains(nameof(AgentStatusViewModel.BonusDisplayText), changed);
        Assert.Contains(nameof(AgentStatusViewModel.LogicalDayText), changed);
    }

    [Fact]
    public void Navigate_to_limits_command_selects_limits_and_requires_pin_for_child()
    {
        var client = new FakeAgentServiceClient();
        var vm = Create(Session(), client);

        vm.NavigateToLimitsCommand.Execute(null);

        Assert.Equal(MainWindowSection.Limits, vm.SelectedSection);
        Assert.True(vm.RequiresPinUnlock);
        Assert.Empty(client.Requests);
    }
}
