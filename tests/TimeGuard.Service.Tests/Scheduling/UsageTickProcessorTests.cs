using Microsoft.Extensions.Logging;
using TimeGuard.Core;
using TimeGuard.Service.Scheduling;
using TimeGuard.Service.Storage;

namespace TimeGuard.Service.Tests.Scheduling;

public sealed class UsageTickProcessorTests
{
    private const string Game = @"C:\Games\game.exe";
    private const string Unlimited = @"C:\Games\allowed.exe";
    private const string OpenCode = @"C:\Tools\OpenCode\opencode.exe";
    private const string Helper = @"C:\Tools\OpenCode\rg.exe";
    private static readonly DateTimeOffset Monday10 = MutableSchedulingTimeProvider.Monday10Offset;

    private static RunningProcess Process(
        int pid = 100,
        string path = Game,
        int sessionId = 1,
        string? owner = @"TESTPC\Child",
        int parentPid = 1,
        DateTimeOffset? startTime = null) =>
        new(pid, parentPid, sessionId, path, startTime ?? Monday10.AddMinutes(-5), null, owner);

    [Fact]
    public void First_tick_consumes_nothing_and_later_tick_records_time_without_saving_every_tick()
    {
        using var harness = new SchedulingTestHarness();
        harness.Processes.Processes = [Process()];

        harness.Processor.Tick();

        Assert.Equal(TimeSpan.Zero, harness.Runtime.GetStatus().Spent);

        harness.Time.UtcNow = Monday10.AddSeconds(1);
        harness.Processor.Tick();

        var status = harness.Runtime.GetStatus();
        Assert.Equal(TimeSpan.FromSeconds(1), status.Spent);
        Assert.Equal(TimeSpan.FromHours(3) - TimeSpan.FromSeconds(1), status.Remaining);
        Assert.Equal(1000, status.SpentByAppMs[@"C:\GAMES\GAME.EXE"]);
        Assert.False(File.Exists(harness.Paths.StateFilePath));
        Assert.Contains(harness.ProcessorLogger.Entries, entry =>
            entry.Level == LogLevel.Debug && entry.Message.Contains("Тик учёта"));
    }

    [Fact]
    public void Dirty_state_is_saved_when_save_interval_elapses_and_only_when_dirty()
    {
        CountingStateStore store = null!;
        using var harness = new SchedulingTestHarness(
            schedulingOptions: new SchedulingOptions
            {
                TickInterval = TimeSpan.FromSeconds(1),
                MaxConsumeInterval = TimeSpan.FromSeconds(2),
                StateSaveInterval = TimeSpan.FromSeconds(5),
            },
            stateStoreFactory: paths => store = new CountingStateStore(new StateStore(paths)));
        harness.Processes.Processes = [Process()];

        harness.Processor.Tick();
        harness.Time.UtcNow = Monday10.AddSeconds(1);
        harness.Processor.Tick();

        Assert.Equal(TimeSpan.FromSeconds(1), harness.Runtime.GetStatus().Spent);
        Assert.Equal(0, store.SaveCalls);
        Assert.False(File.Exists(harness.Paths.StateFilePath));

        harness.Processes.Processes = [];
        harness.Time.UtcNow = Monday10.AddSeconds(4);
        harness.Processor.Tick();
        Assert.Equal(0, store.SaveCalls);

        harness.Time.UtcNow = Monday10.AddSeconds(5);
        harness.Processor.Tick();
        Assert.Equal(1, store.SaveCalls);
        Assert.Equal(1000, harness.ReadState().SpentMs);

        harness.Time.UtcNow = Monday10.AddSeconds(10);
        harness.Processor.Tick();
        Assert.Equal(1, store.SaveCalls);
    }

