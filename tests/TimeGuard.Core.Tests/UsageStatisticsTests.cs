namespace TimeGuard.Core.Tests;

public class UsageStatisticsTests
{
    private static readonly DateTime Monday10 = new(2026, 12, 21, 10, 0, 0);
    private static readonly DateTime Tuesday10 = new(2026, 12, 22, 10, 0, 0);
    private const string Game = @"C:\Games\game.exe";
    private const string NormalizedGame = @"C:\GAMES\GAME.EXE";

    private static TimeGuardEngine NewEngine(Action<TimeGuardSettings>? configure = null)
    {
        var settings = TimeGuardSettings.CreateDefault();
        configure?.Invoke(settings);
        return new TimeGuardEngine(settings);
    }

    [Fact]
    public void Statistics_returns_seven_days_ending_today_with_zero_for_missing_days()
    {
        var engine = NewEngine();

        var statistics = engine.GetUsageStatistics(Monday10);

        Assert.Equal(7, statistics.Days.Count);
        Assert.Equal(new DateOnly(2026, 12, 15), statistics.Days[0].LogicalDay);
        Assert.Equal(new DateOnly(2026, 12, 21), statistics.Days[^1].LogicalDay);
        Assert.Equal(new DateOnly(2026, 12, 21), statistics.Today);
        Assert.Same(statistics.Days[^1], statistics.TodaySummary);
        Assert.All(statistics.Days, day =>
        {
            Assert.Equal(TimeSpan.FromHours(3).TotalMilliseconds, day.LimitMs);
            Assert.Equal(0, day.SpentMs);
            Assert.Equal(day.LimitMs, day.RemainingMs);
            Assert.False(day.IsExhausted);
            Assert.Empty(day.SpentByAppMs);
            Assert.Equal(day.IsToday, day.HasData);
        });
        Assert.Equal([false, false, false, false, false, false, true], statistics.Days.Select(day => day.IsToday));
    }

    [Fact]
    public void Completed_day_moves_to_history_with_bonus_and_app_breakdown()
    {
        var engine = NewEngine(settings => settings.SetLimit(DayOfWeek.Monday, 60));
        engine.RecordActiveTime(Monday10, TimeSpan.FromMinutes(20), Game);
        engine.GrantExtraTime(Monday10, TimeSpan.FromMinutes(15));

        var statistics = engine.GetUsageStatistics(Tuesday10);
        var yesterday = statistics.Days[^2];
        var today = statistics.TodaySummary;

        Assert.Equal(7, statistics.Days.Count);
        Assert.Equal(new DateOnly(2026, 12, 21), yesterday.LogicalDay);
        Assert.Equal(TimeSpan.FromMinutes(75).TotalMilliseconds, yesterday.LimitMs);
        Assert.Equal(TimeSpan.FromMinutes(20).TotalMilliseconds, yesterday.SpentMs);
        Assert.Equal(TimeSpan.FromMinutes(55).TotalMilliseconds, yesterday.RemainingMs);
        Assert.False(yesterday.IsExhausted);
        Assert.False(yesterday.IsToday);
        Assert.Equal(
            TimeSpan.FromMinutes(20).TotalMilliseconds,
            yesterday.SpentByAppMs[NormalizedGame]);

        Assert.Equal(new DateOnly(2026, 12, 22), today.LogicalDay);
        Assert.Equal(TimeSpan.FromHours(3).TotalMilliseconds, today.LimitMs);
        Assert.Equal(0, today.SpentMs);
        Assert.True(today.IsToday);

        var entry = Assert.Single(engine.State.History);
        Assert.Equal("2026-12-21", entry.LogicalDay);
        Assert.Equal(TimeSpan.FromMinutes(75).TotalMilliseconds, entry.LimitMs);
        Assert.Equal(TimeSpan.FromMinutes(20).TotalMilliseconds, entry.SpentMs);
    }

