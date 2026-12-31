namespace TimeGuard.Core.Tests;

public class TimeGuardEngineTests
{
    // 21 декабря 2026 года — понедельник, 22 декабря — вторник.
    private static readonly DateTime Monday10 = new(2026, 12, 21, 10, 0, 0);
    private const string Game = @"C:\Games\game.exe";
    private const string OtherApp = @"C:\Apps\other.exe";
    private const string Explorer = @"C:\Windows\explorer.exe";
    private const string NormalizedGame = @"C:\GAMES\GAME.EXE";

    private static TimeGuardEngine NewEngine(Action<TimeGuardSettings>? configure = null)
    {
        var settings = TimeGuardSettings.CreateDefault();
        configure?.Invoke(settings);
        return new TimeGuardEngine(settings);
    }

    [Fact]
    public void RecordActiveTimeWithStatus_returns_updated_status_and_validates_before_mutation()
    {
        var engine = NewEngine();

        Assert.Throws<ArgumentException>(() =>
            engine.RecordActiveTimeWithStatus(Monday10, TimeSpan.FromMinutes(5), "relative.exe"));
        var before = engine.GetStatus(Monday10);
        Assert.Equal(TimeSpan.Zero, before.Spent);
        Assert.Equal(TimeSpan.FromHours(3), before.Remaining);

        var status = engine.RecordActiveTimeWithStatus(Monday10, TimeSpan.FromMinutes(5), Game);

        Assert.Equal(TimeSpan.FromMinutes(5), status.Spent);
        Assert.Equal(TimeSpan.FromMinutes(175), status.Remaining);
        Assert.False(status.IsExhausted);
        Assert.Equal(5 * 60_000, status.SpentByAppMs[NormalizedGame]);
        var readBack = engine.GetStatus(Monday10);
        Assert.Equal(status.Spent, readBack.Spent);
        Assert.Equal(status.Remaining, readBack.Remaining);
        Assert.Equal(status.SpentByAppMs[NormalizedGame], readBack.SpentByAppMs[NormalizedGame]);
    }

    [Fact]
    public void Fresh_status_uses_3h_default_and_zero_spent()
    {
        var engine = NewEngine();

        var status = engine.GetStatus(Monday10);

        Assert.Equal(new DateOnly(2026, 12, 21), status.LogicalDay);
        Assert.Equal(TimeSpan.FromHours(3), status.Limit);
        Assert.Equal(TimeSpan.Zero, status.Spent);
        Assert.Equal(TimeSpan.FromHours(3), status.Remaining);
        Assert.False(status.IsExhausted);
        Assert.False(status.ClockRollbackDetected);
        Assert.False(status.DayChanged);
        Assert.Empty(status.SpentByAppMs);
    }

    [Fact]
    public void Normal_app_consumes_time_and_is_tracked_per_app()
    {
        var engine = NewEngine();

        var first = engine.RecordActiveTime(Monday10, TimeSpan.FromMinutes(30), Game);
        var second = engine.RecordActiveTime(
            Monday10.AddMinutes(30), TimeSpan.FromHours(1), OtherApp);
        var third = engine.RecordActiveTime(
            Monday10.AddMinutes(90), TimeSpan.FromMinutes(10), @"c:/games/GAME.exe");

        Assert.Equal(AppStatus.Normal, first.AppStatus);
        Assert.Equal(TimeSpan.FromMinutes(30), first.Consumed);
        Assert.Equal(TimeSpan.FromMinutes(150), first.Remaining);
        Assert.False(first.IsExhausted);
        Assert.Equal(TimeSpan.FromHours(1), second.Consumed);
        Assert.Equal(TimeSpan.FromMinutes(10), third.Consumed);

        var status = engine.GetStatus(Monday10.AddMinutes(100));
        Assert.Equal(TimeSpan.FromMinutes(100), status.Spent);
        Assert.Equal(TimeSpan.FromMinutes(80), status.Remaining);
        Assert.Equal(2, status.SpentByAppMs.Count);
        Assert.Equal(TimeSpan.FromMinutes(40).TotalMilliseconds, status.SpentByAppMs[NormalizedGame]);
        Assert.Equal(TimeSpan.FromHours(1).TotalMilliseconds, status.SpentByAppMs[@"C:\APPS\OTHER.EXE"]);
        Assert.Equal(status.Spent.TotalMilliseconds, status.SpentByAppMs.Values.Sum());
    }