    [Fact]
    public void State_save_failure_is_logged_and_state_is_retried_on_next_interval()
    {
        CountingStateStore store = null!;
        using var harness = new SchedulingTestHarness(
            schedulingOptions: new SchedulingOptions
            {
                TickInterval = TimeSpan.FromSeconds(1),
                MaxConsumeInterval = TimeSpan.FromSeconds(2),
                StateSaveInterval = TimeSpan.FromSeconds(5),
            },
            stateStoreFactory: paths =>
                store = new CountingStateStore(new StateStore(paths)) { FailuresRemaining = 1 });
        harness.Processes.Processes = [Process()];

        harness.Processor.Tick();
        harness.Time.UtcNow = Monday10.AddSeconds(1);
        harness.Processor.Tick();
        harness.Processes.Processes = [];

        harness.Time.UtcNow = Monday10.AddSeconds(5);
        harness.Processor.Tick();

        Assert.Equal(1, store.SaveCalls);
        Assert.False(File.Exists(harness.Paths.StateFilePath));
        Assert.Equal(TimeSpan.FromSeconds(1), harness.Runtime.GetStatus().Spent);
        Assert.Contains(harness.ProcessorLogger.Entries, entry =>
            entry.Level == LogLevel.Error && entry.Message.Contains("сохранить состояние"));

        harness.Time.UtcNow = Monday10.AddSeconds(10);
        harness.Processor.Tick();

        Assert.Equal(2, store.SaveCalls);
        Assert.Equal(1000, harness.ReadState().SpentMs);
    }

    [Fact]
    public void Elapsed_time_is_capped_by_max_consume_interval()
    {
        using var harness = new SchedulingTestHarness(
            schedulingOptions: new SchedulingOptions
            {
                TickInterval = TimeSpan.FromSeconds(1),
                MaxConsumeInterval = TimeSpan.FromSeconds(2),
            });
        harness.Processes.Processes = [Process()];

        harness.Processor.Tick();
        harness.Time.UtcNow = Monday10.AddSeconds(30);
        harness.Processor.Tick();

        Assert.Equal(TimeSpan.FromSeconds(2), harness.Runtime.GetStatus().Spent);
        Assert.Equal(2000, harness.ReadState().SpentMs);
    }

    [Fact]
    public void Settings_and_matcher_are_cached_until_settings_revision_changes()
    {
        using var harness = new SchedulingTestHarness();
        harness.Processes.Processes = [Process()];

        harness.Processor.Tick();
        harness.Time.UtcNow = Monday10.AddSeconds(1);
        harness.Processor.Tick();

        Assert.Equal(1, harness.Settings.SnapshotCalls);
        Assert.Equal(TimeSpan.FromSeconds(1), harness.Runtime.GetStatus().Spent);

        harness.Settings.Update(settings =>
            settings.AppRules.Add(AppRule.CreatePath(Game, AppStatus.Unlimited)));
        harness.Time.UtcNow = Monday10.AddSeconds(2);
        harness.Processor.Tick();

        Assert.Equal(2, harness.Settings.SnapshotCalls);
        Assert.Equal(TimeSpan.FromSeconds(1), harness.Runtime.GetStatus().Spent);

        harness.Time.UtcNow = Monday10.AddSeconds(3);
        harness.Processor.Tick();
        Assert.Equal(2, harness.Settings.SnapshotCalls);
    }

    [Fact]
    public void Negative_clock_change_does_not_consume_time()
    {
        using var harness = new SchedulingTestHarness();
        harness.Processes.Processes = [Process()];

        harness.Processor.Tick();
        harness.Time.UtcNow = Monday10.AddSeconds(-5);
        harness.Processor.Tick();

        Assert.Equal(TimeSpan.Zero, harness.Runtime.GetStatus().Spent);

        harness.Time.UtcNow = Monday10.AddSeconds(-4);
        harness.Processor.Tick();
        Assert.Equal(TimeSpan.FromSeconds(1), harness.Runtime.GetStatus().Spent);
    }

    [Fact]
    public void Exhausted_limit_soft_closes_normal_app_and_kills_after_timeout_without_consuming()
    {
        using var harness = new SchedulingTestHarness(
            configure: settings => settings.SetLimit(DayOfWeek.Monday, 0));
        var process = Process();
        harness.Processes.Processes = [process];

        harness.Processor.Tick();

        Assert.True(harness.Runtime.GetStatus().IsExhausted);
        Assert.Equal([100], harness.Closer.Requests);
        Assert.Empty(harness.Terminator.Requests);
        Assert.Equal(TimeSpan.Zero, harness.Runtime.GetStatus().Spent);

        harness.Time.UtcNow = Monday10.AddSeconds(3);
        harness.Processor.Tick();

        Assert.Equal([process], harness.Terminator.Requests);
        Assert.Equal(0, harness.Coordinator.PendingCount);
        Assert.Equal(TimeSpan.Zero, harness.Runtime.GetStatus().Spent);
    }

