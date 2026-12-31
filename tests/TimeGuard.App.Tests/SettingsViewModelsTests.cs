using TimeGuard.Agent;
using TimeGuard.App.Core.Services;
using TimeGuard.App.Core.ViewModels;
using TimeGuard.Ipc;
using TimeGuard.Ipc.Contracts;
using AppStatus = TimeGuard.Core.AppStatus;
using ChildInheritanceMode = TimeGuard.Core.ChildInheritanceMode;

namespace TimeGuard.App.Tests;

public sealed class SettingsViewModelsTests
{
    [Fact]
    public void Limits_initialize_all_days_from_status_and_defaults()
    {
        var status = AppTestData.Status(resetHour: 6);
        status.Settings.DailyLimitMinutes!.Remove(DayOfWeek.Wednesday);
        status.Settings.DailyLimitMinutes[DayOfWeek.Monday] = 120;
        var vm = new SettingsLimitsViewModel(new FakeAgentServiceClient());

        vm.Initialize(status, "4826");

        Assert.Equal(7, vm.Days.Count);
        Assert.Equal("Понедельник", vm.Days[0].DayName);
        Assert.Equal("2", vm.Days[0].HoursText);
        Assert.Equal("0", vm.Days[0].MinutesText);
        Assert.Equal("3", vm.Days[2].HoursText);
        Assert.Equal("0", vm.Days[2].MinutesText);
        Assert.Equal("Воскресенье", vm.Days[6].DayName);
        Assert.Equal("6", vm.ResetHourText);
    }

    [Fact]
    public async Task Limits_validate_before_sending()
    {
        var client = new FakeAgentServiceClient();
        var vm = new SettingsLimitsViewModel(client);
        vm.Initialize(AppTestData.Status(), "4826");

        vm.Days[0].HoursText = "abc";
        Assert.False(await vm.SaveAsync());
        Assert.Contains("Понедельник", vm.StatusMessage);
        Assert.Empty(client.Requests);

        vm.Days[0].HoursText = "24";
        vm.Days[0].MinutesText = "1";
        Assert.False(await vm.SaveAsync());
        Assert.Contains("24", vm.StatusMessage);
        Assert.Empty(client.Requests);

        vm.Days[0].HoursText = "1";
        vm.Days[0].MinutesText = "60";
        Assert.False(await vm.SaveAsync());
        Assert.Contains("минуты", vm.StatusMessage);
        Assert.Empty(client.Requests);

        vm.Days[0].HoursText = "3";
        vm.Days[0].MinutesText = "0";
        vm.ResetHourText = "24";
        Assert.False(await vm.SaveAsync());
        Assert.Contains("Час сброса", vm.StatusMessage);
        Assert.Empty(client.Requests);
    }

    [Fact]
    public void Limits_day_item_converts_minutes_and_steps_hours_and_minutes()
    {
        var item = new DayLimitItemViewModel(DayOfWeek.Monday, 255);
        Assert.Equal("4", item.HoursText);
        Assert.Equal("15", item.MinutesText);
        Assert.True(item.TryGetTotalMinutes(out var total));
        Assert.Equal(255, total);

        item.DecreaseMinutesCommand.Execute(null);
        Assert.Equal("4", item.HoursText);
        Assert.Equal("10", item.MinutesText);
        item.IncreaseHoursCommand.Execute(null);
        Assert.Equal("5", item.HoursText);
        item.DecreaseHoursCommand.Execute(null);
        item.DecreaseHoursCommand.Execute(null);
        Assert.Equal("3", item.HoursText);
        Assert.Equal("10", item.MinutesText);

        // Переход минут через 60 и ограничение сверху 24 часами.
        item.SetTotalMinutes(23 * 60 + 55);
        Assert.True(item.IncreaseMinutesCommand.CanExecute(null));
        item.IncreaseMinutesCommand.Execute(null);
        Assert.Equal("24", item.HoursText);
        Assert.Equal("0", item.MinutesText);
        Assert.False(item.IncreaseMinutesCommand.CanExecute(null));
        Assert.False(item.IncreaseHoursCommand.CanExecute(null));

        item.DecreaseMinutesCommand.Execute(null);
        Assert.Equal("23", item.HoursText);
        Assert.Equal("55", item.MinutesText);
        item.IncreaseHoursCommand.Execute(null);
        Assert.Equal("24", item.HoursText);
        Assert.Equal("0", item.MinutesText);

        // Ограничение снизу нулём и восстановление после некорректного ввода.
        item.SetTotalMinutes(0);
        Assert.False(item.DecreaseHoursCommand.CanExecute(null));
        Assert.False(item.DecreaseMinutesCommand.CanExecute(null));
        item.HoursText = "abc";
        item.IncreaseMinutesCommand.Execute(null);
        Assert.Equal("0", item.HoursText);
        Assert.Equal("5", item.MinutesText);

        item.HoursText = "24";
        item.MinutesText = "1";
        Assert.False(item.TryGetTotalMinutes(out _));
        item.HoursText = "25";
        item.MinutesText = "0";
        Assert.False(item.TryGetTotalMinutes(out _));
        item.HoursText = "24";
        item.MinutesText = "0";
        Assert.True(item.TryGetTotalMinutes(out var max));
        Assert.Equal(1440, max);
    }

    [Fact]
    public async Task Limits_save_only_changed_values_and_use_verified_pin()
    {
        var client = new FakeAgentServiceClient();
        var vm = new SettingsLimitsViewModel(client);
        vm.Initialize(AppTestData.Status(), "4826");

        Assert.True(await vm.SaveAsync());
        Assert.Equal("Изменений нет.", vm.StatusMessage);
        Assert.Empty(client.Requests);

        vm.Days[0].HoursText = " 4 ";
        vm.Days[0].MinutesText = " 15 ";
        vm.ResetHourText = "5";
        Assert.True(await vm.SaveAsync());

        var limit = Assert.IsType<SetLimitRequest>(client.Requests[0]);
        Assert.Equal(DayOfWeek.Monday, limit.Day);
        Assert.Equal(255, limit.Minutes);
        Assert.Equal("4826", limit.Pin);
        var reset = Assert.IsType<SetResetHourRequest>(client.Requests[1]);
        Assert.Equal(5, reset.ResetHour);
        Assert.Equal("4826", reset.Pin);
        Assert.Equal("Настройки лимитов сохранены.", vm.StatusMessage);
    }

    [Fact]
    public async Task Limits_apply_service_status_after_save()
    {
        var serverLimits = new Dictionary<DayOfWeek, int>
        {
            [DayOfWeek.Monday] = 90,
            [DayOfWeek.Tuesday] = 180,
            [DayOfWeek.Wednesday] = 180,
            [DayOfWeek.Thursday] = 180,
            [DayOfWeek.Friday] = 180,
            [DayOfWeek.Saturday] = 180,
            [DayOfWeek.Sunday] = 180,
        };
        var client = new FakeAgentServiceClient
        {
            SetLimitHandler = (_, _, _, _) =>
                Task.FromResult(IpcResponse.Ok(AppTestData.Status(limits: serverLimits, resetHour: 6))),
            SetResetHourHandler = (_, _, _) =>
                Task.FromResult(IpcResponse.Ok(AppTestData.Status(limits: serverLimits, resetHour: 6))),
        };
        var vm = new SettingsLimitsViewModel(client);
        vm.Initialize(AppTestData.Status(), "4826");
        vm.Days[0].HoursText = "2";
        vm.Days[0].MinutesText = "0";
        vm.ResetHourText = "5";

        Assert.True(await vm.SaveAsync());

        Assert.Equal("1", vm.Days[0].HoursText);
        Assert.Equal("30", vm.Days[0].MinutesText);
        Assert.Equal("6", vm.ResetHourText);
        Assert.Equal("Настройки лимитов сохранены.", vm.StatusMessage);

        client.Requests.Clear();
        Assert.True(await vm.SaveAsync());
        Assert.Empty(client.Requests);
        Assert.Equal("Изменений нет.", vm.StatusMessage);
    }

    [Fact]
    public async Task Limits_failure_keeps_unsaved_value_for_retry()
    {
        var failSecond = false;
        var client = new FakeAgentServiceClient
        {
            SetLimitHandler = (day, minutes, _, _) =>
            {
                if (failSecond && day == DayOfWeek.Tuesday)
                {
                    return Task.FromResult(IpcResponse.Error(IpcErrorCodes.StorageError, "Диск недоступен."));
                }

                return Task.FromResult(AppTestData.OkStatus());
            },
        };
        var vm = new SettingsLimitsViewModel(client);
        vm.Initialize(AppTestData.Status(), null);
        vm.Days[0].HoursText = "1";
        vm.Days[0].MinutesText = "40";
        vm.Days[1].HoursText = "1";
        vm.Days[1].MinutesText = "40";
        failSecond = true;

        Assert.False(await vm.SaveAsync());
        Assert.Equal("Диск недоступен.", vm.StatusMessage);
        Assert.Equal(2, client.Requests.Count);

        failSecond = false;
        client.Requests.Clear();
        Assert.True(await vm.SaveAsync());
        var retried = Assert.IsType<SetLimitRequest>(Assert.Single(client.Requests));
        Assert.Equal(DayOfWeek.Tuesday, retried.Day);
        Assert.Equal(100, retried.Minutes);
    }