    [Fact]
    public void Accounting_works_with_millisecond_precision()
    {
        var engine = NewEngine();

        var first = engine.RecordActiveTime(Monday10, TimeSpan.FromMilliseconds(1500), Game);
        var second = engine.RecordActiveTime(
            Monday10.AddMilliseconds(1500), TimeSpan.FromMilliseconds(250), Game);
        var status = engine.GetStatus(Monday10.AddSeconds(2));

        Assert.Equal(TimeSpan.FromMilliseconds(1500), first.Consumed);
        Assert.Equal(TimeSpan.FromMilliseconds(250), second.Consumed);
        Assert.Equal(TimeSpan.FromMilliseconds(1750), status.Spent);
        Assert.Equal(TimeSpan.FromHours(3) - TimeSpan.FromMilliseconds(1750), status.Remaining);
        Assert.Equal(1750d, status.SpentByAppMs[NormalizedGame]);
    }

    [Fact]
    public void Consumption_is_capped_at_remaining_and_never_goes_negative()
    {
        var engine = NewEngine();

        engine.RecordActiveTime(Monday10, TimeSpan.FromHours(2) + TimeSpan.FromMinutes(59) + TimeSpan.FromSeconds(59), Game);
        var exactly = engine.RecordActiveTime(
            Monday10.AddHours(3), TimeSpan.FromSeconds(5), Game);
        var after = engine.RecordActiveTime(
            Monday10.AddHours(3).AddSeconds(5), TimeSpan.FromHours(1), Game);

        Assert.Equal(TimeSpan.FromSeconds(1), exactly.Consumed);
        Assert.Equal(TimeSpan.Zero, exactly.Remaining);
        Assert.True(exactly.IsExhausted);
        Assert.Equal(TimeSpan.Zero, after.Consumed);
        Assert.Equal(TimeSpan.Zero, after.Remaining);
        Assert.True(after.IsExhausted);

        var status = engine.GetStatus(Monday10.AddHours(4));
        Assert.Equal(TimeSpan.FromHours(3), status.Spent);
        Assert.Equal(TimeSpan.Zero, status.Remaining);
        Assert.True(status.IsExhausted);
        Assert.Equal(TimeSpan.FromHours(3).TotalMilliseconds, status.SpentByAppMs[NormalizedGame]);
    }

    [Fact]
    public void Zero_limit_is_exhausted_immediately()
    {
        var engine = NewEngine(settings => settings.SetLimit(DayOfWeek.Monday, 0));

        var status = engine.GetStatus(Monday10);
        var usage = engine.RecordActiveTime(Monday10, TimeSpan.FromSeconds(10), Game);

        Assert.Equal(TimeSpan.Zero, status.Limit);
        Assert.Equal(TimeSpan.Zero, status.Remaining);
        Assert.True(status.IsExhausted);
        Assert.Equal(TimeSpan.Zero, usage.Consumed);
        Assert.True(usage.IsExhausted);

        // Во вторник действует уже другой (обычный) лимит.
        var tuesday = engine.GetStatus(new DateTime(2026, 12, 22, 10, 0, 0));
        Assert.Equal(TimeSpan.FromHours(3), tuesday.Limit);
        Assert.Equal(TimeSpan.FromHours(3), tuesday.Remaining);
        Assert.True(tuesday.DayChanged);
    }

    [Fact]
    public void Unlimited_app_does_not_spend_limit()
    {
        var engine = NewEngine();

        var usage = engine.RecordActiveTime(Monday10, TimeSpan.FromMinutes(45), Explorer);
        var status = engine.GetStatus(Monday10.AddMinutes(45));

        Assert.Equal(AppStatus.Unlimited, usage.AppStatus);
        Assert.Equal(TimeSpan.Zero, usage.Consumed);
        Assert.Equal(TimeSpan.FromHours(3), usage.Remaining);
        Assert.False(usage.IsExhausted);
        Assert.Equal(TimeSpan.Zero, status.Spent);
        Assert.Equal(TimeSpan.FromHours(3), status.Remaining);
        Assert.Empty(status.SpentByAppMs);
    }

    [Fact]
    public void Unlimited_app_keeps_working_when_limit_is_exhausted()
    {
        var engine = NewEngine();
        engine.RecordActiveTime(Monday10, TimeSpan.FromHours(3), Game);

        var usage = engine.RecordActiveTime(Monday10.AddHours(3), TimeSpan.FromMinutes(30), Explorer);

        Assert.Equal(AppStatus.Unlimited, usage.AppStatus);
        Assert.Equal(TimeSpan.Zero, usage.Consumed);
        Assert.True(usage.IsExhausted);
        Assert.Equal(TimeSpan.Zero, usage.Remaining);
        Assert.Equal(TimeSpan.FromHours(3), engine.GetStatus(Monday10.AddHours(4)).Spent);
    }