    [Fact]
    public void Pause_control_skips_accounting_and_enforcement_and_accumulates_paused_time()
    {
        using var harness = new SchedulingTestHarness(configure: settings =>
            settings.SetLimit(DayOfWeek.Monday, 0));
        harness.Processes.Processes = [Process()];
        harness.Runtime.GrantControlPause(TimeSpan.FromHours(1));

        harness.Processor.Tick();
        harness.Time.UtcNow = Monday10.AddSeconds(1);
        harness.Processor.Tick();

        var status = harness.Runtime.GetStatus();
        Assert.True(status.IsControlPaused);
        Assert.Equal(TimeSpan.Zero, status.Spent);
        Assert.Equal(TimeSpan.FromSeconds(1), status.Paused);
        Assert.Empty(harness.Closer.Requests);
        Assert.Empty(harness.Terminator.Requests);
    }

    [Fact]
    public void Bonus_day_consumes_time_but_does_not_enforce_exhausted_limit()
    {
        using var harness = new SchedulingTestHarness(configure: settings =>
            settings.SetLimit(DayOfWeek.Monday, 0));
        harness.Processes.Processes = [Process()];
        harness.Runtime.GrantBonusDay();

        harness.Processor.Tick();
        harness.Time.UtcNow = Monday10.AddSeconds(1);
        harness.Processor.Tick();

        var status = harness.Runtime.GetStatus();
        Assert.True(status.IsBonusDay);
        Assert.False(status.IsExhausted);
        Assert.Equal(TimeSpan.FromSeconds(1), status.Spent);
        Assert.Empty(harness.Closer.Requests);
    }

    [Fact]
    public void Unlimited_app_is_neither_consumed_nor_enforced_when_limit_is_exhausted()
    {
        using var harness = new SchedulingTestHarness(configure: settings =>
        {
            settings.SetLimit(DayOfWeek.Monday, 0);
            settings.AppRules.Add(AppRule.CreatePath(Unlimited, AppStatus.Unlimited));
        });
        harness.Processes.Processes = [Process(path: Unlimited)];

        harness.Processor.Tick();
        harness.Time.UtcNow = Monday10.AddSeconds(3);
        harness.Processor.Tick();

        Assert.Empty(harness.Closer.Requests);
        Assert.Empty(harness.Terminator.Requests);
        Assert.Equal(TimeSpan.Zero, harness.Runtime.GetStatus().Spent);
        Assert.Equal(0, harness.Coordinator.PendingCount);
    }

    [Fact]
    public void Fresh_locked_agent_report_pauses_consumption_until_report_changes()
    {
        using var harness = new SchedulingTestHarness();
        harness.Processes.Processes = [Process()];
        harness.AgentStore.Record(1, Game, null, screenLocked: true);

        harness.Processor.Tick();
        harness.Time.UtcNow = Monday10.AddSeconds(1);
        harness.Processor.Tick();

        Assert.Equal(TimeSpan.Zero, harness.Runtime.GetStatus().Spent);
        Assert.Empty(harness.Closer.Requests);

        harness.AgentStore.Record(1, Game, null, screenLocked: false);
        harness.Time.UtcNow = Monday10.AddSeconds(2);
        harness.Processor.Tick();

        Assert.Equal(TimeSpan.FromSeconds(1), harness.Runtime.GetStatus().Spent);
    }

    [Fact]
    public void Forbidden_app_is_soft_closed_even_when_limit_is_not_exhausted()
    {
        const string forbidden = @"C:\Games\forbidden.exe";
        using var harness = new SchedulingTestHarness(configure: settings =>
            settings.AppRules.Add(AppRule.CreatePath(forbidden, AppStatus.Forbidden)));
        harness.Processes.Processes = [Process(path: forbidden)];

        harness.Processor.Tick();

        Assert.Equal([100], harness.Closer.Requests);
        Assert.Equal(TimeSpan.Zero, harness.Runtime.GetStatus().Spent);
    }

    [Fact]
    public void Without_monitored_sessions_nothing_is_consumed_or_enforced()
    {
        using var harness = new SchedulingTestHarness();
        harness.Sessions.Sessions = [SchedulingTestHarness.Admin];
        harness.Processes.Processes = [Process(sessionId: SchedulingTestHarness.Admin.SessionId)];

        harness.Processor.Tick();
        harness.Time.UtcNow = Monday10.AddSeconds(1);
        harness.Processor.Tick();

        Assert.Equal(TimeSpan.Zero, harness.Runtime.GetStatus().Spent);
        Assert.False(File.Exists(harness.Paths.StateFilePath));
        Assert.Empty(harness.Closer.Requests);
        Assert.Empty(harness.Terminator.Requests);
    }

