namespace TimeGuard.Core.Tests;

public class ControlOverrideTests
{
    private static readonly DateTime Monday10 = new(2026, 12, 21, 10, 0, 0);
    private const string Game = @"C:\Games\game.exe";

    private static TimeGuardEngine NewEngine() => new(TimeGuardSettings.CreateDefault());

    [Fact]
    public void BonusDay_lifts_limit_until_reset_and_is_recorded_in_history()
    {
        var engine = NewEngine();
        engine.RecordActiveTime(Monday10, TimeSpan.FromHours(3), Game);
        Assert.True(engine.GetStatus(Monday10.AddHours(3)).IsExhausted);

        var granted = engine.GrantBonusDay(Monday10.AddHours(4));

        Assert.True(granted.IsBonusDay);
        Assert.False(granted.IsExhausted);
        Assert.Equal(TimeSpan.FromHours(24), granted.Limit);
        Assert.Equal(TimeSpan.FromHours(24) - TimeSpan.FromHours(3), granted.Remaining);
        Assert.Equal(new DateTime(2026, 12, 22, 4, 0, 0), granted.ControlOverrideExpiresLocal);

        var consumed = engine.RecordActiveTime(
            Monday10.AddHours(4),
            TimeSpan.FromMinutes(30),
            Game);
        Assert.Equal(TimeSpan.FromMinutes(30), consumed.Consumed);
        Assert.False(consumed.IsExhausted);

        var nextDay = engine.GetStatus(new DateTime(2026, 12, 22, 4, 1, 0));
        Assert.Equal(new DateOnly(2026, 12, 22), nextDay.LogicalDay);
        Assert.False(nextDay.HasControlOverride);
        Assert.False(nextDay.IsBonusDay);
        Assert.Equal(TimeSpan.FromHours(3), nextDay.Limit);
        Assert.Equal(TimeSpan.Zero, nextDay.Spent);

        var history = Assert.Single(engine.State.History);
        Assert.Equal("2026-12-21", history.LogicalDay);
        Assert.True(history.BonusDay);
        Assert.Equal((long)TimeSpan.FromHours(24).TotalMilliseconds, history.LimitMs);
        Assert.Equal((long)TimeSpan.FromHours(3.5).TotalMilliseconds, history.SpentMs);
        Assert.Equal(0, history.PausedMs);
    }

    [Fact]
    public void Pause_stops_consumption_accumulates_paused_time_and_expires_automatically()
    {
        var engine = NewEngine();

        var paused = engine.GrantControlPause(Monday10, TimeSpan.FromHours(2));
        Assert.True(paused.IsControlPaused);
        Assert.Equal(Monday10.AddHours(2), paused.ControlOverrideExpiresLocal);

        var duringPause = engine.RecordActiveTime(
            Monday10.AddMinutes(5),
            TimeSpan.FromMinutes(5),
            Game);
        Assert.Equal(TimeSpan.Zero, duringPause.Consumed);
        Assert.Equal(TimeSpan.Zero, engine.GetStatus(Monday10.AddMinutes(5)).Spent);
        Assert.False(duringPause.IsExhausted);

        var counted = engine.RecordPausedTime(
            Monday10.AddMinutes(5),
            TimeSpan.FromMinutes(5));
        Assert.Equal(TimeSpan.FromMinutes(5), counted.Paused);

        var afterExpiry = engine.GetStatus(Monday10.AddHours(2));
        Assert.False(afterExpiry.HasControlOverride);
        Assert.Equal(TimeSpan.FromMinutes(5), afterExpiry.Paused);

        var resumed = engine.RecordActiveTime(
            Monday10.AddHours(2),
            TimeSpan.FromMinutes(1),
            Game);
        Assert.Equal(TimeSpan.FromMinutes(1), resumed.Consumed);
        Assert.Equal(TimeSpan.FromMinutes(1), engine.GetStatus(Monday10.AddHours(2)).Spent);
    }