    [Fact]
    public void Unlimited_app_still_advances_logical_day()
    {
        var engine = NewEngine();
        engine.RecordActiveTime(Monday10, TimeSpan.FromHours(1), Game);

        var usage = engine.RecordActiveTime(
            new DateTime(2026, 12, 22, 4, 0, 0), TimeSpan.FromMinutes(5), Explorer);

        Assert.True(usage.DayChanged);
        Assert.Equal(new DateOnly(2026, 12, 22), usage.LogicalDay);
        var status = engine.GetStatus(new DateTime(2026, 12, 22, 4, 0, 0));
        Assert.Equal(TimeSpan.Zero, status.Spent);
        Assert.Equal(TimeSpan.FromHours(3), status.Remaining);
        Assert.Empty(status.SpentByAppMs);
    }

    [Fact]
    public void Forbidden_app_does_not_spend_limit()
    {
        var engine = NewEngine(settings =>
            settings.AppRules.Add(AppRule.CreatePath(Game, AppStatus.Forbidden)));

        var usage = engine.RecordActiveTime(Monday10, TimeSpan.FromMinutes(30), Game);
        var status = engine.GetStatus(Monday10.AddMinutes(30));

        Assert.Equal(AppStatus.Forbidden, usage.AppStatus);
        Assert.Equal(TimeSpan.Zero, usage.Consumed);
        Assert.Equal(TimeSpan.FromHours(3), usage.Remaining);
        Assert.False(usage.IsExhausted);
        Assert.Equal(TimeSpan.Zero, status.Spent);
        Assert.Empty(status.SpentByAppMs);
    }

    [Fact]
    public void Forbidden_rule_overrides_default_unlimited_in_engine()
    {
        var engine = NewEngine(settings =>
            settings.AppRules.Add(AppRule.CreatePath(Explorer, AppStatus.Forbidden)));

        var usage = engine.RecordActiveTime(Monday10, TimeSpan.FromMinutes(10), Explorer);

        Assert.Equal(AppStatus.Forbidden, usage.AppStatus);
        Assert.Equal(TimeSpan.Zero, usage.Consumed);
        Assert.Equal(TimeSpan.Zero, engine.GetStatus(Monday10).Spent);
    }

    [Fact]
    public void Midnight_without_reset_stays_in_previous_logical_day()
    {
        var engine = NewEngine();

        var beforeMidnight = engine.RecordActiveTime(
            new DateTime(2026, 12, 21, 23, 59, 0), TimeSpan.FromMinutes(1), Game);
        var afterMidnight = engine.RecordActiveTime(
            new DateTime(2026, 12, 22, 0, 1, 0), TimeSpan.FromMinutes(2), Game);

        Assert.False(beforeMidnight.DayChanged);
        Assert.False(afterMidnight.DayChanged);
        Assert.Equal(new DateOnly(2026, 12, 21), afterMidnight.LogicalDay);
        Assert.Equal(TimeSpan.FromMinutes(3), engine.GetStatus(new DateTime(2026, 12, 22, 0, 1, 0)).Spent);
    }

    [Fact]
    public void Reset_at_0400_switches_day_limit_and_clears_per_app_stats()
    {
        var engine = NewEngine(settings =>
        {
            settings.SetLimit(DayOfWeek.Monday, 120);
            settings.SetLimit(DayOfWeek.Tuesday, 60);
        });

        var monday = new DateTime(2026, 12, 21, 23, 0, 0);
        var r1 = engine.RecordActiveTime(monday, TimeSpan.FromMinutes(110), Game);
        Assert.Equal(new DateOnly(2026, 12, 21), r1.LogicalDay);
        Assert.Equal(TimeSpan.FromMinutes(10), r1.Remaining);

        var tuesday0330 = new DateTime(2026, 12, 22, 3, 30, 0);
        var r2 = engine.RecordActiveTime(tuesday0330, TimeSpan.FromMinutes(15), Game);
        Assert.False(r2.DayChanged);
        Assert.Equal(new DateOnly(2026, 12, 21), r2.LogicalDay);
        Assert.Equal(TimeSpan.FromMinutes(10), r2.Consumed);
        Assert.Equal(TimeSpan.Zero, r2.Remaining);
        Assert.True(r2.IsExhausted);

        var tuesday0400 = new DateTime(2026, 12, 22, 4, 0, 0);
        var status = engine.GetStatus(tuesday0400);
        Assert.True(status.DayChanged);
        Assert.Equal(new DateOnly(2026, 12, 22), status.LogicalDay);
        Assert.Equal(TimeSpan.FromMinutes(60), status.Limit);
        Assert.Equal(TimeSpan.Zero, status.Spent);
        Assert.Equal(TimeSpan.FromMinutes(60), status.Remaining);
        Assert.False(status.IsExhausted);
        Assert.Empty(status.SpentByAppMs);

        var r3 = engine.RecordActiveTime(tuesday0400.AddMinutes(1), TimeSpan.FromMinutes(10), Game);
        Assert.False(r3.DayChanged);
        Assert.Equal(TimeSpan.FromMinutes(10), r3.Consumed);
        Assert.Equal(TimeSpan.FromMinutes(50), r3.Remaining);
    }