    [Fact]
    public void Without_accounted_processes_pauses_without_consuming_or_saving()
    {
        using var harness = new SchedulingTestHarness();

        harness.Processor.Tick();
        harness.Time.UtcNow = Monday10.AddSeconds(1);
        harness.Processor.Tick();

        Assert.Equal(TimeSpan.Zero, harness.Runtime.GetStatus().Spent);
        Assert.False(File.Exists(harness.Paths.StateFilePath));
        Assert.Empty(harness.Closer.Requests);
        Assert.Empty(harness.Terminator.Requests);
        Assert.Contains(harness.ProcessorLogger.Entries, entry =>
            entry.Level == LogLevel.Debug && entry.Message.Contains(nameof(UsagePauseReason.NoAccountedApp)));
    }

    [Fact]
    public void Processes_from_foreign_session_pause_accounting_and_are_not_enforced()
    {
        using var harness = new SchedulingTestHarness();
        harness.Processes.Processes =
            [Process(pid: 300, sessionId: SchedulingTestHarness.Admin.SessionId, owner: @"TESTPC\Admin")];

        harness.Processor.Tick();
        harness.Time.UtcNow = Monday10.AddSeconds(1);
        harness.Processor.Tick();

        Assert.Equal(TimeSpan.Zero, harness.Runtime.GetStatus().Spent);
        Assert.False(File.Exists(harness.Paths.StateFilePath));
        Assert.Empty(harness.Closer.Requests);
        Assert.Empty(harness.Terminator.Requests);
    }

    [Fact]
    public void Child_session_discovery_and_changes_are_logged_without_spamming_each_tick()
    {
        using var harness = new SchedulingTestHarness();

        harness.Processor.Tick();

        var found = Assert.Single(
            harness.ProcessorLogger.Entries,
            entry => entry.Level == LogLevel.Information
                     && entry.Message.Contains("Найдены сессии ребёнка"));
        Assert.Contains(SchedulingTestHarness.Child.UserName, found.Message);
        Assert.Contains(SchedulingTestHarness.Child.Sid!, found.Message);
        Assert.Contains(SchedulingTestHarness.Child.SessionId.ToString(), found.Message);
        Assert.DoesNotContain(SchedulingTestHarness.Admin.UserName, found.Message);

        harness.Time.UtcNow = Monday10.AddSeconds(1);
        harness.Processor.Tick();
        Assert.Single(
            harness.ProcessorLogger.Entries,
            entry => entry.Level == LogLevel.Information
                     && entry.Message.Contains("Найдены сессии ребёнка"));

        harness.Sessions.Sessions = [SchedulingTestHarness.Admin];
        harness.Time.UtcNow = Monday10.AddSeconds(2);
        harness.Processor.Tick();

        var ended = Assert.Single(
            harness.ProcessorLogger.Entries,
            entry => entry.Level == LogLevel.Information
                     && entry.Message.Contains("Завершены сессии ребёнка"));
        Assert.Contains(SchedulingTestHarness.Child.SessionId.ToString(), ended.Message);

        harness.Sessions.Sessions = [SchedulingTestHarness.Child];
        harness.Time.UtcNow = Monday10.AddSeconds(3);
        harness.Processor.Tick();

        Assert.Equal(
            2,
            harness.ProcessorLogger.Entries.Count(entry =>
                entry.Level == LogLevel.Information
                && entry.Message.Contains("Найдены сессии ребёнка")));
    }