    [Fact]
    public async Task Applications_refresh_marks_system_defaults_and_preserves_selection()
    {
        var systemPath = @"C:\Windows\explorer.exe";
        var gamePath = @"C:\Games\game.exe";
        var client = new FakeAgentServiceClient
        {
            ApplicationsHandler = _ => Task.FromResult(AppTestData.OkApplications(
                AppTestData.App(systemPath, AppStatus.Unlimited, isRunning: true),
                AppTestData.App(gamePath, AppStatus.Normal))),
        };
        var vm = new SettingsApplicationsViewModel(
            client,
            new FakeFilePickerService(),
            new FakeApplicationIconProvider());
        vm.Initialize(AppTestData.Status(), "4826");

        Assert.Contains(vm.SystemDefaults, item => string.Equals(item.FileName, "explorer.exe", StringComparison.OrdinalIgnoreCase));
        Assert.False(vm.ShowSystemApplications);
        vm.ShowSystemApplications = true;
        Assert.True(await vm.RefreshApplicationsAsync(userInitiated: true));

        Assert.Equal(2, vm.Applications.Count);
        Assert.Equal(gamePath, vm.Applications[0].Path);
        Assert.False(vm.Applications[0].IsSystemDefault);
        Assert.False(vm.Applications[0].IsUnlimited);
        Assert.Equal("Ограничиваемые приложения", vm.Applications[0].GroupTitle);
        Assert.True(vm.Applications[1].IsSystemDefault);
        Assert.True(vm.Applications[1].IsUnlimited);
        Assert.Equal("Безлимитные приложения", vm.Applications[1].GroupTitle);
        Assert.False(vm.Applications[1].CanRemoveRule);
        Assert.Equal("Запущено: Да", $"Запущено: {vm.Applications[1].IsRunningText}");
        Assert.Equal("Список приложений обновлён.", vm.StatusMessage);

        vm.SelectedApplication = vm.Applications[0];
        client.ApplicationsHandler = _ => Task.FromResult(AppTestData.OkApplications(
            AppTestData.App(gamePath, AppStatus.Forbidden),
            AppTestData.App(systemPath, AppStatus.Unlimited)));
        Assert.True(await vm.RefreshApplicationsAsync());
        Assert.Equal(gamePath, vm.SelectedApplication?.Path);
        Assert.Equal(AppStatus.Forbidden, vm.SelectedApplication?.Status);

        vm.SelectedApplication = vm.Applications[1];
        Assert.False(vm.RemoveRuleCommand.CanExecute(null));
        vm.SelectedApplication = vm.Applications[0];
        Assert.True(vm.RemoveRuleCommand.CanExecute(null));
    }

    [Fact]
    public async Task Applications_show_icons_for_rows_and_system_defaults()
    {
        var systemPath = @"C:\Windows\explorer.exe";
        var gamePath = @"C:\Games\game.exe";
        var missingPath = @"C:\Games\missing.exe";
        var systemIcon = new object();
        var gameIcon = new object();
        var fallbackIcon = new object();
        var icons = new FakeApplicationIconProvider { FallbackIcon = fallbackIcon };
        icons.Icons[systemPath] = systemIcon;
        icons.Icons[gamePath] = gameIcon;
        var client = new FakeAgentServiceClient
        {
            ApplicationsHandler = _ => Task.FromResult(AppTestData.OkApplications(
                AppTestData.App(systemPath, AppStatus.Unlimited, isRunning: true),
                AppTestData.App(gamePath, AppStatus.Normal),
                AppTestData.App(missingPath, AppStatus.Forbidden))),
        };
        var vm = new SettingsApplicationsViewModel(client, new FakeFilePickerService(), icons);

        vm.Initialize(AppTestData.Status(), "4826");
        vm.ShowSystemApplications = true;

        Assert.NotEmpty(vm.SystemDefaults);
        Assert.Contains(vm.SystemDefaults, item => ReferenceEquals(item.Icon, systemIcon));
        Assert.All(vm.SystemDefaults, item => Assert.NotNull(item.Icon));

        Assert.True(await vm.RefreshApplicationsAsync());

        Assert.Equal(gamePath, vm.Applications[0].Path);
        Assert.Same(gameIcon, vm.Applications[0].Icon);
        Assert.Equal(missingPath, vm.Applications[1].Path);
        Assert.Same(fallbackIcon, vm.Applications[1].Icon);
        Assert.Equal(systemPath, vm.Applications[2].Path);
        Assert.Same(systemIcon, vm.Applications[2].Icon);
        Assert.Contains(systemPath, icons.RequestedPaths);
        Assert.Contains(gamePath, icons.RequestedPaths);
        Assert.Contains(missingPath, icons.RequestedPaths);
    }

    [Fact]
    public async Task Applications_groups_limited_before_unlimited_and_keeps_order_within_groups()
    {
        var unlimitedFirst = @"C:\Games\unlimited-first.exe";
        var normal = @"C:\Games\normal.exe";
        var forbidden = @"C:\Games\forbidden.exe";
        var unlimitedSecond = @"C:\Games\unlimited-second.exe";
        var client = new FakeAgentServiceClient
        {
            ApplicationsHandler = _ => Task.FromResult(AppTestData.OkApplications(
                AppTestData.App(unlimitedFirst, AppStatus.Unlimited),
                AppTestData.App(normal, AppStatus.Normal),
                AppTestData.App(forbidden, AppStatus.Forbidden),
                AppTestData.App(unlimitedSecond, AppStatus.Unlimited))),
        };
        var vm = new SettingsApplicationsViewModel(
            client,
            new FakeFilePickerService(),
            new FakeApplicationIconProvider());
        vm.Initialize(AppTestData.Status(), "4826");

        Assert.True(await vm.RefreshApplicationsAsync());

        Assert.Equal(
            new[] { normal, forbidden, unlimitedFirst, unlimitedSecond },
            vm.Applications.Select(item => item.Path));
        Assert.Equal(
            new[]
            {
                "Ограничиваемые приложения",
                "Ограничиваемые приложения",
                "Безлимитные приложения",
                "Безлимитные приложения",
            },
            vm.Applications.Select(item => item.GroupTitle));
        Assert.False(vm.Applications[0].IsUnlimited);
        Assert.False(vm.Applications[1].IsUnlimited);
        Assert.True(vm.Applications[2].IsUnlimited);
        Assert.True(vm.Applications[3].IsUnlimited);

        vm.SelectedApplication = vm.Applications[0];
        client.ApplicationsHandler = _ => Task.FromResult(AppTestData.OkApplications(
            AppTestData.App(unlimitedFirst, AppStatus.Unlimited),
            AppTestData.App(normal, AppStatus.Unlimited),
            AppTestData.App(forbidden, AppStatus.Forbidden),
            AppTestData.App(unlimitedSecond, AppStatus.Unlimited)));
        Assert.True(await vm.RefreshApplicationsAsync());

        Assert.Equal(
            new[] { forbidden, unlimitedFirst, normal, unlimitedSecond },
            vm.Applications.Select(item => item.Path));
        Assert.Equal(normal, vm.SelectedApplication?.Path);
        Assert.Equal("Безлимитные приложения", vm.SelectedApplication?.GroupTitle);
    }

    [Fact]
    public async Task Applications_hide_system_apps_by_default_and_toggle_filter_with_groups()
    {
        var explorerPath = @"C:\Windows\explorer.exe";
        var gamePath = @"C:\Games\game.exe";
        var svchostPath = @"C:\Windows\System32\svchost.exe";
        var systemAppsPath = @"C:\Windows\SystemApps\SomeFutureShell\ShellHost.exe";
        var calculatorPath =
            @"C:\Program Files\WindowsApps\Microsoft.WindowsCalculator_11.2210.0.0_x64__8wekyb3d8bbwe\Calculator.exe";
        var client = new FakeAgentServiceClient
        {
            ApplicationsHandler = _ => Task.FromResult(AppTestData.OkApplications(
                AppTestData.App(explorerPath, AppStatus.Unlimited),
                AppTestData.App(gamePath, AppStatus.Normal),
                AppTestData.App(svchostPath, AppStatus.Normal),
                AppTestData.App(systemAppsPath, AppStatus.Unlimited),
                AppTestData.App(calculatorPath, AppStatus.Normal))),
        };
        var vm = new SettingsApplicationsViewModel(
            client,
            new FakeFilePickerService(),
            new FakeApplicationIconProvider());
        vm.Initialize(AppTestData.Status(), "4826");

        Assert.True(await vm.RefreshApplicationsAsync());

        Assert.False(vm.ShowSystemApplications);
        Assert.Equal(new[] { gamePath, calculatorPath }, vm.Applications.Select(item => item.Path));
        Assert.All(vm.Applications, item => Assert.False(item.IsSystemApplication));
        Assert.Equal(3, vm.HiddenSystemApplicationsCount);
        Assert.True(vm.HasHiddenSystemApplications);
        Assert.Equal("Скрыто системных приложений: 3", vm.HiddenSystemApplicationsText);

        vm.SelectedApplication = vm.Applications[0];
        vm.ShowSystemApplications = true;

        Assert.Equal(
            new[] { gamePath, svchostPath, calculatorPath, explorerPath, systemAppsPath },
            vm.Applications.Select(item => item.Path));
        Assert.Equal(
            new[] { false, true, false, true, true },
            vm.Applications.Select(item => item.IsSystemApplication));
        Assert.Equal(gamePath, vm.SelectedApplication?.Path);
        Assert.Equal(0, vm.HiddenSystemApplicationsCount);
        Assert.False(vm.HasHiddenSystemApplications);
        Assert.Equal("Ограничиваемые приложения", vm.Applications[1].GroupTitle);
        Assert.Equal("Безлимитные приложения", vm.Applications[3].GroupTitle);
        Assert.Equal(
            new[] { svchostPath, explorerPath, systemAppsPath },
            vm.Applications.Where(item => item.IsSystemApplication).Select(item => item.Path));
        Assert.Equal(
            new[] { explorerPath },
            vm.Applications.Where(item => item.IsSystemDefault).Select(item => item.Path));

        vm.SelectedApplication = vm.Applications[1];
        vm.ShowSystemApplications = false;

        Assert.Equal(new[] { gamePath, calculatorPath }, vm.Applications.Select(item => item.Path));
        Assert.Null(vm.SelectedApplication);
        Assert.Equal(3, vm.HiddenSystemApplicationsCount);
        Assert.Equal("Скрыто системных приложений: 3", vm.HiddenSystemApplicationsText);

        vm.ShowSystemApplications = true;
        Assert.Equal(5, vm.Applications.Count);
        Assert.Null(vm.SelectedApplication);
    }