    [Fact]
    public void Before_reset_uses_previous_weekday_limit_not_calendar_day_limit()
    {
        var engine = NewEngine(settings =>
        {
            settings.SetLimit(DayOfWeek.Monday, 60);
            settings.SetLimit(DayOfWeek.Tuesday, 120);
        });

        // Вторник 03:30 — это ещё логический понедельник.
        var beforeReset = engine.RecordActiveTime(
            new DateTime(2026, 12, 22, 3, 30, 0), TimeSpan.FromMinutes(90), Game);

        Assert.Equal(new DateOnly(2026, 12, 21), beforeReset.LogicalDay);
        Assert.Equal(TimeSpan.FromMinutes(60), beforeReset.Consumed);
        Assert.Equal(TimeSpan.Zero, beforeReset.Remaining);
        Assert.True(beforeReset.IsExhausted);

        // Вторник 04:30 — логический вторник с лимитом 120 минут.
        var status = engine.GetStatus(new DateTime(2026, 12, 22, 4, 30, 0));
        Assert.Equal(new DateOnly(2026, 12, 22), status.LogicalDay);
        Assert.Equal(TimeSpan.FromMinutes(120), status.Limit);
        Assert.Equal(TimeSpan.Zero, status.Spent);
        Assert.Equal(TimeSpan.FromMinutes(120), status.Remaining);
    }

    [Fact]
    public void Changing_limit_applies_immediately_without_resetting_spent()
    {
        var settings = TimeGuardSettings.CreateDefault();
        var engine = new TimeGuardEngine(settings);
        engine.RecordActiveTime(Monday10, TimeSpan.FromMinutes(90), Game);

        settings.SetLimit(DayOfWeek.Monday, 60);
        engine.UpdateSettings(settings);
        var lowered = engine.GetStatus(Monday10.AddMinutes(1));
        Assert.Equal(TimeSpan.FromMinutes(60), lowered.Limit);
        Assert.Equal(TimeSpan.FromMinutes(90), lowered.Spent);
        Assert.Equal(TimeSpan.Zero, lowered.Remaining);
        Assert.True(lowered.IsExhausted);

        var blocked = engine.RecordActiveTime(Monday10.AddMinutes(2), TimeSpan.FromMinutes(5), Game);
        Assert.Equal(TimeSpan.Zero, blocked.Consumed);
        Assert.Equal(TimeSpan.FromMinutes(90), engine.GetStatus(Monday10.AddMinutes(2)).Spent);

        settings.SetLimit(DayOfWeek.Monday, 120);
        engine.UpdateSettings(settings);
        var raised = engine.GetStatus(Monday10.AddMinutes(2));
        Assert.Equal(TimeSpan.FromMinutes(30), raised.Remaining);
        Assert.False(raised.IsExhausted);

        var continued = engine.RecordActiveTime(Monday10.AddMinutes(3), TimeSpan.FromMinutes(20), Game);
        Assert.Equal(TimeSpan.FromMinutes(20), continued.Consumed);
        Assert.Equal(TimeSpan.FromMinutes(10), continued.Remaining);

        // Изменение лимита другого дня не влияет на текущий логический день.
        settings.SetLimit(DayOfWeek.Tuesday, 30);
        engine.UpdateSettings(settings);
        Assert.Equal(TimeSpan.FromMinutes(120), engine.GetStatus(Monday10.AddMinutes(4)).Limit);
    }

