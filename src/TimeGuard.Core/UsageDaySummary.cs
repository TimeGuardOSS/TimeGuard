namespace TimeGuard.Core;

/// <summary>Итог одного логического дня для статистики интерфейса.</summary>
public sealed record UsageDaySummary(
    DateOnly LogicalDay,
    long LimitMs,
    long SpentMs,
    long RemainingMs,
    bool IsExhausted,
    bool IsToday,
    IReadOnlyDictionary<string, long> SpentByAppMs,
    bool HasData = true,
    bool BonusDay = false,
    long PausedMs = 0);