    [Fact]
    public async Task Applications_pick_add_and_change_status_use_pin()
    {
        var picker = new FakeFilePickerService { Path = @"C:\Games\new.exe" };
        var status = AppStatus.Normal;
        var calls = new List<AddRuleRequest>();
        var client = new FakeAgentServiceClient
        {
            AddRuleHandler = (path, sha, newStatus, childInheritance, pin, _) =>
            {
                calls.Add(new AddRuleRequest
                {
                    Path = path,
                    Sha256 = sha,
                    Status = newStatus,
                    ChildInheritance = childInheritance,
                    Pin = pin,
                });
                status = newStatus;
                return Task.FromResult(AppTestData.OkStatus());
            },
            ApplicationsHandler = _ => Task.FromResult(AppTestData.OkApplications(
                AppTestData.App(@"C:\Games\new.exe", status))),
            RemoveRuleHandler = (_, _, _, pin, _) =>
            {
                Assert.Equal("4826", pin);
                return Task.FromResult(AppTestData.OkStatus());
            },
        };
        var vm = new SettingsApplicationsViewModel(
            client,
            picker,
            new FakeApplicationIconProvider());
        vm.Initialize(AppTestData.Status(), "4826");

        vm.PickExeCommand.Execute(null);
        Assert.Equal(@"C:\Games\new.exe", vm.NewApplicationPath);
        Assert.Contains("new.exe", vm.StatusMessage);

        vm.NewApplicationStatus = AppStatus.Forbidden;
        vm.AddNewCommand.Execute(null);
        await WaitUntil(() => vm.SelectedApplication is not null);

        var added = Assert.Single(calls);
        Assert.Equal(@"C:\Games\new.exe", added.Path);
        Assert.Null(added.Sha256);
        Assert.Equal(AppStatus.Forbidden, added.Status);
        Assert.Equal("4826", added.Pin);
        Assert.Equal(AppStatus.Forbidden, vm.SelectedApplication!.Status);
        Assert.False(vm.SetForbiddenCommand.CanExecute(null));
        Assert.True(vm.SetUnlimitedCommand.CanExecute(null));

        vm.SetUnlimitedCommand.Execute(null);
        await WaitUntil(() => vm.SelectedApplication?.Status == AppStatus.Unlimited);
        Assert.Equal(2, calls.Count);
        Assert.Equal(AppStatus.Unlimited, calls[1].Status);

        vm.RemoveRuleCommand.Execute(null);
        await WaitUntil(() => vm.StatusMessage.StartsWith("Правило удалено", StringComparison.Ordinal));
        Assert.Equal(@"Правило удалено: C:\Games\new.exe.", vm.StatusMessage);
    }

    [Fact]
    public async Task Applications_reject_system_rule_changes_and_errors_are_shown()
    {
        var client = new FakeAgentServiceClient
        {
            ApplicationsHandler = _ => Task.FromResult(AppTestData.OkApplications(
                AppTestData.App(@"C:\Windows\explorer.exe", AppStatus.Unlimited))),
        };
        var vm = new SettingsApplicationsViewModel(
            client,
            new FakeFilePickerService(),
            new FakeApplicationIconProvider());
        vm.Initialize(AppTestData.Status(), null);
        vm.ShowSystemApplications = true;
        await vm.RefreshApplicationsAsync();
        vm.SelectedApplication = vm.Applications[0];

        Assert.False(vm.SetForbiddenCommand.CanExecute(null));
        Assert.False(vm.RemoveRuleCommand.CanExecute(null));

        vm.NewApplicationPath = "   ";
        Assert.False(vm.AddNewCommand.CanExecute(null));

        client.AddRuleHandler = (_, _, _, _, _, _) =>
            Task.FromResult(IpcResponse.Error(IpcErrorCodes.InvalidRequest, "Путь вне системы."));
        vm.NewApplicationPath = @"C:\Games\bad.exe";
        vm.AddNewCommand.Execute(null);
        await WaitUntil(() => vm.StatusMessage.Length > 0);
        Assert.Equal("Путь вне системы.", vm.StatusMessage);

        client.ApplicationsHandler = _ => Task.FromResult(
            IpcResponse.Error(IpcErrorCodes.InternalError, "Нет связи."));
        Assert.False(await vm.RefreshApplicationsAsync());
        Assert.Equal("Нет связи.", vm.StatusMessage);
    }

    [Fact]
    public void Statistics_hides_system_apps_by_default_and_toggles_filter()
    {
        var explorerPath = @"C:\Windows\explorer.exe";
        var svchostPath = @"C:\Windows\System32\svchost.exe";
        var notepadPath = @"C:\Windows\System32\notepad.exe";
        var calculatorPath =
            @"C:\Program Files\WindowsApps\Microsoft.WindowsCalculator_11.2210.0.0_x64__8wekyb3d8bbwe\Calculator.exe";
        var gamePath = @"C:\Games\game.exe";
        var icons = new FakeApplicationIconProvider { FallbackIcon = new object() };
        icons.Icons[gamePath] = new object();
        icons.Icons[explorerPath] = new object();
        var vm = new StatisticsViewModel(new FakeAgentServiceClient(), icons);
        var today = new IpcDayUsageSnapshot
        {
            LogicalDay = "2026-12-26",
            LimitMs = 180 * 60_000L,
            SpentMs = 100 * 60_000L,
            RemainingMs = 80 * 60_000L,
            IsToday = true,
            SpentByAppMs = new Dictionary<string, long>
            {
                [explorerPath] = 40 * 60_000L,
                [gamePath] = 30 * 60_000L,
                [svchostPath] = 20 * 60_000L,
                [notepadPath] = 5 * 60_000L,
                [calculatorPath] = 5 * 60_000L,
            },
        };

        vm.Initialize(new IpcStatisticsSnapshot { Today = today, Days = [today] });

        Assert.False(vm.ShowSystemApplications);
        Assert.Equal(
            new[] { gamePath, calculatorPath, notepadPath },
            vm.TodayApplications.Select(item => item.Path));
        Assert.All(vm.TodayApplications, item => Assert.False(item.IsSystemApplication));
        Assert.Equal("30%", vm.TodayApplications[0].ShareText);
        Assert.Equal("5%", vm.TodayApplications[1].ShareText);
        Assert.Equal(2, vm.HiddenSystemApplicationsCount);
        Assert.True(vm.HasHiddenSystemApplications);
        Assert.Equal("Скрыто системных приложений: 2", vm.HiddenSystemApplicationsText);
        Assert.NotEmpty(icons.RequestedPaths);

        vm.ShowSystemApplications = true;

        Assert.Equal(
            new[] { explorerPath, gamePath, svchostPath, calculatorPath, notepadPath },
            vm.TodayApplications.Select(item => item.Path));
        Assert.Equal(
            new[] { true, false, true, false, false },
            vm.TodayApplications.Select(item => item.IsSystemApplication));
        Assert.Equal("40%", vm.TodayApplications[0].ShareText);
        Assert.Equal(0, vm.HiddenSystemApplicationsCount);
        Assert.False(vm.HasHiddenSystemApplications);

        vm.ShowSystemApplications = false;
        Assert.Equal(3, vm.TodayApplications.Count);
        Assert.Equal(2, vm.HiddenSystemApplicationsCount);

        vm.SetSystemRoot(@"D:\OtherWindows");
        Assert.Equal(5, vm.TodayApplications.Count);
        Assert.Equal(0, vm.HiddenSystemApplicationsCount);
    }