    [Fact]
    public void Updating_rules_keeps_state_and_changes_classification()
    {
        var settings = TimeGuardSettings.CreateDefault();
        var engine = new TimeGuardEngine(settings);
        engine.RecordActiveTime(Monday10, TimeSpan.FromHours(1), Game);

        var updated = TimeGuardSettings.CreateDefault();
        updated.AppRules.Add(AppRule.CreatePath(Game, AppStatus.Forbidden));
        engine.UpdateSettings(updated);

        var usage = engine.RecordActiveTime(Monday10.AddMinutes(1), TimeSpan.FromMinutes(10), Game);
        Assert.Equal(AppStatus.Forbidden, usage.AppStatus);
        Assert.Equal(TimeSpan.Zero, usage.Consumed);
        Assert.Equal(TimeSpan.FromHours(1), engine.GetStatus(Monday10.AddMinutes(1)).Spent);
    }

    [Fact]
    public void Clock_rollback_keeps_spent_and_remaining_non_negative()
    {
        var engine = NewEngine();
        engine.RecordActiveTime(Monday10, TimeSpan.FromMinutes(60), Game);
        var at1100 = engine.GetStatus(Monday10.AddHours(1));
        Assert.Equal(TimeSpan.FromMinutes(60), at1100.Spent);

        // Перевод часов назад внутри того же дня.
        var rolledBack = engine.GetStatus(new DateTime(2026, 12, 21, 9, 0, 0));
        Assert.True(rolledBack.ClockRollbackDetected);
        Assert.False(rolledBack.DayChanged);
        Assert.Equal(new DateOnly(2026, 12, 21), rolledBack.LogicalDay);
        Assert.Equal(TimeSpan.FromMinutes(60), rolledBack.Spent);
        Assert.Equal(TimeSpan.FromMinutes(120), rolledBack.Remaining);

        var afterRollback = engine.RecordActiveTime(
            new DateTime(2026, 12, 21, 9, 5, 0), TimeSpan.FromMinutes(30), Game);
        Assert.Equal(TimeSpan.FromMinutes(30), afterRollback.Consumed);
        Assert.Equal(TimeSpan.FromMinutes(90), afterRollback.Remaining);
        Assert.True(afterRollback.ClockRollbackDetected);
        Assert.False(afterRollback.DayChanged);

        // Перевод часов на предыдущий день не должен обнулять расход.
        var previousDay = engine.GetStatus(new DateTime(2026, 12, 20, 12, 0, 0));
        Assert.True(previousDay.ClockRollbackDetected);
        Assert.False(previousDay.DayChanged);
        Assert.Equal(new DateOnly(2026, 12, 21), previousDay.LogicalDay);
        Assert.Equal(TimeSpan.FromMinutes(90), previousDay.Spent);
        Assert.Equal(TimeSpan.FromMinutes(90), previousDay.Remaining);

        var usagePreviousDay = engine.RecordActiveTime(
            new DateTime(2026, 12, 20, 12, 5, 0), TimeSpan.FromMinutes(16), Game);
        Assert.Equal(TimeSpan.FromMinutes(16), usagePreviousDay.Consumed);
        Assert.Equal(TimeSpan.FromMinutes(74), usagePreviousDay.Remaining);
        Assert.Equal(new DateOnly(2026, 12, 21), usagePreviousDay.LogicalDay);

        // Часы догнали прежнее время — расход и день те же.
        var caughtUp = engine.GetStatus(new DateTime(2026, 12, 21, 12, 0, 0));
        Assert.False(caughtUp.DayChanged);
        Assert.Equal(new DateOnly(2026, 12, 21), caughtUp.LogicalDay);
        Assert.Equal(TimeSpan.FromMinutes(106), caughtUp.Spent);
        Assert.Equal(TimeSpan.FromMinutes(74), caughtUp.Remaining);

        // Следующий логический день всё же наступает по расписанию.
        var nextDay = engine.GetStatus(new DateTime(2026, 12, 22, 4, 0, 0));
        Assert.True(nextDay.DayChanged);
        Assert.Equal(new DateOnly(2026, 12, 22), nextDay.LogicalDay);
        Assert.Equal(TimeSpan.Zero, nextDay.Spent);
        Assert.Equal(TimeSpan.FromHours(3), nextDay.Remaining);
        Assert.False(nextDay.ClockRollbackDetected);
    }

