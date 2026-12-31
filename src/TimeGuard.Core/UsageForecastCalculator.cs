namespace TimeGuard.Core;

/// <summary>Прогноз исчерпания остатка при сохранении текущего темпа расхода.</summary>
public sealed record UsageExhaustionForecast(
    bool IsAlreadyExhausted,
    bool HasEstimate,
    bool ExhaustsBeforeReset,
    DateTime? EstimatedExhaustionLocal)
{
    /// <summary>Есть ли оценка времени исчерпания до ближайшего сброса.</summary>
    public bool HasForecast =>
        HasEstimate
        && ExhaustsBeforeReset
        && EstimatedExhaustionLocal is not null;
}

/// <summary>Сравнение сегодняшнего расхода со средним по завершённым дням.</summary>
public sealed record UsageAverageComparison(
    TimeSpan TodaySpent,
    TimeSpan AverageCompletedDaySpent,
    int CompletedDays)
{
    public TimeSpan Difference => TodaySpent - AverageCompletedDaySpent;
}

/// <summary>
/// Чистые вычисления прогнозов по времени: ожидаемое время исчерпания остатка
/// при текущем темпе и отклонение сегодняшнего расхода от среднего за завершённые дни.
/// </summary>
public static class UsageForecastCalculator
{
    public static UsageExhaustionForecast ForecastExhaustion(
        TimeGuardStatus status,
        DateTime localNow,
        int resetHour)
    {
        ArgumentNullException.ThrowIfNull(status);
        LogicalDay.ValidateResetHour(resetHour);

        if (status.IsExhausted || status.Remaining <= TimeSpan.Zero)
        {
            return new UsageExhaustionForecast(
                IsAlreadyExhausted: true,
                HasEstimate: false,
                ExhaustsBeforeReset: false,
                EstimatedExhaustionLocal: null);
        }

        var logicalDay = LogicalDay.GetLogicalDay(localNow, resetHour);
        var logicalDayStart = logicalDay.ToDateTime(new TimeOnly(resetHour, 0));
        var elapsed = localNow - logicalDayStart;
        if (elapsed <= TimeSpan.Zero || status.Spent <= TimeSpan.Zero)
        {
            return new UsageExhaustionForecast(
                IsAlreadyExhausted: false,
                HasEstimate: false,
                ExhaustsBeforeReset: false,
                EstimatedExhaustionLocal: null);
        }

        var paceRatio = status.Spent.TotalSeconds / elapsed.TotalSeconds;
        if (paceRatio <= 0)
        {
            return new UsageExhaustionForecast(
                IsAlreadyExhausted: false,
                HasEstimate: false,
                ExhaustsBeforeReset: false,
                EstimatedExhaustionLocal: null);
        }

        var secondsToExhaust = status.Remaining.TotalSeconds / paceRatio;
        if (!double.IsFinite(secondsToExhaust) || secondsToExhaust <= 0)
        {
            return new UsageExhaustionForecast(
                IsAlreadyExhausted: false,
                HasEstimate: false,
                ExhaustsBeforeReset: false,
                EstimatedExhaustionLocal: null);
        }

        var estimated = localNow.AddSeconds(secondsToExhaust);
        var nextReset = logicalDayStart.AddDays(1);
        return new UsageExhaustionForecast(
            IsAlreadyExhausted: false,
            HasEstimate: true,
            ExhaustsBeforeReset: estimated < nextReset,
            EstimatedExhaustionLocal: estimated);
    }

    public static UsageAverageComparison? CompareTodayToAverage(UsageStatistics statistics)
    {
        ArgumentNullException.ThrowIfNull(statistics);
        if (statistics.Days.Count == 0)
        {
            return null;
        }

        var completed = statistics.Days
            .Where(day => !day.IsToday && day.HasData)
            .ToList();
        if (completed.Count == 0)
        {
            return null;
        }

        var averageMs = completed.Average(day => (double)Math.Max(0L, day.SpentMs));
        var today = statistics.TodaySummary;
        return new UsageAverageComparison(
            TimeSpan.FromMilliseconds(Math.Max(0L, today.SpentMs)),
            TimeSpan.FromMilliseconds(averageMs),
            completed.Count);
    }
}