    [Fact]
    public void Statistics_shows_empty_text_when_all_apps_are_hidden_or_spent_is_zero()
    {
        var explorerPath = @"C:\Windows\explorer.exe";
        var vm = new StatisticsViewModel(
            new FakeAgentServiceClient(),
            new FakeApplicationIconProvider());
        var hiddenOnly = new IpcDayUsageSnapshot
        {
            LogicalDay = "2026-12-26",
            IsToday = true,
            SpentMs = 10 * 60_000L,
            SpentByAppMs = new Dictionary<string, long> { [explorerPath] = 10 * 60_000L },
        };

        vm.Initialize(new IpcStatisticsSnapshot { Today = hiddenOnly, Days = [hiddenOnly] });

        Assert.Empty(vm.TodayApplications);
        Assert.True(vm.IsApplicationsEmpty);
        Assert.False(vm.HasVisibleApplications);
        Assert.Equal("Все приложения с расходом за сегодня скрыты как системные.", vm.EmptyApplicationsText);
        Assert.Equal("Скрыто системных приложений: 1", vm.HiddenSystemApplicationsText);

        vm.ShowSystemApplications = true;
        Assert.Single(vm.TodayApplications);
        Assert.False(vm.IsApplicationsEmpty);

        var zero = new IpcDayUsageSnapshot
        {
            LogicalDay = "2026-12-26",
            IsToday = true,
            SpentMs = 0,
            SpentByAppMs = new Dictionary<string, long> { [@"C:\Games\zero.exe"] = 0 },
        };
        vm.Initialize(new IpcStatisticsSnapshot { Today = zero, Days = [zero] });

        Assert.False(vm.ShowSystemApplications);
        Assert.Empty(vm.TodayApplications);
        Assert.Equal("Сегодня ещё нет расхода по приложениям.", vm.EmptyApplicationsText);
    }

    [Fact]
    public void Statistics_initialize_sorts_apps_and_formats_days()
    {
        var icons = new FakeApplicationIconProvider();
        var smallIcon = new object();
        var largeIcon = new object();
        icons.Icons[@"C:\Games\small.exe"] = smallIcon;
        icons.Icons[@"C:\Games\large.exe"] = largeIcon;
        var vm = new StatisticsViewModel(new FakeAgentServiceClient(), icons);
        var today = new IpcDayUsageSnapshot
        {
            LogicalDay = "2026-12-26",
            LimitMs = 180 * 60_000L,
            SpentMs = 90 * 60_000L,
            RemainingMs = 90 * 60_000L,
            IsExhausted = false,
            IsToday = true,
            SpentByAppMs = new Dictionary<string, long>
            {
                [@"C:\Games\small.exe"] = 5 * 60_000L,
                [@"C:\Games\large.exe"] = 60 * 60_000L,
            },
        };
        var yesterday = new IpcDayUsageSnapshot
        {
            LogicalDay = "2026-12-25",
            LimitMs = 120 * 60_000L,
            SpentMs = 120 * 60_000L,
            RemainingMs = 0,
            IsExhausted = true,
            IsToday = false,
        };

        vm.Initialize(new IpcStatisticsSnapshot { Today = today, Days = [yesterday, today] });

        Assert.NotNull(vm.Today);
        Assert.Equal("Сегодня, 26.12.2026", vm.Today!.DayText);
        Assert.Equal("1 ч 30 мин", vm.Today.SpentText);
        Assert.Equal([@"C:\Games\large.exe", @"C:\Games\small.exe"],
            vm.TodayApplications.Select(item => item.Path));
        Assert.Equal("1 ч 00 мин", vm.TodayApplications[0].SpentText);
        Assert.Same(largeIcon, vm.TodayApplications[0].Icon);
        Assert.Equal(@"C:\Games\large.exe", vm.TodayApplications[0].Path);
        Assert.Equal("large.exe", vm.TodayApplications[0].FileName);
        Assert.Equal(66.66666666666667, vm.TodayApplications[0].SharePercent, 6);
        Assert.Equal("67%", vm.TodayApplications[0].ShareText);
        Assert.Same(smallIcon, vm.TodayApplications[1].Icon);
        Assert.Equal("6%", vm.TodayApplications[1].ShareText);
        Assert.False(vm.IsApplicationsEmpty);
        Assert.True(vm.HasVisibleApplications);
        Assert.Equal(2, vm.Days.Count);
        Assert.Equal("Осталось 1 ч 30 мин", vm.Days[0].StatusText);
        Assert.Equal("Лимит исчерпан", vm.Days[1].StatusText);
        Assert.Equal("Сегодня, 26.12.2026", vm.Days[0].CardTitle);
        Assert.Equal("1 ч 30 мин из 3 ч", vm.Days[0].SpentOfLimitText);
        Assert.Equal(50, vm.Days[0].SpentPercent, 6);
        Assert.False(vm.Days[0].IsExhausted);
        Assert.Equal("Пятница, 25.12.2026", vm.Days[1].CardTitle);
        Assert.Equal("2 ч 00 мин из 2 ч", vm.Days[1].SpentOfLimitText);
        Assert.Equal(100, vm.Days[1].SpentPercent, 6);
        Assert.True(vm.Days[1].IsExhausted);
        Assert.Equal("2026-12-26", vm.SelectedDay?.LogicalDay);
        Assert.True(vm.SelectedDay?.IsToday);
        Assert.Equal("Расход по приложениям — Сегодня, 26.12.2026", vm.ApplicationsTitle);
    }

    [Fact]
    public void Statistics_selecting_day_switches_applications_and_keeps_filter()
    {
        var explorerPath = @"C:\Windows\explorer.exe";
        var notepadPath = @"C:\Windows\System32\notepad.exe";
        var gamePath = @"C:\Games\game.exe";
        var otherPath = @"C:\Games\other.exe";
        var icons = new FakeApplicationIconProvider();
        var yesterday = new IpcDayUsageSnapshot
        {
            LogicalDay = "2026-12-25",
            LimitMs = 120 * 60_000L,
            SpentMs = 60 * 60_000L,
            RemainingMs = 60 * 60_000L,
            IsToday = false,
            SpentByAppMs = new Dictionary<string, long>
            {
                [notepadPath] = 40 * 60_000L,
                [explorerPath] = 20 * 60_000L,
            },
        };
        var older = new IpcDayUsageSnapshot
        {
            LogicalDay = "2026-12-24",
            LimitMs = 120 * 60_000L,
            SpentMs = 30 * 60_000L,
            RemainingMs = 90 * 60_000L,
            IsToday = false,
        };
        var today = new IpcDayUsageSnapshot
        {
            LogicalDay = "2026-12-26",
            LimitMs = 180 * 60_000L,
            SpentMs = 90 * 60_000L,
            RemainingMs = 90 * 60_000L,
            IsToday = true,
            SpentByAppMs = new Dictionary<string, long>
            {
                [gamePath] = 60 * 60_000L,
                [otherPath] = 30 * 60_000L,
            },
        };
        var vm = new StatisticsViewModel(new FakeAgentServiceClient(), icons);

        vm.Initialize(new IpcStatisticsSnapshot { Today = today, Days = [older, yesterday, today] });

        Assert.Equal(new[] { gamePath, otherPath }, vm.TodayApplications.Select(item => item.Path));
        Assert.Equal("2026-12-26", vm.SelectedDay?.LogicalDay);

        vm.SelectedDay = vm.Days[1];

        Assert.Equal("2026-12-25", vm.SelectedDay?.LogicalDay);
        Assert.Equal("Расход по приложениям — Пятница, 25.12.2026", vm.ApplicationsTitle);
        Assert.Equal(new[] { notepadPath }, vm.TodayApplications.Select(item => item.Path));
        Assert.Equal("40 мин", vm.TodayApplications[0].SpentText);
        Assert.Equal("67%", vm.TodayApplications[0].ShareText);
        Assert.Equal(1, vm.HiddenSystemApplicationsCount);
        Assert.Equal("Скрыто системных приложений: 1", vm.HiddenSystemApplicationsText);
        Assert.False(vm.IsApplicationsEmpty);

        vm.ShowSystemApplications = true;
        Assert.Equal(
            new[] { notepadPath, explorerPath },
            vm.TodayApplications.Select(item => item.Path));
        Assert.Equal("33%", vm.TodayApplications[1].ShareText);
        Assert.Equal(0, vm.HiddenSystemApplicationsCount);

        vm.SelectedDay = vm.Days[2];

        Assert.Equal("2026-12-24", vm.SelectedDay?.LogicalDay);
        Assert.Equal("Расход по приложениям — Четверг, 24.12.2026", vm.ApplicationsTitle);
        Assert.Empty(vm.TodayApplications);
        Assert.True(vm.ShowSystemApplications);
        Assert.Equal("За выбранный день нет данных о расходе по приложениям.", vm.EmptyApplicationsText);
        Assert.Equal(0, vm.HiddenSystemApplicationsCount);

        vm.Initialize(new IpcStatisticsSnapshot { Today = today, Days = [yesterday, today] });

        Assert.False(vm.ShowSystemApplications);
        Assert.Equal("2026-12-26", vm.SelectedDay?.LogicalDay);
        Assert.Equal(new[] { gamePath, otherPath }, vm.TodayApplications.Select(item => item.Path));
    }