    [Fact]
    public void Telemetry_fallback_and_recovery_are_logged_only_on_state_changes()
    {
        using var harness = new SchedulingTestHarness();
        harness.Processes.Processes = [Process()];

        harness.Processor.Tick();
        Assert.Single(
            harness.ProcessorLogger.Entries,
            entry => entry.Level == LogLevel.Information
                     && entry.Message.Contains("включён резервный учёт"));

        harness.Time.UtcNow = Monday10.AddSeconds(1);
        harness.Processor.Tick();
        Assert.Single(
            harness.ProcessorLogger.Entries,
            entry => entry.Level == LogLevel.Information
                     && entry.Message.Contains("включён резервный учёт"));

        harness.Time.UtcNow = Monday10.AddSeconds(2);
        harness.AgentStore.Record(1, Game, null, screenLocked: false);
        harness.Processor.Tick();
        Assert.Single(
            harness.ProcessorLogger.Entries,
            entry => entry.Level == LogLevel.Information
                     && entry.Message.Contains("телеметрия восстановлена"));

        harness.Time.UtcNow = Monday10.AddSeconds(3);
        harness.Processor.Tick();
        Assert.Single(
            harness.ProcessorLogger.Entries,
            entry => entry.Level == LogLevel.Information
                     && entry.Message.Contains("телеметрия восстановлена"));

        harness.Time.UtcNow = Monday10.AddSeconds(2)
                              + UsageTickPlanner.DefaultAgentTimeout
                              + TimeSpan.FromMilliseconds(1);
        harness.Processor.Tick();
        Assert.Equal(
            2,
            harness.ProcessorLogger.Entries.Count(entry =>
                entry.Level == LogLevel.Information
                && entry.Message.Contains("включён резервный учёт")));

        harness.Time.UtcNow = harness.Time.UtcNow.AddSeconds(1);
        harness.Processor.Tick();
        Assert.Equal(
            2,
            harness.ProcessorLogger.Entries.Count(entry =>
                entry.Level == LogLevel.Information
                && entry.Message.Contains("включён резервный учёт")));
    }

    [Fact]
    public void Screen_lock_pause_and_resume_are_logged_only_on_transitions()
    {
        using var harness = new SchedulingTestHarness();
        harness.Processes.Processes = [Process()];
        harness.AgentStore.Record(1, Game, null, screenLocked: false);

        harness.Processor.Tick();
        Assert.DoesNotContain(
            harness.ProcessorLogger.Entries,
            entry => entry.Level == LogLevel.Information
                     && entry.Message.Contains("экран заблокирован"));

        harness.Time.UtcNow = Monday10.AddSeconds(1);
        harness.AgentStore.Record(1, Game, null, screenLocked: true);
        harness.Processor.Tick();
        Assert.Single(
            harness.ProcessorLogger.Entries,
            entry => entry.Level == LogLevel.Information
                     && entry.Message.Contains("экран заблокирован"));

        harness.Time.UtcNow = Monday10.AddSeconds(2);
        harness.AgentStore.Record(1, Game, null, screenLocked: true);
        harness.Processor.Tick();
        Assert.Single(
            harness.ProcessorLogger.Entries,
            entry => entry.Level == LogLevel.Information
                     && entry.Message.Contains("экран заблокирован"));

        harness.Time.UtcNow = Monday10.AddSeconds(3);
        harness.AgentStore.Record(1, Game, null, screenLocked: false);
        harness.Processor.Tick();
        Assert.Single(
            harness.ProcessorLogger.Entries,
            entry => entry.Level == LogLevel.Information
                     && entry.Message.Contains("Пауза из-за блокировки экрана снята"));

        harness.Time.UtcNow = Monday10.AddSeconds(4);
        harness.AgentStore.Record(1, Game, null, screenLocked: false);
        harness.Processor.Tick();
        Assert.Single(
            harness.ProcessorLogger.Entries,
            entry => entry.Level == LogLevel.Information
                     && entry.Message.Contains("Пауза из-за блокировки экрана снята"));
    }

    [Fact]
    public void Limit_exhaustion_and_lifting_are_logged_only_on_state_changes()
    {
        using var harness = new SchedulingTestHarness(
            configure: settings => settings.SetLimit(DayOfWeek.Monday, 0));

        harness.Processor.Tick();
        var exhausted = Assert.Single(
            harness.ProcessorLogger.Entries,
            entry => entry.Level == LogLevel.Information
                     && entry.Message.Contains("Дневной лимит исчерпан"));
        Assert.Contains("израсходовано", exhausted.Message);
        Assert.Contains("остаток", exhausted.Message);

        harness.Time.UtcNow = Monday10.AddSeconds(1);
        harness.Processor.Tick();
        Assert.Single(
            harness.ProcessorLogger.Entries,
            entry => entry.Level == LogLevel.Information
                     && entry.Message.Contains("Дневной лимит исчерпан"));

        harness.Time.UtcNow = Monday10.AddDays(1);
        harness.Processor.Tick();
        var lifted = Assert.Single(
            harness.ProcessorLogger.Entries,
            entry => entry.Level == LogLevel.Information
                     && entry.Message.Contains("Ограничение по дневному лимиту снято"));
        Assert.Contains("доступно", lifted.Message);

        harness.Time.UtcNow = Monday10.AddDays(1).AddSeconds(1);
        harness.Processor.Tick();
        Assert.Single(
            harness.ProcessorLogger.Entries,
            entry => entry.Level == LogLevel.Information
                     && entry.Message.Contains("Ограничение по дневному лимиту снято"));
    }