    [Fact]
    public void Clock_rollback_after_exhaustion_keeps_remaining_at_zero()
    {
        var engine = NewEngine();
        engine.RecordActiveTime(Monday10, TimeSpan.FromHours(5), Game);

        var status = engine.GetStatus(new DateTime(2026, 12, 20, 10, 0, 0));
        var usage = engine.RecordActiveTime(
            new DateTime(2026, 12, 20, 10, 1, 0), TimeSpan.FromMinutes(10), Game);

        Assert.True(status.ClockRollbackDetected);
        Assert.Equal(new DateOnly(2026, 12, 21), status.LogicalDay);
        Assert.Equal(TimeSpan.FromHours(3), status.Spent);
        Assert.Equal(TimeSpan.Zero, status.Remaining);
        Assert.True(status.IsExhausted);
        Assert.Equal(TimeSpan.Zero, usage.Consumed);
        Assert.Equal(TimeSpan.Zero, usage.Remaining);
        Assert.True(usage.IsExhausted);
        Assert.False(usage.Remaining < TimeSpan.Zero);
    }

    [Fact]
    public void Forward_jump_within_same_logical_day_keeps_spent()
    {
        var engine = NewEngine();
        engine.RecordActiveTime(Monday10, TimeSpan.FromMinutes(30), Game);

        var jumped = engine.GetStatus(new DateTime(2026, 12, 21, 20, 0, 0));

        Assert.False(jumped.DayChanged);
        Assert.False(jumped.ClockRollbackDetected);
        Assert.Equal(new DateOnly(2026, 12, 21), jumped.LogicalDay);
        Assert.Equal(TimeSpan.FromMinutes(30), jumped.Spent);
        Assert.Equal(TimeSpan.FromMinutes(150), jumped.Remaining);

        // Возврат назад после скачка вперёд — уже откат.
        var back = engine.GetStatus(new DateTime(2026, 12, 21, 15, 0, 0));
        Assert.True(back.ClockRollbackDetected);
        Assert.Equal(TimeSpan.FromMinutes(30), back.Spent);
        Assert.Equal(TimeSpan.FromMinutes(150), back.Remaining);
    }

    [Fact]
    public void Forward_jump_to_next_day_resets_day()
    {
        var engine = NewEngine();
        engine.RecordActiveTime(Monday10, TimeSpan.FromHours(1), Game);

        var tuesday = new DateTime(2026, 12, 22, 10, 0, 0);
        var usage = engine.RecordActiveTime(tuesday, TimeSpan.FromMinutes(10), Game);

        Assert.True(usage.DayChanged);
        Assert.Equal(new DateOnly(2026, 12, 22), usage.LogicalDay);
        Assert.Equal(TimeSpan.FromMinutes(10), usage.Consumed);
        Assert.Equal(TimeSpan.FromMinutes(170), usage.Remaining);

        var status = engine.GetStatus(tuesday);
        Assert.Equal(TimeSpan.FromMinutes(10), status.Spent);
        Assert.Single(status.SpentByAppMs);
        Assert.Equal(TimeSpan.FromMinutes(10).TotalMilliseconds, status.SpentByAppMs[NormalizedGame]);

        // Прыжок сразу через несколько дней тоже даёт новый день.
        var friday = engine.GetStatus(new DateTime(2026, 12, 25, 12, 0, 0));
        Assert.True(friday.DayChanged);
        Assert.Equal(new DateOnly(2026, 12, 25), friday.LogicalDay);
        Assert.Equal(TimeSpan.Zero, friday.Spent);
        Assert.Equal(TimeSpan.FromHours(3), friday.Remaining);
    }

    [Fact]
    public void Rollback_after_forward_jump_does_not_restore_old_day()
    {
        var engine = NewEngine();
        engine.RecordActiveTime(Monday10, TimeSpan.FromHours(1), Game);

        var tuesday = new DateTime(2026, 12, 22, 10, 0, 0);
        Assert.True(engine.GetStatus(tuesday).DayChanged);

        var backToMonday = engine.GetStatus(new DateTime(2026, 12, 21, 12, 0, 0));
        Assert.True(backToMonday.ClockRollbackDetected);
        Assert.False(backToMonday.DayChanged);
        Assert.Equal(new DateOnly(2026, 12, 22), backToMonday.LogicalDay);
        Assert.Equal(TimeSpan.Zero, backToMonday.Spent);

        var usage = engine.RecordActiveTime(
            new DateTime(2026, 12, 21, 12, 1, 0), TimeSpan.FromMinutes(5), Game);
        Assert.Equal(new DateOnly(2026, 12, 22), usage.LogicalDay);
        Assert.False(usage.DayChanged);
        Assert.Equal(TimeSpan.FromMinutes(5), usage.Consumed);
    }

