using TimeGuard.Agent;

namespace TimeGuard.Agent.Tests;

public sealed class IntervalScheduleTests
{
    private static readonly DateTimeOffset Start = AgentTestData.Now;

    [Fact]
    public void First_call_runs_immediately()
    {
        var schedule = new IntervalSchedule(TimeSpan.FromSeconds(5));

        Assert.True(schedule.TryBegin(Start));
    }

    [Fact]
    public void Calls_before_interval_are_skipped_and_boundary_runs()
    {
        var schedule = new IntervalSchedule(TimeSpan.FromSeconds(5));

        Assert.True(schedule.TryBegin(Start));
        Assert.False(schedule.TryBegin(Start + TimeSpan.FromMilliseconds(4_999)));
        Assert.True(schedule.TryBegin(Start + TimeSpan.FromSeconds(5)));
        Assert.False(schedule.TryBegin(Start + TimeSpan.FromSeconds(9)));
        Assert.True(schedule.TryBegin(Start + TimeSpan.FromSeconds(10)));
    }

    [Fact]
    public void Clock_rollback_counts_as_due()
    {
        var schedule = new IntervalSchedule(TimeSpan.FromSeconds(5));

        Assert.True(schedule.TryBegin(Start));
        Assert.True(schedule.TryBegin(Start - TimeSpan.FromSeconds(1)));
        Assert.False(schedule.TryBegin(Start - TimeSpan.FromSeconds(1)));
    }

    [Fact]
    public void Same_timestamp_after_run_is_skipped()
    {
        var schedule = new IntervalSchedule(TimeSpan.FromSeconds(5));

        Assert.True(schedule.TryBegin(Start));
        Assert.False(schedule.TryBegin(Start));
    }

    [Fact]
    public void Non_positive_interval_is_rejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new IntervalSchedule(TimeSpan.Zero));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new IntervalSchedule(TimeSpan.FromSeconds(-1)));
    }
}