    [Fact]
    public async Task Applications_refresh_failure_after_save_keeps_error_visible()
    {
        var client = new FakeAgentServiceClient
        {
            AddRuleHandler = (_, _, _, _, _, _) => Task.FromResult(AppTestData.OkStatus()),
            ApplicationsHandler = _ => Task.FromResult(
                IpcResponse.Error(IpcErrorCodes.StorageError, "Список недоступен.")),
        };
        var vm = new SettingsApplicationsViewModel(
            client,
            new FakeFilePickerService(),
            new FakeApplicationIconProvider());
        vm.Initialize(AppTestData.Status(), "4826");
        vm.NewApplicationPath = @"C:\Games\new.exe";
        vm.NewApplicationStatus = AppStatus.Forbidden;

        vm.AddNewCommand.Execute(null);
        await WaitUntil(() => vm.StatusMessage.Length > 0);

        Assert.Contains("Правило добавлено", vm.StatusMessage);
        Assert.Contains("Список недоступен.", vm.StatusMessage);
    }

    [Fact]
    public async Task Statistics_load_handles_service_failure_and_empty_days()
    {
        var client = new FakeAgentServiceClient
        {
            StatisticsHandler = (days, _) =>
            {
                Assert.Equal(7, days);
                return Task.FromResult(IpcResponse.Error(IpcErrorCodes.StorageError, "Ошибка чтения."));
            },
        };
        var vm = new StatisticsViewModel(client, new FakeApplicationIconProvider());

        Assert.False(await vm.LoadAsync());
        Assert.Equal("Ошибка чтения.", vm.StatusMessage);

        client.StatisticsHandler = (_, _) =>
            Task.FromResult(AppTestData.OkStatistics(new IpcStatisticsSnapshot
            {
                Today = new IpcDayUsageSnapshot
                {
                    LogicalDay = "2026-12-26",
                    IsToday = true,
                },
                Days = [],
            }));
        Assert.True(await vm.LoadAsync());
        Assert.Single(vm.Days);
        Assert.NotNull(vm.Today);
        Assert.True(vm.IsApplicationsEmpty);
        Assert.False(vm.HasVisibleApplications);
        Assert.Equal("Сегодня ещё нет расхода по приложениям.", vm.EmptyApplicationsText);

        client.StatisticsHandler = (_, _) =>
            Task.FromResult(new IpcResponse { Success = true });
        Assert.False(await vm.LoadAsync());
        Assert.Contains("не вернула статистику", vm.StatusMessage);
    }

    [Fact]
    public async Task Pin_is_available_only_to_administrator_and_validates_confirmation()
    {
        var child = new SettingsPinViewModel(
            new FakeAgentServiceClient(),
            new AgentSessionInfo(2, @"TESTPC\TestChild", "S-1", false));
        child.Initialize(AppTestData.Status(hasPin: true));

        Assert.False(child.CanChangePin);
        Assert.Contains("только в сеансе администратора", child.Hint);
        Assert.False(await child.ChangePinAsync());
        Assert.Contains("только в сеансе администратора", child.StatusMessage);

        var client = new FakeAgentServiceClient();
        var admin = new SettingsPinViewModel(
            client,
            new AgentSessionInfo(1, @"TESTPC\TestAdmin", "S-1-5", true));
        admin.Initialize(AppTestData.Status(hasPin: true));
        Assert.True(admin.RequiresCurrentPin);

        admin.NewPin = "1234";
        admin.ConfirmNewPin = "12345";
        Assert.False(await admin.ChangePinAsync());
        Assert.Contains("не совпадают", admin.StatusMessage);
        Assert.Empty(client.Requests);

        admin.CurrentPin = "";
        admin.ConfirmNewPin = "1234";
        Assert.False(await admin.ChangePinAsync());
        Assert.Contains("текущий PIN", admin.StatusMessage);
        Assert.Empty(client.Requests);

        client.SetPinHandler = (_, _, _) =>
            Task.FromResult(IpcResponse.Error(IpcErrorCodes.PinInvalid, "Неверный текущий PIN. Осталось попыток: 4."));
        admin.CurrentPin = "0000";
        Assert.False(await admin.ChangePinAsync());
        Assert.Contains("4", admin.StatusMessage);
        Assert.Equal("1234", admin.NewPin);
    }

    [Fact]
    public async Task Pin_initial_set_and_change_clear_secret_fields_on_success()
    {
        var client = new FakeAgentServiceClient
        {
            SetPinHandler = (current, next, _) =>
            {
                Assert.Equal("5678", next);
                Assert.True(current is null || current == "1234");
                return Task.FromResult(IpcResponse.Ok(AppTestData.Status(hasPin: true)));
            },
        };
        var admin = new SettingsPinViewModel(
            client,
            new AgentSessionInfo(1, @"TESTPC\TestAdmin", "S-1-5", true));

        admin.Initialize(AppTestData.Status(hasPin: false));
        Assert.False(admin.RequiresCurrentPin);
        admin.NewPin = "5678";
        admin.ConfirmNewPin = "5678";
        Assert.True(await admin.ChangePinAsync());
        var initial = Assert.IsType<SetPinRequest>(Assert.Single(client.Requests));
        Assert.Null(initial.CurrentPin);
        Assert.True(admin.HasPin);
        Assert.Equal("PIN установлен.", admin.StatusMessage);
        Assert.Equal(string.Empty, admin.NewPin);

        client.Requests.Clear();
        admin.CurrentPin = "1234";
        admin.NewPin = "5678";
        admin.ConfirmNewPin = "5678";
        Assert.True(await admin.ChangePinAsync());
        var changed = Assert.IsType<SetPinRequest>(Assert.Single(client.Requests));
        Assert.Equal("1234", changed.CurrentPin);
        Assert.Equal("PIN изменён.", admin.StatusMessage);
        Assert.Equal(string.Empty, admin.CurrentPin);
        Assert.Equal(string.Empty, admin.ConfirmNewPin);
    }

    [Fact]
    public async Task Settings_sections_initialize_with_verified_pin_and_pin_is_passed_to_commands()
    {
        var client = CreateSettingsClient();
        var vm = new SettingsSectionsViewModel(
            new AgentSessionInfo(2, @"TESTPC\TestChild", "S-2", false),
            client,
            new FakeFilePickerService(),
            new FakeApplicationIconProvider());

        Assert.True(await vm.InitializeAsync("4826"));
        Assert.True(vm.IsLoaded);
        Assert.Equal(string.Empty, vm.LoadError);
        Assert.Equal(7, vm.Limits.Days.Count);
        Assert.Single(vm.Applications.Applications);
        Assert.Equal(1, vm.Applications.HiddenSystemApplicationsCount);
        Assert.NotEmpty(vm.Applications.SystemDefaults);
        Assert.NotNull(vm.Statistics.Today);
        Assert.Equal(
            new[] { @"C:\Games\game.exe", @"C:\Games\other.exe" },
            vm.Statistics.TodayApplications.Select(item => item.Path));
        Assert.False(vm.Statistics.ShowSystemApplications);
        Assert.False(vm.Pin.CanChangePin);
        Assert.Contains("Ребёнок", vm.RoleText);

        vm.Limits.Days[0].HoursText = "2";
        vm.Limits.Days[0].MinutesText = "30";
        Assert.True(await vm.Limits.SaveAsync());
        var limit = Assert.IsType<SetLimitRequest>(client.Requests.Last());
        Assert.Equal("4826", limit.Pin);

        vm.Applications.NewApplicationPath = @"C:\Games\game.exe";
        vm.Applications.NewApplicationStatus = AppStatus.Forbidden;
        vm.Applications.AddNewCommand.Execute(null);
        await WaitUntil(() => client.Requests.OfType<AddRuleRequest>().Any());
        var added = client.Requests.OfType<AddRuleRequest>().Single();
        Assert.Equal("4826", added.Pin);
        Assert.Equal(AppStatus.Forbidden, added.Status);
    }

    [Fact]
    public async Task Settings_sections_share_system_applications_filter_between_sections()
    {
        var gamePath = @"C:\Games\game.exe";
        var explorerPath = @"C:\Windows\explorer.exe";
        var statistics = new IpcStatisticsSnapshot
        {
            Today = new IpcDayUsageSnapshot
            {
                LogicalDay = "2026-12-26",
                LimitMs = 180 * 60_000L,
                SpentMs = 70 * 60_000L,
                RemainingMs = 110 * 60_000L,
                IsToday = true,
                SpentByAppMs = new Dictionary<string, long>
                {
                    [gamePath] = 50 * 60_000L,
                    [explorerPath] = 20 * 60_000L,
                },
            },
        };
        statistics = statistics with { Days = [statistics.Today] };
        var client = CreateSettingsClient();
        client.StatisticsHandler = (_, _) => Task.FromResult(AppTestData.OkStatistics(statistics));
        var vm = new SettingsSectionsViewModel(
            new AgentSessionInfo(2, @"TESTPC\TestChild", "S-2", false),
            client,
            new FakeFilePickerService(),
            new FakeApplicationIconProvider());

        Assert.True(await vm.InitializeAsync("4826"));
        Assert.False(vm.Applications.ShowSystemApplications);
        Assert.False(vm.Statistics.ShowSystemApplications);
        Assert.Equal(new[] { gamePath }, vm.Statistics.TodayApplications.Select(item => item.Path));
        Assert.Equal(1, vm.Statistics.HiddenSystemApplicationsCount);

        vm.Applications.ShowSystemApplications = true;

        Assert.True(vm.Statistics.ShowSystemApplications);
        Assert.Equal(
            new[] { gamePath, explorerPath },
            vm.Statistics.TodayApplications.Select(item => item.Path));
        Assert.Equal(0, vm.Statistics.HiddenSystemApplicationsCount);

        vm.Applications.ShowSystemApplications = false;

        Assert.False(vm.Statistics.ShowSystemApplications);
        Assert.Equal(new[] { gamePath }, vm.Statistics.TodayApplications.Select(item => item.Path));
        Assert.Equal(1, vm.Statistics.HiddenSystemApplicationsCount);

        vm.Statistics.ShowSystemApplications = true;
        Assert.True(vm.Applications.ShowSystemApplications);
        vm.Statistics.ShowSystemApplications = false;
        Assert.False(vm.Applications.ShowSystemApplications);

        // Повторная загрузка окна сбрасывает общий фильтр.
        vm.Applications.ShowSystemApplications = true;
        Assert.True(await vm.InitializeAsync("4826"));
        Assert.False(vm.Applications.ShowSystemApplications);
        Assert.False(vm.Statistics.ShowSystemApplications);
    }