    [Fact]
    public void Today_statistics_reflect_current_activity_and_exhaustion()
    {
        var engine = NewEngine();
        engine.RecordActiveTime(Monday10, TimeSpan.FromHours(3), Game);

        var today = engine.GetUsageStatistics(Monday10.AddHours(3)).TodaySummary;

        Assert.Equal(TimeSpan.FromHours(3).TotalMilliseconds, today.LimitMs);
        Assert.Equal(TimeSpan.FromHours(3).TotalMilliseconds, today.SpentMs);
        Assert.Equal(0, today.RemainingMs);
        Assert.True(today.IsExhausted);
        Assert.Equal(TimeSpan.FromHours(3).TotalMilliseconds, today.SpentByAppMs[NormalizedGame]);
    }

    [Fact]
    public void History_retains_only_last_seven_completed_days()
    {
        var engine = NewEngine();
        for (var offset = 0; offset < 9; offset++)
        {
            var day = Monday10.AddDays(offset);
            engine.RecordActiveTime(day, TimeSpan.FromMinutes(offset + 1), Game);
            if (offset < 8)
            {
                engine.GetUsageStatistics(day.AddDays(1));
            }
        }

        Assert.Equal(UsageHistory.RetentionDays, engine.State.History.Count);
        Assert.Equal("2026-12-22", engine.State.History[0].LogicalDay);
        Assert.Equal("2026-12-28", engine.State.History[^1].LogicalDay);
        engine.State.Validate();

        var statistics = engine.GetUsageStatistics(Monday10.AddDays(8));
        Assert.Equal(7, statistics.Days.Count);
        Assert.Equal(new DateOnly(2026, 12, 23), statistics.Days[0].LogicalDay);
        Assert.Equal(TimeSpan.FromMinutes(3).TotalMilliseconds, statistics.Days[0].SpentMs);
        Assert.Equal(TimeSpan.FromMinutes(8).TotalMilliseconds, statistics.Days[^2].SpentMs);
        Assert.Equal(new DateOnly(2026, 12, 29), statistics.Today);
        Assert.Equal(TimeSpan.FromMinutes(9).TotalMilliseconds, statistics.TodaySummary.SpentMs);
    }

    [Fact]
    public void Clock_rollback_does_not_reset_or_duplicate_history()
    {
        var engine = NewEngine(settings => settings.SetLimit(DayOfWeek.Monday, 60));
        engine.RecordActiveTime(Monday10, TimeSpan.FromMinutes(10), Game);
        engine.GetUsageStatistics(Tuesday10);
        Assert.Single(engine.State.History);

        var rollbackTime = Monday10.AddHours(1);
        var status = engine.GetStatus(rollbackTime);
        var statistics = engine.GetUsageStatistics(rollbackTime);

        Assert.True(status.ClockRollbackDetected);
        Assert.Equal(new DateOnly(2026, 12, 22), status.LogicalDay);
        Assert.Equal(TimeSpan.Zero, status.Spent);
        Assert.Single(engine.State.History);
        Assert.Equal(new DateOnly(2026, 12, 22), statistics.Today);
        Assert.Equal(
            TimeSpan.FromMinutes(10).TotalMilliseconds,
            statistics.Days[^2].SpentMs);
    }

    [Fact]
    public void Empty_completed_day_is_not_added_to_history_but_listed_in_statistics()
    {
        var engine = NewEngine();
        engine.GetStatus(Monday10);

        var statistics = engine.GetUsageStatistics(Tuesday10);

        Assert.Empty(engine.State.History);
        var previous = Assert.Single(statistics.Days, day => day.LogicalDay == new DateOnly(2026, 12, 21));
        Assert.Equal(0, previous.SpentMs);
        Assert.Equal(previous.LimitMs, previous.RemainingMs);
        Assert.False(previous.IsExhausted);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(32)]
    public void Statistics_rejects_out_of_range_day_count(int days)
    {
        var engine = NewEngine();

        Assert.Throws<ArgumentOutOfRangeException>(() => engine.GetUsageStatistics(Monday10, days));
    }
}
