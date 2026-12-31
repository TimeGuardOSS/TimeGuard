namespace TimeGuard.Core;

/// <summary>
/// Статистика за окно логических дней, заканчивающееся текущим днём. Дни идут
/// по возрастанию даты, последний элемент — сегодняшний.
/// </summary>
public sealed record UsageStatistics(IReadOnlyList<UsageDaySummary> Days)
{
    public const int DefaultDays = 7;
    public const int MaxDays = 31;

    public DateOnly Today => Days[^1].LogicalDay;

    public UsageDaySummary TodaySummary => Days[^1];
}