    [Fact]
    public void Pause_survives_day_reset_and_keeps_previous_day_history()
    {
        var engine = NewEngine();
        engine.GrantControlPause(new DateTime(2026, 12, 21, 20, 0, 0), TimeSpan.FromHours(12));
        engine.RecordPausedTime(new DateTime(2026, 12, 21, 20, 0, 0), TimeSpan.FromHours(3));

        var afterReset = engine.GetStatus(new DateTime(2026, 12, 22, 4, 1, 0));

        Assert.Equal(new DateOnly(2026, 12, 22), afterReset.LogicalDay);
        Assert.True(afterReset.IsControlPaused);
        Assert.Equal(TimeSpan.Zero, afterReset.Paused);
        var history = Assert.Single(engine.State.History);
        Assert.Equal("2026-12-21", history.LogicalDay);
        Assert.Equal((long)TimeSpan.FromHours(3).TotalMilliseconds, history.PausedMs);

        var expired = engine.GetStatus(new DateTime(2026, 12, 22, 8, 0, 0));
        Assert.False(expired.IsControlPaused);
        Assert.True(expired.HasControlOverride == false);
    }

    [Fact]
    public void Cancel_removes_override_and_new_override_replaces_previous()
    {
        var engine = NewEngine();
        engine.GrantBonusDay(Monday10);
        var pause = engine.GrantControlPause(Monday10.AddMinutes(5), TimeSpan.FromHours(1));
        Assert.True(pause.IsControlPaused);
        Assert.Equal(ControlOverrideKind.Pause, pause.ControlOverride);

        var cancelled = engine.CancelControlOverride(Monday10.AddMinutes(10));
        Assert.False(cancelled.HasControlOverride);
        Assert.True(engine.State.BonusDayGranted);
    }

    [Fact]
    public void Pause_duration_is_validated()
    {
        var engine = NewEngine();

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            engine.GrantControlPause(Monday10, TimeSpan.Zero));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            engine.GrantControlPause(
                Monday10,
                TimeSpan.FromHours(ControlOverrideRules.MaxPauseHours) + TimeSpan.FromMinutes(1)));
        Assert.False(engine.GetStatus(Monday10).HasControlOverride);
    }

    [Fact]
    public void Status_and_history_roundtrip_through_json()
    {
        var engine = NewEngine();
        engine.GrantControlPause(Monday10, TimeSpan.FromHours(1));
        engine.RecordPausedTime(Monday10, TimeSpan.FromMinutes(10));

        var json = TimeGuardJson.SerializeState(engine.State);
        Assert.Contains("\"controlOverride\": \"Pause\"", json);
        var loaded = TimeGuardJson.DeserializeState(json);

        Assert.Equal(ControlOverrideKind.Pause, loaded.ControlOverride);
        Assert.Equal(Monday10.AddHours(1), loaded.ControlOverrideExpiresLocal);
        Assert.Equal(10 * 60_000, loaded.PausedMs);
        loaded.Validate();
    }

    [Fact]
    public void Invalid_pause_state_is_rejected()
    {
        var state = new TimeGuardState
        {
            LogicalDay = "2026-12-21",
            ControlOverride = ControlOverrideKind.Pause,
            ControlOverrideStartedLocal = Monday10,
            ControlOverrideExpiresLocal = Monday10,
        };

        Assert.Throws<InvalidDataException>(() => state.Validate());

        var negative = new TimeGuardState
        {
            LogicalDay = "2026-12-21",
            PausedMs = -1,
        };
        Assert.Throws<InvalidDataException>(() => negative.Validate());

        var missingBonusFlag = new TimeGuardState
        {
            LogicalDay = "2026-12-21",
            ControlOverride = ControlOverrideKind.BonusDay,
            ControlOverrideStartedLocal = Monday10,
            ControlOverrideExpiresLocal = Monday10.AddHours(18),
        };
        Assert.Throws<InvalidDataException>(() => missingBonusFlag.Validate());
    }

    [Fact]
    public void Statistics_include_bonus_day_and_paused_time()
    {
        var engine = NewEngine();
        engine.GrantControlPause(Monday10, TimeSpan.FromHours(1));
        engine.RecordPausedTime(Monday10, TimeSpan.FromMinutes(15));
        engine.CancelControlOverride(Monday10.AddMinutes(15));
        engine.GrantBonusDay(Monday10.AddMinutes(15));
        engine.RecordActiveTime(Monday10.AddMinutes(15), TimeSpan.FromMinutes(5), Game);

        var today = engine.GetUsageStatistics(Monday10.AddMinutes(20), 1).TodaySummary;
        Assert.True(today.BonusDay);
        Assert.Equal(15 * 60_000, today.PausedMs);
        Assert.Equal((long)TimeSpan.FromHours(24).TotalMilliseconds, today.LimitMs);
    }
}
