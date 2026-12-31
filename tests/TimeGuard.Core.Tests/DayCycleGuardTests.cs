namespace TimeGuard.Core.Tests;

public class DayCycleGuardTests
{
    private const int ResetHour = 4;
    private static readonly DateTime Monday10 = new(2026, 12, 21, 10, 0, 0);
    private static readonly DateTime Monday11 = new(2026, 12, 21, 11, 0, 0);

    [Fact]
    public void Empty_state_initializes_day_and_requests_reset()
    {
        var decision = DayCycleGuard.Evaluate("", default, false, Monday10, ResetHour);

        Assert.Equal(DayCycleAction.Initialized, decision.Action);
        Assert.Equal(new DateOnly(2026, 12, 21), decision.LogicalDay);
        Assert.Equal(Monday10, decision.LastObservedLocal);
        Assert.False(decision.ClockRollbackDetected);
        Assert.True(decision.ResetUsage);
    }

    [Fact]
    public void Same_day_later_updates_last_observed_without_reset()
    {
        var localNow = new DateTime(2026, 12, 21, 12, 0, 0);
        var decision = DayCycleGuard.Evaluate("2026-12-21", Monday10, false, localNow, ResetHour);

        Assert.Equal(DayCycleAction.Unchanged, decision.Action);
        Assert.Equal(new DateOnly(2026, 12, 21), decision.LogicalDay);
        Assert.Equal(localNow, decision.LastObservedLocal);
        Assert.False(decision.ClockRollbackDetected);
        Assert.False(decision.ResetUsage);
    }

    [Fact]
    public void Same_day_preserves_rollback_flag()
    {
        var decision = DayCycleGuard.Evaluate(
            "2026-12-21", Monday10, true, Monday10.AddHours(1), ResetHour);

        Assert.Equal(DayCycleAction.Unchanged, decision.Action);
        Assert.True(decision.ClockRollbackDetected);
        Assert.False(decision.ResetUsage);
    }

    [Fact]
    public void Before_reset_stays_in_previous_logical_day()
    {
        var localNow = new DateTime(2026, 12, 22, 3, 0, 0);
        var decision = DayCycleGuard.Evaluate(
            "2026-12-21", new DateTime(2026, 12, 21, 23, 0, 0), false, localNow, ResetHour);

        Assert.Equal(DayCycleAction.Unchanged, decision.Action);
        Assert.Equal(new DateOnly(2026, 12, 21), decision.LogicalDay);
        Assert.Equal(localNow, decision.LastObservedLocal);
        Assert.False(decision.ResetUsage);
    }

    [Fact]
    public void At_reset_starts_new_day_and_resets_usage()
    {
        var localNow = new DateTime(2026, 12, 22, 4, 0, 0);
        var decision = DayCycleGuard.Evaluate(
            "2026-12-21", new DateTime(2026, 12, 22, 3, 59, 0), true, localNow, ResetHour);

        Assert.Equal(DayCycleAction.DayChanged, decision.Action);
        Assert.Equal(new DateOnly(2026, 12, 22), decision.LogicalDay);
        Assert.Equal(localNow, decision.LastObservedLocal);
        Assert.False(decision.ClockRollbackDetected);
        Assert.True(decision.ResetUsage);
    }

    [Fact]
    public void Forward_jump_to_next_day_starts_new_day()
    {
        var decision = DayCycleGuard.Evaluate(
            "2026-12-21", Monday10, false, new DateTime(2026, 12, 24, 15, 0, 0), ResetHour);

        Assert.Equal(DayCycleAction.DayChanged, decision.Action);
        Assert.Equal(new DateOnly(2026, 12, 24), decision.LogicalDay);
        Assert.False(decision.ClockRollbackDetected);
        Assert.True(decision.ResetUsage);
    }

    [Fact]
    public void Clock_rollback_keeps_current_day_and_last_observed()
    {
        var decision = DayCycleGuard.Evaluate(
            "2026-12-21", Monday11, false, new DateTime(2026, 12, 21, 9, 0, 0), ResetHour);

        Assert.Equal(DayCycleAction.Rollback, decision.Action);
        Assert.Equal(new DateOnly(2026, 12, 21), decision.LogicalDay);
        Assert.Equal(Monday11, decision.LastObservedLocal);
        Assert.True(decision.ClockRollbackDetected);
        Assert.False(decision.ResetUsage);
    }

    [Fact]
    public void Clock_rollback_to_previous_day_keeps_current_logical_day()
    {
        var decision = DayCycleGuard.Evaluate(
            "2026-12-21", Monday11, false, new DateTime(2026, 12, 20, 12, 0, 0), ResetHour);

        Assert.Equal(DayCycleAction.Rollback, decision.Action);
        Assert.Equal(new DateOnly(2026, 12, 21), decision.LogicalDay);
        Assert.Equal(Monday11, decision.LastObservedLocal);
        Assert.True(decision.ClockRollbackDetected);
        Assert.False(decision.ResetUsage);
    }

    [Fact]
    public void Later_time_with_earlier_logical_day_is_treated_as_rollback()
    {
        // Несогласованное состояние: день в состоянии «впереди» вычисленного.
        var localNow = new DateTime(2026, 12, 21, 12, 0, 0);
        var decision = DayCycleGuard.Evaluate(
            "2026-12-22", new DateTime(2026, 12, 21, 9, 0, 0), false, localNow, ResetHour);

        Assert.Equal(DayCycleAction.Rollback, decision.Action);
        Assert.Equal(new DateOnly(2026, 12, 22), decision.LogicalDay);
        Assert.Equal(new DateTime(2026, 12, 21, 9, 0, 0), decision.LastObservedLocal);
        Assert.True(decision.ClockRollbackDetected);
        Assert.False(decision.ResetUsage);
    }

    [Fact]
    public void Decision_last_observed_is_local_wall_clock_without_kind()
    {
        var localNow = new DateTime(2026, 12, 21, 10, 0, 0, DateTimeKind.Local);
        var decision = DayCycleGuard.Evaluate("", default, false, localNow, ResetHour);

        Assert.Equal(new DateTime(2026, 12, 21, 10, 0, 0), decision.LastObservedLocal);
        Assert.Equal(DateTimeKind.Unspecified, decision.LastObservedLocal.Kind);
    }

    [Fact]
    public void Invalid_reset_hour_throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            DayCycleGuard.Evaluate("", default, false, Monday10, 24));
    }
}