    [Fact]
    public async Task Settings_sections_report_status_and_partial_load_errors()
    {
        var notLoadedClient = new FakeAgentServiceClient
        {
            StatusHandler = _ => Task.FromResult(IpcResponse.Error(IpcErrorCodes.InternalError, "Служба недоступна.")),
        };
        var vm = new SettingsSectionsViewModel(
            new AgentSessionInfo(1, "admin", "S-1", true),
            notLoadedClient,
            new FakeFilePickerService(),
            new FakeApplicationIconProvider());

        Assert.False(await vm.InitializeAsync(null));
        Assert.False(vm.IsLoaded);
        Assert.Equal("Служба недоступна.", vm.LoadError);

        var client = CreateSettingsClient();
        client.ApplicationsHandler = _ => Task.FromResult(
            IpcResponse.Error(IpcErrorCodes.StorageError, "Приложения не прочитаны."));
        client.StatisticsHandler = (_, _) => Task.FromResult(
            IpcResponse.Error(IpcErrorCodes.StorageError, "Статистика не прочитана."));
        var partial = new SettingsSectionsViewModel(
            new AgentSessionInfo(1, "admin", "S-1", true),
            client,
            new FakeFilePickerService(),
            new FakeApplicationIconProvider());

        Assert.True(await partial.InitializeAsync(null));
        Assert.True(partial.IsLoaded);
        Assert.Contains("Приложения не прочитаны", partial.LoadError);
        Assert.Contains("Статистика не прочитана", partial.LoadError);
    }

    [Fact]
    public async Task Limits_track_unsaved_changes_and_status_kind()
    {
        var client = new FakeAgentServiceClient();
        var vm = new SettingsLimitsViewModel(client);
        vm.Initialize(AppTestData.Status(), "4826");

        Assert.False(vm.HasUnsavedChanges);
        Assert.Equal(StatusMessageKind.None, vm.StatusKind);
        var changed = new List<string?>();
        vm.PropertyChanged += (_, args) => changed.Add(args.PropertyName);

        vm.Days[0].HoursText = "2";

        Assert.True(vm.HasUnsavedChanges);
        Assert.Contains(nameof(SettingsLimitsViewModel.HasUnsavedChanges), changed);

        vm.Days[0].HoursText = "3";
        Assert.False(vm.HasUnsavedChanges);

        vm.ResetHourText = "5";
        Assert.True(vm.HasUnsavedChanges);

        vm.ResetHourText = "4";
        Assert.False(vm.HasUnsavedChanges);

        vm.Days[1].HoursText = "abc";
        Assert.True(vm.HasUnsavedChanges);
        Assert.False(await vm.SaveAsync());
        Assert.Equal(StatusMessageKind.Error, vm.StatusKind);
        Assert.True(vm.HasStatusMessage);
        Assert.True(vm.HasUnsavedChanges);

        vm.Days[1].HoursText = "3";
        Assert.True(await vm.SaveAsync());
        Assert.Equal("Изменений нет.", vm.StatusMessage);
        Assert.Equal(StatusMessageKind.Info, vm.StatusKind);

        vm.Days[0].MinutesText = "30";
        Assert.True(await vm.SaveAsync());
        Assert.Equal("Настройки лимитов сохранены.", vm.StatusMessage);
        Assert.Equal(StatusMessageKind.Success, vm.StatusKind);
        Assert.False(vm.HasUnsavedChanges);
    }

    private static IpcApplicationSnapshot UnlimitedParent(
        string path,
        ChildInheritanceMode mode = ChildInheritanceMode.AllDescendants) =>
        AppTestData.App(
            path,
            AppStatus.Unlimited,
            effectiveStatus: AppStatus.Unlimited,
            hasOwnRule: true,
            childInheritance: mode);

    private static IpcApplicationSnapshot InheritedHelper(string path, string parentPath) =>
        AppTestData.App(
            path,
            AppStatus.Normal,
            effectiveStatus: AppStatus.Unlimited,
            hasOwnRule: false,
            inheritedFromPath: parentPath);

    [Fact]
    public async Task Applications_show_helpers_under_parent_and_preserve_expanded_state_on_refresh()
    {
        const string parentPath = @"C:\Tools\OpenCode\opencode.exe";
        const string helperPath = @"C:\Tools\OpenCode\rg.exe";
        var client = new FakeAgentServiceClient
        {
            ApplicationsHandler = _ => Task.FromResult(AppTestData.OkApplications(
                UnlimitedParent(parentPath),
                InheritedHelper(helperPath, parentPath))),
        };
        var vm = new SettingsApplicationsViewModel(
            client,
            new FakeFilePickerService(),
            new FakeApplicationIconProvider());
        vm.Initialize(AppTestData.Status(), "4826");

        Assert.True(await vm.RefreshApplicationsAsync());

        var parentRow = Assert.Single(vm.Applications);
        Assert.Equal(parentPath, parentRow.Path);
        Assert.True(parentRow.HasChildren);
        Assert.Equal(1, parentRow.ChildrenCount);
        Assert.False(parentRow.IsExpanded);
        Assert.Equal("▸", parentRow.ExpandGlyph);

        vm.ToggleExpandedCommand.Execute(parentRow);

        Assert.Equal([parentPath, helperPath], vm.Applications.Select(item => item.Path));
        var childRow = vm.Applications[1];
        Assert.True(childRow.IsChild);
        Assert.True(childRow.IsInherited);
        Assert.Equal("наследует от opencode.exe", childRow.InheritedFromText);
        Assert.Equal("Безлимитные приложения", childRow.GroupTitle);
        Assert.True(childRow.IsUnlimited);
        Assert.Equal("Безлимитное", childRow.StatusText);
        Assert.Equal("▾", parentRow.ExpandGlyph);

        Assert.True(await vm.RefreshApplicationsAsync());

        Assert.Equal([parentPath, helperPath], vm.Applications.Select(item => item.Path));
        Assert.True(vm.Applications[0].IsExpanded);
        Assert.True(vm.Applications[1].IsChild);

        vm.ToggleExpandedCommand.Execute(vm.Applications[0]);

        Assert.Equal([parentPath], vm.Applications.Select(item => item.Path));
        Assert.False(vm.Applications[0].IsExpanded);
        Assert.Equal("▸", vm.Applications[0].ExpandGlyph);
    }

    [Fact]
    public async Task Applications_search_by_helper_shows_parent_and_expands_group()
    {
        const string parentPath = @"C:\Tools\OpenCode\opencode.exe";
        const string helperPath = @"C:\Tools\OpenCode\rg.exe";
        var client = new FakeAgentServiceClient
        {
            ApplicationsHandler = _ => Task.FromResult(AppTestData.OkApplications(
                UnlimitedParent(parentPath),
                InheritedHelper(helperPath, parentPath))),
        };
        var vm = new SettingsApplicationsViewModel(
            client,
            new FakeFilePickerService(),
            new FakeApplicationIconProvider());
        vm.Initialize(AppTestData.Status(), "4826");
        Assert.True(await vm.RefreshApplicationsAsync());
        Assert.Single(vm.Applications);

        vm.SearchText = "rg.exe";

        Assert.Equal([parentPath, helperPath], vm.Applications.Select(item => item.Path));
        Assert.True(vm.Applications[0].IsExpanded);
        Assert.True(vm.Applications[1].IsChild);

        vm.SearchText = string.Empty;

        Assert.Equal([parentPath], vm.Applications.Select(item => item.Path));
        Assert.False(vm.Applications[0].IsExpanded);
        Assert.True(vm.Applications[0].HasChildren);
    }