    [Fact]
    public void Fresh_agent_report_drives_accounted_app_and_falls_back_to_process_at_default_timeout()
    {
        const string other = @"C:\Games\other.exe";
        using var harness = new SchedulingTestHarness(schedulingOptions: new SchedulingOptions
        {
            TickInterval = TimeSpan.FromSeconds(1),
            MaxConsumeInterval = TimeSpan.FromSeconds(20),
            StateSaveInterval = TimeSpan.FromHours(1),
        });
        harness.Processes.Processes = [Process(pid: 200, path: other)];

        harness.Processor.Tick();
        harness.AgentStore.Record(1, Game, null, screenLocked: false);

        harness.Time.UtcNow = Monday10.AddSeconds(1);
        harness.Processor.Tick();

        var fresh = harness.Runtime.GetStatus();
        Assert.Equal(TimeSpan.FromSeconds(1), fresh.Spent);
        Assert.Equal(1000, fresh.SpentByAppMs[@"C:\GAMES\GAME.EXE"]);

        harness.Time.UtcNow = Monday10 + UsageTickPlanner.DefaultAgentTimeout;
        harness.Processor.Tick();

        var atTimeout = harness.Runtime.GetStatus();
        Assert.Equal(TimeSpan.FromSeconds(15), atTimeout.Spent);
        Assert.Equal(15_000, atTimeout.SpentByAppMs[@"C:\GAMES\GAME.EXE"]);
        Assert.False(atTimeout.SpentByAppMs.ContainsKey(@"C:\GAMES\OTHER.EXE"));

        harness.Time.UtcNow = Monday10 + UsageTickPlanner.DefaultAgentTimeout + TimeSpan.FromMilliseconds(1);
        harness.Processor.Tick();

        var expired = harness.Runtime.GetStatus();
        Assert.Equal(
            TimeSpan.FromSeconds(15).Add(TimeSpan.FromMilliseconds(1)),
            expired.Spent);
        Assert.Equal(15_000, expired.SpentByAppMs[@"C:\GAMES\GAME.EXE"]);
        Assert.Equal(1, expired.SpentByAppMs[@"C:\GAMES\OTHER.EXE"]);
        Assert.Equal(
            2,
            harness.ProcessorLogger.Entries.Count(entry =>
                entry.Level == LogLevel.Information
                && entry.Message.Contains("включён резервный учёт")));
        Assert.Single(
            harness.ProcessorLogger.Entries,
            entry => entry.Level == LogLevel.Information
                     && entry.Message.Contains("телеметрия восстановлена"));
    }

    [Fact]
    public void Admin_session_forbidden_app_is_not_accounted_or_enforced_during_tick()
    {
        const string forbidden = @"C:\Games\forbidden.exe";
        using var harness = new SchedulingTestHarness(configure: settings =>
        {
            settings.SetLimit(DayOfWeek.Monday, 0);
            settings.AppRules.Add(AppRule.CreatePath(forbidden, AppStatus.Forbidden));
        });
        harness.Processes.Processes =
        [
            Process(pid: 100, path: Game),
            Process(
                pid: 200,
                path: forbidden,
                sessionId: SchedulingTestHarness.Admin.SessionId,
                owner: @"TESTPC\Admin"),
        ];

        harness.Processor.Tick();

        Assert.Equal([100], harness.Closer.Requests);
        Assert.Equal(TimeSpan.Zero, harness.Runtime.GetStatus().Spent);
        Assert.DoesNotContain(harness.CoordinatorLogger.Entries, entry =>
            entry.Message.Contains("запуск запрещённого приложения"));
        Assert.DoesNotContain(harness.CoordinatorLogger.Entries, entry =>
            entry.Message.Contains(forbidden));

        harness.Time.UtcNow = Monday10.AddSeconds(3);
        harness.Processor.Tick();

        Assert.Equal([100], harness.Terminator.Requests.Select(process => process.ProcessId).ToArray());
        Assert.Equal(TimeSpan.Zero, harness.Runtime.GetStatus().Spent);
        Assert.Empty(harness.Runtime.GetStatus().SpentByAppMs);
    }

