namespace TimeGuard.Core.Tests;

public sealed class UsageForecastTests
{
    private static readonly DateTime LocalNoon = new(2026, 12, 28, 12, 0, 0);

    private static TimeGuardStatus Status(
        TimeSpan limit,
        TimeSpan spent,
        TimeSpan? remaining = null,
        bool exhausted = false) =>
        new(
            new DateOnly(2026, 12, 28),
            limit,
            spent,
            remaining ?? (limit - spent > TimeSpan.Zero ? limit - spent : TimeSpan.Zero),
            exhausted || remaining <= TimeSpan.Zero,
            ClockRollbackDetected: false,
            new Dictionary<string, long>(),
            DayChanged: false);

    [Fact]
    public void Forecast_estimates_exhaustion_time_at_current_pace()
    {
        // С 04:00 прошло 8 часов, израсходовано 120 мин, осталось 85 мин.
        // Темп 15 мин/час, остатка хватит на 5 ч 40 мин — до 17:40.
        var status = Status(
            TimeSpan.FromMinutes(205),
            TimeSpan.FromMinutes(120),
            TimeSpan.FromMinutes(85));

        var forecast = UsageForecastCalculator.ForecastExhaustion(status, LocalNoon, resetHour: 4);

        Assert.False(forecast.IsAlreadyExhausted);
        Assert.True(forecast.HasEstimate);
        Assert.True(forecast.ExhaustsBeforeReset);
        Assert.True(forecast.HasForecast);
        Assert.Equal(new DateTime(2026, 12, 28, 17, 40, 0), forecast.EstimatedExhaustionLocal);
    }

    [Fact]
    public void Forecast_reports_already_exhausted_and_missing_pace()
    {
        var exhausted = UsageForecastCalculator.ForecastExhaustion(
            Status(TimeSpan.FromHours(3), TimeSpan.FromHours(3), TimeSpan.Zero, exhausted: true),
            LocalNoon,
            resetHour: 4);
        Assert.True(exhausted.IsAlreadyExhausted);
        Assert.False(exhausted.HasEstimate);
        Assert.False(exhausted.HasForecast);
        Assert.Null(exhausted.EstimatedExhaustionLocal);

        var noSpending = UsageForecastCalculator.ForecastExhaustion(
            Status(TimeSpan.FromHours(3), TimeSpan.Zero),
            LocalNoon,
            resetHour: 4);
        Assert.False(noSpending.IsAlreadyExhausted);
        Assert.False(noSpending.HasEstimate);
        Assert.False(noSpending.HasForecast);

        var oneMinute = UsageForecastCalculator.ForecastExhaustion(
            Status(TimeSpan.FromHours(3), TimeSpan.FromMinutes(1)),
            LocalNoon,
            resetHour: 4);
        Assert.True(oneMinute.HasEstimate);
        Assert.False(oneMinute.ExhaustsBeforeReset);
        Assert.False(oneMinute.HasForecast);
    }

    [Fact]
    public void Forecast_uses_reset_hour_as_logical_day_start()
    {
        var earlyMorning = new DateTime(2026, 12, 28, 3, 0, 0);
        var status = Status(TimeSpan.FromHours(2), TimeSpan.FromHours(1), TimeSpan.FromHours(1));

        var forecast = UsageForecastCalculator.ForecastExhaustion(status, earlyMorning, resetHour: 4);

        Assert.True(forecast.HasEstimate);
        Assert.False(forecast.ExhaustsBeforeReset);
        Assert.Equal(new DateTime(2026, 12, 29, 2, 0, 0), forecast.EstimatedExhaustionLocal);
    }

    [Fact]
    public void Average_comparison_uses_only_completed_days_with_data()
    {
        var statistics = new UsageStatistics(
        [
            Day(new DateOnly(2026, 12, 23), 0, hasData: false),
            Day(new DateOnly(2026, 12, 24), 20, hasData: true),
            Day(new DateOnly(2026, 12, 25), 40, hasData: true),
            Day(new DateOnly(2026, 12, 26), 60, hasData: true),
            Day(new DateOnly(2026, 12, 28), 65, isToday: true),
        ]);

        var comparison = UsageForecastCalculator.CompareTodayToAverage(statistics);

        Assert.NotNull(comparison);
        Assert.Equal(TimeSpan.FromMinutes(65), comparison!.TodaySpent);
        Assert.Equal(TimeSpan.FromMinutes(40), comparison.AverageCompletedDaySpent);
        Assert.Equal(3, comparison.CompletedDays);
        Assert.Equal(TimeSpan.FromMinutes(25), comparison.Difference);
    }

    [Fact]
    public void Average_comparison_is_null_without_completed_days_with_data()
    {
        var onlyToday = new UsageStatistics(
        [
            Day(new DateOnly(2026, 12, 28), 30, isToday: true),
        ]);
        Assert.Null(UsageForecastCalculator.CompareTodayToAverage(onlyToday));

        var missingOnly = new UsageStatistics(
        [
            Day(new DateOnly(2026, 12, 27), 60, hasData: false),
            Day(new DateOnly(2026, 12, 28), 30, isToday: true),
        ]);
        Assert.Null(UsageForecastCalculator.CompareTodayToAverage(missingOnly));

        Assert.Null(UsageForecastCalculator.CompareTodayToAverage(new UsageStatistics([])));
    }

    private static UsageDaySummary Day(
        DateOnly day,
        int spentMinutes,
        bool isToday = false,
        bool hasData = true)
    {
        var limitMs = (long)TimeSpan.FromHours(3).TotalMilliseconds;
        var spentMs = (long)TimeSpan.FromMinutes(spentMinutes).TotalMilliseconds;
        return new UsageDaySummary(
            day,
            limitMs,
            spentMs,
            Math.Max(0, limitMs - spentMs),
            spentMs >= limitMs,
            isToday,
            new Dictionary<string, long>(),
            hasData);
    }
}