    [Fact]
    public async Task Applications_sort_parents_and_helpers_inside_each_group()
    {
        const string parentA = @"C:\Apps\A\parent-a.exe";
        const string parentZ = @"C:\Apps\Z\parent-z.exe";
        const string helperB = @"C:\Apps\A\b-helper.exe";
        const string helperZ = @"C:\Apps\A\z-helper.exe";
        const string otherA = @"C:\Apps\Z\a-helper.exe";
        var client = new FakeAgentServiceClient
        {
            ApplicationsHandler = _ => Task.FromResult(AppTestData.OkApplications(
                UnlimitedParent(parentZ),
                InheritedHelper(helperZ, parentA),
                InheritedHelper(helperB, parentA),
                UnlimitedParent(parentA),
                InheritedHelper(otherA, parentZ))),
        };
        var vm = new SettingsApplicationsViewModel(
            client,
            new FakeFilePickerService(),
            new FakeApplicationIconProvider());
        vm.Initialize(AppTestData.Status(), "4826");
        vm.SelectedSortOption = vm.SortOptions.Single(option => option.Name == "По имени");
        Assert.True(await vm.RefreshApplicationsAsync());

        Assert.Equal([parentA, parentZ], vm.Applications.Select(item => item.Path));

        vm.ToggleExpandedCommand.Execute(vm.Applications[0]);
        vm.ToggleExpandedCommand.Execute(
            vm.Applications.Single(item => item.Path == parentZ));

        Assert.Equal(
            [parentA, helperB, helperZ, parentZ, otherA],
            vm.Applications.Select(item => item.Path));
        Assert.Equal([false, true, true, false, true], vm.Applications.Select(item => item.IsChild));
    }

    [Fact]
    public async Task Applications_explicit_rule_on_helper_stays_top_level()
    {
        const string parentPath = @"C:\Tools\OpenCode\opencode.exe";
        const string helperPath = @"C:\Tools\OpenCode\rg.exe";
        var client = new FakeAgentServiceClient
        {
            ApplicationsHandler = _ => Task.FromResult(AppTestData.OkApplications(
                UnlimitedParent(parentPath),
                AppTestData.App(
                    helperPath,
                    AppStatus.Normal,
                    effectiveStatus: AppStatus.Normal,
                    hasOwnRule: true,
                    inheritedFromPath: parentPath))),
        };
        var vm = new SettingsApplicationsViewModel(
            client,
            new FakeFilePickerService(),
            new FakeApplicationIconProvider());
        vm.Initialize(AppTestData.Status(), "4826");
        Assert.True(await vm.RefreshApplicationsAsync());

        Assert.Equal([helperPath, parentPath], vm.Applications.Select(item => item.Path));
        var helper = vm.Applications[0];
        Assert.False(helper.IsChild);
        Assert.False(helper.IsInherited);
        Assert.True(helper.HasOwnRule);
        Assert.True(helper.CanRemoveRule);
        Assert.False(vm.Applications[1].HasChildren);
        Assert.False(vm.Applications[1].IsExpanded);
    }

    [Fact]
    public async Task Applications_helper_actions_forbid_make_normal_and_remove_rule()
    {
        const string parentPath = @"C:\Tools\OpenCode\opencode.exe";
        const string helperPath = @"C:\Tools\OpenCode\rg.exe";
        var parent = UnlimitedParent(parentPath);
        var helper = InheritedHelper(helperPath, parentPath);
        var added = new List<AddRuleRequest>();
        var removed = new List<RemoveRuleRequest>();
        var client = new FakeAgentServiceClient
        {
            ApplicationsHandler = _ => Task.FromResult(AppTestData.OkApplications(parent, helper)),
            AddRuleHandler = (path, sha, status, childInheritance, pin, _) =>
            {
                added.Add(new AddRuleRequest
                {
                    Path = path,
                    Sha256 = sha,
                    Status = status,
                    ChildInheritance = childInheritance,
                    Pin = pin,
                });
                if (path == helperPath)
                {
                    helper = AppTestData.App(
                        helperPath,
                        status,
                        effectiveStatus: status,
                        hasOwnRule: true,
                        childInheritance: childInheritance);
                }

                return Task.FromResult(AppTestData.OkStatus());
            },
            RemoveRuleHandler = (path, sha, status, pin, _) =>
            {
                removed.Add(new RemoveRuleRequest { Path = path, Sha256 = sha, Status = status, Pin = pin });
                if (path == helperPath)
                {
                    helper = InheritedHelper(helperPath, parentPath);
                }

                return Task.FromResult(AppTestData.OkStatus());
            },
        };
        var vm = new SettingsApplicationsViewModel(
            client,
            new FakeFilePickerService(),
            new FakeApplicationIconProvider());
        vm.Initialize(AppTestData.Status(), "4826");
        Assert.True(await vm.RefreshApplicationsAsync());
        vm.ToggleExpandedCommand.Execute(vm.Applications[0]);
        vm.SelectedApplication = vm.Applications.Single(item => item.Path == helperPath);

        Assert.True(vm.SetForbiddenCommand.CanExecute(null));
        Assert.True(vm.SetNormalCommand.CanExecute(null));
        Assert.False(vm.RemoveRuleCommand.CanExecute(null));

        vm.SetNormalCommand.Execute(null);
        await WaitUntil(() => added.Count == 1 && vm.Applications.Any(item => item.Path == helperPath && !item.IsChild));
        var normalRequest = Assert.Single(added);
        Assert.Equal(helperPath, normalRequest.Path);
        Assert.Equal(AppStatus.Normal, normalRequest.Status);
        Assert.Equal(ChildInheritanceMode.None, normalRequest.ChildInheritance);
        Assert.Equal("4826", normalRequest.Pin);
        var explicitNormal = vm.Applications.Single(item => item.Path == helperPath);
        Assert.False(explicitNormal.IsChild);
        Assert.True(explicitNormal.HasOwnRule);
        Assert.True(vm.RemoveRuleCommand.CanExecute(null));
        Assert.False(vm.SetNormalCommand.CanExecute(null));

        vm.RemoveRuleCommand.Execute(null);
        await WaitUntil(() => removed.Count == 1 && vm.Applications.Any(item => item.Path == helperPath && item.IsChild));
        Assert.Equal(helperPath, Assert.Single(removed).Path);
        Assert.True(vm.Applications.Single(item => item.Path == parentPath).IsExpanded);

        vm.SelectedApplication = vm.Applications.Single(item => item.Path == helperPath);
        Assert.True(vm.SetForbiddenCommand.CanExecute(null));
        vm.SetForbiddenCommand.Execute(null);
        await WaitUntil(() => added.Count == 2 && vm.Applications.Any(item => item.Path == helperPath && !item.IsChild));
        Assert.Equal(AppStatus.Forbidden, added[1].Status);
        Assert.Equal(ChildInheritanceMode.None, added[1].ChildInheritance);
        Assert.False(vm.Applications.Single(item => item.Path == helperPath).IsChild);
    }

    [Fact]
    public async Task Applications_selected_unlimited_rule_mode_editor_saves_mode_and_warns()
    {
        const string parentPath = @"C:\Tools\OpenCode\opencode.exe";
        var parent = UnlimitedParent(parentPath, ChildInheritanceMode.None);
        var added = new List<AddRuleRequest>();
        var client = new FakeAgentServiceClient
        {
            ApplicationsHandler = _ => Task.FromResult(AppTestData.OkApplications(parent)),
            AddRuleHandler = (path, sha, status, childInheritance, pin, _) =>
            {
                added.Add(new AddRuleRequest
                {
                    Path = path,
                    Status = status,
                    ChildInheritance = childInheritance,
                    Pin = pin,
                });
                if (path == parentPath && status == AppStatus.Unlimited)
                {
                    parent = UnlimitedParent(parentPath, childInheritance);
                }

                return Task.FromResult(AppTestData.OkStatus());
            },
        };
        var vm = new SettingsApplicationsViewModel(
            client,
            new FakeFilePickerService(),
            new FakeApplicationIconProvider());
        vm.Initialize(AppTestData.Status(), "4826");
        Assert.True(await vm.RefreshApplicationsAsync());
        vm.SelectedApplication = vm.Applications.Single();

        Assert.True(vm.CanEditSelectedChildInheritance);
        Assert.Equal(ChildInheritanceMode.None, vm.SelectedChildInheritance);
        Assert.False(vm.ShowSelectedInheritanceWarning);
        Assert.Equal(
            ["Не наследовать", "Только из папки приложения", "Все потомки"],
            vm.InheritanceOptions.Select(option => option.Name));

        vm.SelectedChildInheritance = ChildInheritanceMode.AllDescendants;

        Assert.True(vm.ShowSelectedInheritanceWarning);
        Assert.Contains("без учёта времени", vm.AllDescendantsWarningText);
        Assert.True(vm.ApplyChildInheritanceCommand.CanExecute(null));

        vm.ApplyChildInheritanceCommand.Execute(null);
        await WaitUntil(() => added.Count == 1 && vm.SelectedApplication?.ChildInheritance == ChildInheritanceMode.AllDescendants);

        var request = Assert.Single(added);
        Assert.Equal(parentPath, request.Path);
        Assert.Equal(AppStatus.Unlimited, request.Status);
        Assert.Equal(ChildInheritanceMode.AllDescendants, request.ChildInheritance);
        Assert.Equal("4826", request.Pin);
        Assert.Equal(ChildInheritanceMode.AllDescendants, vm.SelectedChildInheritance);
        Assert.True(vm.ShowSelectedInheritanceWarning);
        Assert.Contains("Наследование изменено", vm.StatusMessage);

        vm.SelectedChildInheritance = ChildInheritanceMode.SameFolder;
        Assert.False(vm.ShowSelectedInheritanceWarning);
        vm.ApplyChildInheritanceCommand.Execute(null);
        await WaitUntil(() => added.Count == 2);
        Assert.Equal(ChildInheritanceMode.SameFolder, added[1].ChildInheritance);
    }