    [Fact]
    public void Unlimited_app_is_not_enforced_while_normal_app_closes_after_limit_exhaustion()
    {
        using var harness = new SchedulingTestHarness(configure: settings =>
        {
            settings.SetLimit(DayOfWeek.Monday, 0);
            settings.AppRules.Add(AppRule.CreatePath(Unlimited, AppStatus.Unlimited));
        });
        harness.Processes.Processes =
        [
            Process(pid: 100, path: Game),
            Process(pid: 101, path: Unlimited),
        ];

        harness.Processor.Tick();

        Assert.Equal([100], harness.Closer.Requests);
        Assert.Equal(TimeSpan.Zero, harness.Runtime.GetStatus().Spent);
        Assert.Empty(harness.Runtime.GetStatus().SpentByAppMs);

        harness.Time.UtcNow = Monday10.AddSeconds(3);
        harness.Processor.Tick();

        Assert.Equal([100], harness.Terminator.Requests.Select(process => process.ProcessId).ToArray());
        Assert.Equal(TimeSpan.Zero, harness.Runtime.GetStatus().Spent);
        Assert.Empty(harness.Runtime.GetStatus().SpentByAppMs);
    }

    [Fact]
    public void Inherited_unlimited_helper_is_not_consumed_or_closed_when_limit_is_exhausted()
    {
        using var harness = new SchedulingTestHarness(configure: settings =>
        {
            settings.SetLimit(DayOfWeek.Monday, 0);
            settings.AppRules.Add(AppRule.CreatePath(
                OpenCode,
                AppStatus.Unlimited,
                childInheritance: ChildInheritanceMode.AllDescendants));
        });
        harness.Processes.Processes =
        [
            Process(pid: 100, path: OpenCode, startTime: Monday10.AddMinutes(-10)),
            Process(pid: 101, path: Helper, parentPid: 100, startTime: Monday10.AddMinutes(-5)),
        ];

        harness.Processor.Tick();
        harness.Time.UtcNow = Monday10.AddSeconds(3);
        harness.Processor.Tick();

        Assert.Equal(TimeSpan.Zero, harness.Runtime.GetStatus().Spent);
        Assert.Empty(harness.Runtime.GetStatus().SpentByAppMs);
        Assert.Empty(harness.Closer.Requests);
        Assert.Empty(harness.Terminator.Requests);
    }

    [Fact]
    public void Fresh_agent_report_with_pid_of_inherited_helper_pauses_without_consuming()
    {
        using var harness = new SchedulingTestHarness(configure: settings =>
            settings.AppRules.Add(AppRule.CreatePath(
                OpenCode,
                AppStatus.Unlimited,
                childInheritance: ChildInheritanceMode.AllDescendants)));
        harness.Processes.Processes =
        [
            Process(pid: 100, path: OpenCode, startTime: Monday10.AddMinutes(-10)),
            Process(pid: 101, path: Helper, parentPid: 100, startTime: Monday10.AddMinutes(-5)),
        ];
        harness.AgentStore.Record(1, Helper, null, screenLocked: false, foregroundProcessId: 101);

        harness.Processor.Tick();
        harness.Time.UtcNow = Monday10.AddSeconds(1);
        harness.Processor.Tick();

        Assert.Equal(TimeSpan.Zero, harness.Runtime.GetStatus().Spent);
        Assert.Empty(harness.Runtime.GetStatus().SpentByAppMs);
    }

