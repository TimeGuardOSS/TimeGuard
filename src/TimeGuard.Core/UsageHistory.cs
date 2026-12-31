namespace TimeGuard.Core;

/// <summary>
/// Операции над историей завершённых логических дней: добавление дня, замена
/// существующей записи, сортировка и ограничение хранения последними днями.
/// </summary>
public static class UsageHistory
{
    /// <summary>Сколько завершённых логических дней хранится в состоянии.</summary>
    public const int RetentionDays = 7;

    public static void RecordCompletedDay(
        List<UsageHistoryEntry> history,
        DateOnly logicalDay,
        long limitMs,
        long spentMs,
        IReadOnlyDictionary<string, long>? spentByAppMs,
        bool bonusDay = false,
        long pausedMs = 0)
    {
        ArgumentNullException.ThrowIfNull(history);
        if (limitMs < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(limitMs), limitMs, "Лимит не может быть отрицательным.");
        }

        if (spentMs < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(spentMs), spentMs, "Расход не может быть отрицательным.");
        }

        var entry = new UsageHistoryEntry
        {
            LogicalDay = LogicalDay.FormatKey(logicalDay),
            LimitMs = limitMs,
            SpentMs = spentMs,
            SpentByAppMs = spentByAppMs is null
                ? new Dictionary<string, long>(StringComparer.Ordinal)
                : new Dictionary<string, long>(spentByAppMs, StringComparer.Ordinal),
            BonusDay = bonusDay,
            PausedMs = pausedMs,
        };
        entry.Validate();

        history.RemoveAll(existing => existing is null
                                      || (LogicalDay.TryParseKey(existing.LogicalDay, out var day) && day == logicalDay));
        history.Add(entry);

        history.Sort((left, right) => LogicalDay.ParseKey(left.LogicalDay)
            .CompareTo(LogicalDay.ParseKey(right.LogicalDay)));

        while (history.Count > RetentionDays)
        {
            history.RemoveAt(0);
        }
    }
}
