namespace TimeGuard.Core;

/// <summary>
/// Операции над расходом времени за логический день: лимит, остаток, списание
/// с ограничением остатком и разбивка по приложениям.
/// </summary>
public static class UsageLedger
{
    public static long ToMilliseconds(TimeSpan value) =>
        (long)Math.Round(value.TotalMilliseconds, MidpointRounding.AwayFromZero);

    /// <summary>Лимит логического дня в миллисекундах по текущим настройкам.</summary>
    public static long GetLimitMs(TimeGuardSettings settings, DateOnly logicalDay)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return ToMilliseconds(settings.GetLimit(logicalDay));
    }

    /// <summary>Предельный лимит логического дня с учётом выданного бонуса.</summary>
    public static long GetEffectiveLimitMs(long dailyLimitMs, long bonusMs)
    {
        if (dailyLimitMs < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(dailyLimitMs), dailyLimitMs, "Лимит не может быть отрицательным.");
        }

        if (bonusMs < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(bonusMs), bonusMs, "Бонус не может быть отрицательным.");
        }

        return dailyLimitMs > long.MaxValue - bonusMs ? long.MaxValue : dailyLimitMs + bonusMs;
    }

    /// <summary>Начисляет дополнительное время на текущий логический день с ограничением 24 часами.</summary>
    public static void GrantBonus(TimeGuardState state, long bonusMs)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (bonusMs <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(bonusMs), bonusMs, "Дополнительное время должно быть положительным.");
        }

        if (state.BonusMs > TimeGuardState.MaxBonusMs - bonusMs)
        {
            throw new ArgumentOutOfRangeException(
                nameof(bonusMs),
                bonusMs,
                "Дополнительное время за логический день не может превышать 24 часа.");
        }

        state.BonusMs += bonusMs;
    }

    /// <summary>Остаток лимита; не бывает отрицательным.</summary>
    public static long GetRemainingMs(long limitMs, long spentMs) => Math.Max(0, limitMs - spentMs);

    /// <summary>
    /// Списывает до <paramref name="requestedMs"/> миллисекунд, но не больше остатка.
    /// Возвращает фактически списанное количество. Остаток в минус не уходит.
    /// </summary>
    public static long Consume(
        TimeGuardState state,
        long limitMs,
        string normalizedAppPath,
        long requestedMs)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentException.ThrowIfNullOrWhiteSpace(normalizedAppPath);

        if (requestedMs <= 0)
        {
            return 0;
        }

        var remainingMs = GetRemainingMs(limitMs, state.SpentMs);
        if (remainingMs <= 0)
        {
            return 0;
        }

        var consumedMs = Math.Min(requestedMs, remainingMs);
        state.SpentMs += consumedMs;
        state.SpentByAppMs.TryGetValue(normalizedAppPath, out var appSpentMs);
        state.SpentByAppMs[normalizedAppPath] = appSpentMs + consumedMs;
        return consumedMs;
    }

    /// <summary>Обнуляет расход и бонус текущего логического дня (смена дня).</summary>
    public static void ResetUsage(TimeGuardState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        state.SpentMs = 0;
        state.BonusMs = 0;
        state.SpentByAppMs.Clear();
    }

    /// <summary>Копия разбивки расхода по приложениям для выдачи наружу.</summary>
    public static IReadOnlyDictionary<string, long> SnapshotByApp(TimeGuardState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return new Dictionary<string, long>(state.SpentByAppMs, StringComparer.Ordinal);
    }
}