    [Fact]
    public void Legacy_agent_report_without_pid_does_not_inherit_and_consumes_helper()
    {
        using var harness = new SchedulingTestHarness(configure: settings =>
            settings.AppRules.Add(AppRule.CreatePath(
                OpenCode,
                AppStatus.Unlimited,
                childInheritance: ChildInheritanceMode.AllDescendants)));
        harness.Processes.Processes =
        [
            Process(pid: 100, path: OpenCode, startTime: Monday10.AddMinutes(-10)),
            Process(pid: 101, path: Helper, parentPid: 100, startTime: Monday10.AddMinutes(-5)),
        ];
        harness.AgentStore.Record(1, Helper, null, screenLocked: false);

        harness.Processor.Tick();
        harness.Time.UtcNow = Monday10.AddSeconds(1);
        harness.Processor.Tick();

        Assert.Equal(TimeSpan.FromSeconds(1), harness.Runtime.GetStatus().Spent);
        Assert.Equal(1000, harness.Runtime.GetStatus().SpentByAppMs[@"C:\TOOLS\OPENCODE\RG.EXE"]);
    }

    [Fact]
    public void Forbidden_helper_of_unlimited_parent_is_still_closed_without_limit_exhaustion()
    {
        using var harness = new SchedulingTestHarness(configure: settings =>
        {
            settings.AppRules.Add(AppRule.CreatePath(
                OpenCode,
                AppStatus.Unlimited,
                childInheritance: ChildInheritanceMode.AllDescendants));
            settings.AppRules.Add(AppRule.CreatePath(Helper, AppStatus.Forbidden));
        });
        harness.Processes.Processes =
        [
            Process(pid: 100, path: OpenCode, startTime: Monday10.AddMinutes(-10)),
            Process(pid: 101, path: Helper, parentPid: 100, startTime: Monday10.AddMinutes(-5)),
        ];

        harness.Processor.Tick();

        Assert.Equal([101], harness.Closer.Requests);
        Assert.Equal(TimeSpan.Zero, harness.Runtime.GetStatus().Spent);
    }

    [Fact]
    public void Inherited_helper_becomes_normal_after_parent_exits()
    {
        using var harness = new SchedulingTestHarness(configure: settings =>
            settings.AppRules.Add(AppRule.CreatePath(
                OpenCode,
                AppStatus.Unlimited,
                childInheritance: ChildInheritanceMode.AllDescendants)));
        harness.Processes.Processes =
        [
            Process(pid: 100, path: OpenCode, startTime: Monday10.AddMinutes(-10)),
            Process(pid: 101, path: Helper, parentPid: 100, startTime: Monday10.AddMinutes(-5)),
        ];
        harness.Processor.Tick();

        harness.Processes.Processes =
        [
            Process(pid: 101, path: Helper, parentPid: 100, startTime: Monday10.AddMinutes(-5)),
        ];
        harness.Time.UtcNow = Monday10.AddSeconds(1);
        harness.Processor.Tick();

        Assert.Equal(TimeSpan.FromSeconds(1), harness.Runtime.GetStatus().Spent);
        Assert.Equal(1000, harness.Runtime.GetStatus().SpentByAppMs[@"C:\TOOLS\OPENCODE\RG.EXE"]);
        Assert.Empty(harness.Closer.Requests);
    }

    [Fact]
    public void Admin_only_sessions_log_waiting_once_and_child_session_appearance_is_logged()
    {
        using var harness = new SchedulingTestHarness();
        harness.Sessions.Sessions = [SchedulingTestHarness.Admin];

        harness.Processor.Tick();

        var waiting = Assert.Single(
            harness.ProcessorLogger.Entries,
            entry => entry.Level == LogLevel.Information
                     && entry.Message.Contains("Сессии ребёнка не найдены"));
        Assert.DoesNotContain(SchedulingTestHarness.Admin.UserName, waiting.Message);

        harness.Time.UtcNow = Monday10.AddSeconds(1);
        harness.Processor.Tick();
        Assert.Single(
            harness.ProcessorLogger.Entries,
            entry => entry.Level == LogLevel.Information
                     && entry.Message.Contains("Сессии ребёнка не найдены"));

        harness.Sessions.Sessions = [SchedulingTestHarness.Admin, SchedulingTestHarness.Child];
        harness.Time.UtcNow = Monday10.AddSeconds(2);
        harness.Processor.Tick();

        var found = Assert.Single(
            harness.ProcessorLogger.Entries,
            entry => entry.Level == LogLevel.Information
                     && entry.Message.Contains("Найдены сессии ребёнка"));
        Assert.Contains(SchedulingTestHarness.Child.UserName, found.Message);
        Assert.Contains(SchedulingTestHarness.Child.Sid!, found.Message);
        Assert.DoesNotContain(SchedulingTestHarness.Admin.UserName, found.Message);
    }
}