    [Fact]
    public void Restart_restores_spent_per_app_stats_and_rollback_protection()
    {
        var engine1 = NewEngine();
        engine1.RecordActiveTime(Monday10, TimeSpan.FromMinutes(45), Game);
        var settingsJson = TimeGuardJson.SerializeSettings(engine1.Settings);
        var stateJson = TimeGuardJson.SerializeState(engine1.State);

        var engine2 = new TimeGuardEngine(
            TimeGuardJson.DeserializeSettings(settingsJson),
            TimeGuardJson.DeserializeState(stateJson));
        var restored = engine2.GetStatus(Monday10.AddHours(1));
        Assert.Equal(TimeSpan.FromMinutes(45), restored.Spent);
        Assert.Equal(TimeSpan.FromMinutes(135), restored.Remaining);
        Assert.Equal(2_700_000, restored.SpentByAppMs[NormalizedGame]);

        var continued = engine2.RecordActiveTime(Monday10.AddHours(1), TimeSpan.FromMinutes(15), Game);
        Assert.Equal(TimeSpan.FromMinutes(15), continued.Consumed);
        Assert.Equal(TimeSpan.FromMinutes(120), continued.Remaining);
        Assert.Equal(TimeSpan.FromHours(1), engine2.GetStatus(Monday10.AddHours(1)).Spent);

        // Второй перезапуск: защита от отката часов тоже сохраняется.
        var stateJson2 = TimeGuardJson.SerializeState(engine2.State);
        var engine3 = new TimeGuardEngine(
            TimeGuardSettings.CreateDefault(),
            TimeGuardJson.DeserializeState(stateJson2));
        var rollback = engine3.GetStatus(new DateTime(2026, 12, 21, 9, 0, 0));
        Assert.True(rollback.ClockRollbackDetected);
        Assert.Equal(new DateOnly(2026, 12, 21), rollback.LogicalDay);
        Assert.Equal(TimeSpan.FromHours(1), rollback.Spent);
        Assert.Equal(TimeSpan.FromHours(2), rollback.Remaining);
    }

    [Fact]
    public void State_can_be_loaded_into_new_engine_after_day_reset()
    {
        var engine = NewEngine();
        engine.RecordActiveTime(Monday10, TimeSpan.FromHours(2), Game);
        var state = TimeGuardJson.DeserializeState(TimeGuardJson.SerializeState(engine.State));

        var tuesday = new DateTime(2026, 12, 22, 4, 0, 0);
        var reloaded = new TimeGuardEngine(TimeGuardSettings.CreateDefault(), state);
        var status = reloaded.GetStatus(tuesday);

        Assert.True(status.DayChanged);
        Assert.Equal(new DateOnly(2026, 12, 22), status.LogicalDay);
        Assert.Equal(TimeSpan.Zero, status.Spent);
        Assert.Equal(TimeSpan.FromHours(3), status.Remaining);
    }

    [Fact]
    public void Negative_elapsed_and_blank_path_are_rejected()
    {
        var engine = NewEngine();

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            engine.RecordActiveTime(Monday10, TimeSpan.FromSeconds(-1), Game));
        Assert.ThrowsAny<ArgumentException>(() =>
            engine.RecordActiveTime(Monday10, TimeSpan.FromSeconds(1), " "));