    [Fact]
    public async Task Applications_new_rule_form_exposes_inheritance_mode_and_warning()
    {
        const string newPath = @"C:\Apps\new.exe";
        var added = new List<AddRuleRequest>();
        var client = new FakeAgentServiceClient
        {
            AddRuleHandler = (path, sha, status, childInheritance, pin, _) =>
            {
                added.Add(new AddRuleRequest
                {
                    Path = path,
                    Status = status,
                    ChildInheritance = childInheritance,
                    Pin = pin,
                });
                return Task.FromResult(AppTestData.OkStatus());
            },
        };
        var vm = new SettingsApplicationsViewModel(
            client,
            new FakeFilePickerService(),
            new FakeApplicationIconProvider());
        vm.Initialize(AppTestData.Status(), "4826");

        Assert.Equal(
            ["Не наследовать", "Только из папки приложения", "Все потомки"],
            vm.InheritanceOptions.Select(option => option.Name));
        Assert.True(vm.IsNewInheritanceVisible);
        Assert.False(vm.ShowNewInheritanceWarning);

        vm.NewChildInheritance = ChildInheritanceMode.AllDescendants;
        Assert.True(vm.ShowNewInheritanceWarning);
        Assert.Contains("без учёта времени", vm.AllDescendantsWarningText);

        vm.NewApplicationStatus = AppStatus.Forbidden;
        Assert.False(vm.IsNewInheritanceVisible);
        Assert.False(vm.ShowNewInheritanceWarning);
        vm.NewApplicationStatus = AppStatus.Unlimited;
        Assert.True(vm.IsNewInheritanceVisible);
        Assert.True(vm.ShowNewInheritanceWarning);

        vm.NewChildInheritance = ChildInheritanceMode.SameFolder;
        Assert.False(vm.ShowNewInheritanceWarning);
        vm.NewApplicationPath = newPath;
        vm.AddNewCommand.Execute(null);
        await WaitUntil(() => added.Count == 1);

        var request = Assert.Single(added);
        Assert.Equal(newPath, request.Path);
        Assert.Equal(AppStatus.Unlimited, request.Status);
        Assert.Equal(ChildInheritanceMode.SameFolder, request.ChildInheritance);
        Assert.Equal("4826", request.Pin);
        Assert.Equal(ChildInheritanceMode.None, vm.NewChildInheritance);
        Assert.False(vm.ShowNewInheritanceWarning);
    }

    [Fact]
    public async Task Applications_search_filters_by_name_and_path_and_keeps_selection()
    {
        var gamePath = @"C:\Games\game.exe";
        var otherPath = @"C:\Games\other.exe";
        var systemPath = @"C:\Windows\explorer.exe";
        var client = new FakeAgentServiceClient
        {
            ApplicationsHandler = _ => Task.FromResult(AppTestData.OkApplications(
                AppTestData.App(gamePath, AppStatus.Normal),
                AppTestData.App(otherPath, AppStatus.Unlimited),
                AppTestData.App(systemPath, AppStatus.Normal))),
        };
        var vm = new SettingsApplicationsViewModel(
            client,
            new FakeFilePickerService(),
            new FakeApplicationIconProvider());
        vm.Initialize(AppTestData.Status(), "4826");
        Assert.True(await vm.RefreshApplicationsAsync(userInitiated: true));
        vm.SelectedApplication = vm.Applications[0];

        vm.SearchText = "game.exe";

        Assert.Equal(new[] { gamePath }, vm.Applications.Select(item => item.Path));
        Assert.Equal(gamePath, vm.SelectedApplication?.Path);
        Assert.Equal(1, vm.HiddenSystemApplicationsCount);

        vm.SearchText = @"games\other";
        Assert.Equal(new[] { otherPath }, vm.Applications.Select(item => item.Path));
        Assert.Null(vm.SelectedApplication);

        vm.SearchText = "explorer";
        Assert.Empty(vm.Applications);
        Assert.True(vm.HasNoVisibleApplications);
        Assert.Equal("По запросу ничего не найдено.", vm.EmptyApplicationsText);

        vm.SearchText = string.Empty;
        Assert.Equal(new[] { gamePath, otherPath }, vm.Applications.Select(item => item.Path));
        Assert.False(vm.HasNoVisibleApplications);
        Assert.Equal(StatusMessageKind.Info, vm.StatusKind);
    }

    [Fact]
    public async Task Applications_sort_orders_within_groups_and_resets_on_initialize()
    {
        var firstSeen = new DateTimeOffset(2026, 12, 26, 10, 0, 0, TimeSpan.Zero);
        var secondSeen = new DateTimeOffset(2026, 12, 27, 10, 0, 0, TimeSpan.Zero);
        var client = new FakeAgentServiceClient
        {
            ApplicationsHandler = _ => Task.FromResult(AppTestData.OkApplications(
                AppTestData.App(@"C:\Games\zeta.exe", AppStatus.Normal, lastSeenUtc: firstSeen),
                AppTestData.App(@"C:\Games\Alpha.exe", AppStatus.Unlimited, lastSeenUtc: secondSeen),
                AppTestData.App(@"C:\Games\beta.exe", AppStatus.Forbidden, lastSeenUtc: secondSeen))),
        };
        var vm = new SettingsApplicationsViewModel(
            client,
            new FakeFilePickerService(),
            new FakeApplicationIconProvider());
        vm.Initialize(AppTestData.Status(), "4826");
        Assert.True(await vm.RefreshApplicationsAsync());

        Assert.Equal(
            new[] { @"C:\Games\zeta.exe", @"C:\Games\beta.exe", @"C:\Games\Alpha.exe" },
            vm.Applications.Select(item => item.Path));

        vm.SelectedSortOption = vm.SortOptions.Single(option => option.Mode == ApplicationSortMode.Name);
        Assert.Equal(
            new[] { @"C:\Games\beta.exe", @"C:\Games\zeta.exe", @"C:\Games\Alpha.exe" },
            vm.Applications.Select(item => item.Path));

        vm.SelectedSortOption = vm.SortOptions.Single(option => option.Mode == ApplicationSortMode.LastSeen);
        Assert.Equal(
            new[] { @"C:\Games\beta.exe", @"C:\Games\zeta.exe", @"C:\Games\Alpha.exe" },
            vm.Applications.Select(item => item.Path));

        vm.Initialize(AppTestData.Status(), "4826");
        Assert.Equal(ApplicationSortMode.Default, vm.SelectedSortOption.Mode);
        Assert.Equal(string.Empty, vm.SearchText);
    }

    [Fact]
    public async Task Pin_input_accepts_only_digits_up_to_eight_and_validates_length_locally()
    {
        var client = new FakeAgentServiceClient();
        var admin = new SettingsPinViewModel(
            client,
            new AgentSessionInfo(1, @"TESTPC\TestAdmin", "S-1-5", true));
        admin.Initialize(AppTestData.Status(hasPin: false));

        admin.NewPin = " 12a34-56789 ";
        Assert.Equal("12345678", admin.NewPin);
        admin.ConfirmNewPin = "12345678";
        admin.ShowPin = true;
        Assert.True(admin.ShowPin);

        admin.NewPin = "12";
        admin.ConfirmNewPin = "12";
        Assert.False(await admin.ChangePinAsync());
        Assert.Equal("PIN должен содержать 4–8 цифр.", admin.StatusMessage);
        Assert.Equal(StatusMessageKind.Warning, admin.StatusKind);
        Assert.Empty(client.Requests);

        admin.NewPin = "1234abc";
        admin.ConfirmNewPin = "1234";
        Assert.Equal("1234", admin.NewPin);
        Assert.True(await admin.ChangePinAsync());
        Assert.Equal("PIN установлен.", admin.StatusMessage);
        Assert.Equal(StatusMessageKind.Success, admin.StatusKind);
        Assert.False(admin.ShowPin);
    }

    [Fact]
    public async Task Pin_gate_rejects_invalid_format_locally_before_service_call()
    {
        var client = new FakeAgentServiceClient();
        var prompt = new FakePinPromptService();
        prompt.Responses.Enqueue("12");
        prompt.Responses.Enqueue("4826");
        var gate = new PinGate(client, prompt);
        var pins = new List<string>();

        var result = await gate.AuthorizeAsync("t", "m", pin =>
        {
            pins.Add(pin);
            return client.VerifyPinAsync(pin);
        });

        Assert.True(result.Succeeded);
        Assert.Equal(["4826"], pins);
        Assert.Equal("PIN должен содержать 4–8 цифр.", prompt.Requests[1].ErrorMessage);
        var request = Assert.IsType<VerifyPinRequest>(Assert.Single(client.Requests));
        Assert.Equal("4826", request.Pin);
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

    private static FakeAgentServiceClient CreateSettingsClient()
    {
        return new FakeAgentServiceClient
        {
            ApplicationsHandler = _ => Task.FromResult(AppTestData.OkApplications(
                AppTestData.App(@"C:\Games\game.exe", AppStatus.Normal, isRunning: true),
                AppTestData.App(@"C:\Windows\explorer.exe", AppStatus.Unlimited))),
            AddRuleHandler = (_, _, _, _, _, _) => Task.FromResult(AppTestData.OkStatus()),
            StatisticsHandler = (_, _) => Task.FromResult(AppTestData.OkStatistics()),
        };
    }

}