        // Ошибочный вызов не должен сдвигать наблюдённое время и состояние дня.
        var engine2 = NewEngine();
        engine2.RecordActiveTime(Monday10, TimeSpan.FromMinutes(10), Game);
        Assert.ThrowsAny<ArgumentException>(() =>
            engine2.RecordActiveTime(Monday10.AddHours(1), TimeSpan.FromSeconds(1), "relative.exe"));
        var status = engine2.GetStatus(Monday10);
        Assert.False(status.ClockRollbackDetected);
        Assert.Equal(TimeSpan.FromMinutes(10), status.Spent);
    }

    [Fact]
    public void Invalid_settings_and_state_are_rejected_by_constructor()
    {
        Assert.Throws<ArgumentNullException>(() => new TimeGuardEngine(null!));

        var invalidSettings = TimeGuardSettings.CreateDefault();
        invalidSettings.DailyLimitMinutes[DayOfWeek.Monday] = 2000;
        Assert.Throws<ArgumentOutOfRangeException>(() => new TimeGuardEngine(invalidSettings));

        var invalidState = new TimeGuardState { Version = 99 };
        Assert.Throws<InvalidDataException>(() =>
            new TimeGuardEngine(TimeGuardSettings.CreateDefault(), invalidState));
    }

    [Fact]
    public void GrantExtraTime_adds_bonus_to_limit_and_remaining()
    {
        var engine = NewEngine(settings => settings.SetLimit(DayOfWeek.Monday, 60));
        engine.RecordActiveTime(Monday10, TimeSpan.FromMinutes(50), Game);

        var granted = engine.GrantExtraTime(Monday10.AddMinutes(50), TimeSpan.FromMinutes(15));

        Assert.Equal(TimeSpan.FromMinutes(15), granted.Bonus);
        Assert.Equal(TimeSpan.FromMinutes(75), granted.Limit);
        Assert.Equal(TimeSpan.FromMinutes(50), granted.Spent);
        Assert.Equal(TimeSpan.FromMinutes(25), granted.Remaining);
        Assert.False(granted.IsExhausted);
        Assert.Equal(900_000, engine.State.BonusMs);
        Assert.Equal(3_000_000, engine.State.SpentMs);
    }

    [Fact]
    public void Bonus_extends_consumption_after_daily_limit_was_exhausted()
    {
        var engine = NewEngine(settings => settings.SetLimit(DayOfWeek.Monday, 30));
        engine.RecordActiveTime(Monday10, TimeSpan.FromMinutes(30), Game);
        Assert.True(engine.GetStatus(Monday10).IsExhausted);

        var granted = engine.GrantExtraTime(Monday10.AddMinutes(30), TimeSpan.FromMinutes(15));
        var usage = engine.RecordActiveTime(
            Monday10.AddMinutes(31), TimeSpan.FromMinutes(20), Game);

        Assert.Equal(TimeSpan.FromMinutes(15), granted.Remaining);
        Assert.Equal(TimeSpan.FromMinutes(15), usage.Consumed);
        Assert.Equal(TimeSpan.Zero, usage.Remaining);
        Assert.True(usage.IsExhausted);
        Assert.Equal(45 * 60_000L, engine.State.SpentMs);
    }

    [Fact]
    public void Bonus_resets_on_new_logical_day()
    {
        var engine = NewEngine();
        engine.GrantExtraTime(Monday10, TimeSpan.FromMinutes(15));
        Assert.Equal(TimeSpan.FromMinutes(15), engine.GetStatus(Monday10).Bonus);

        var tuesday = engine.GetStatus(new DateTime(2026, 12, 22, 4, 0, 0));

        Assert.Equal(TimeSpan.Zero, tuesday.Bonus);
        Assert.Equal(TimeSpan.FromHours(3), tuesday.Limit);
        Assert.Equal(0, engine.State.BonusMs);
    }

    [Fact]
    public void Bonus_survives_settings_update_and_state_roundtrip()
    {
        var engine = NewEngine(settings => settings.SetLimit(DayOfWeek.Monday, 60));
        engine.GrantExtraTime(Monday10, TimeSpan.FromMinutes(15));

        var updated = TimeGuardSettings.CreateDefault();
        updated.SetLimit(DayOfWeek.Monday, 90);
        engine.UpdateSettings(updated);

        var status = engine.GetStatus(Monday10);
        Assert.Equal(TimeSpan.FromMinutes(15), status.Bonus);
        Assert.Equal(TimeSpan.FromMinutes(105), status.Limit);

        var json = TimeGuardJson.SerializeState(engine.State);
        var restoredState = TimeGuardJson.DeserializeState(json);
        var restored = new TimeGuardEngine(updated, restoredState);
        var restoredStatus = restored.GetStatus(Monday10);

        Assert.Equal(900_000, restoredState.BonusMs);
        Assert.Equal(TimeSpan.FromMinutes(15), restoredStatus.Bonus);
        Assert.Equal(TimeSpan.FromMinutes(105), restoredStatus.Limit);
    }

    [Fact]
    public void GrantExtraTime_validates_amount()
    {
        var engine = NewEngine();

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            engine.GrantExtraTime(Monday10, TimeSpan.Zero));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            engine.GrantExtraTime(Monday10, TimeSpan.FromMinutes(-1)));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            engine.GrantExtraTime(Monday10, TimeSpan.FromTicks(1)));

        engine.GrantExtraTime(Monday10, TimeSpan.FromHours(24));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            engine.GrantExtraTime(Monday10, TimeSpan.FromMilliseconds(1)));
    }
}
