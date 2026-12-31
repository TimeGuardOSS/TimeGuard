namespace TimeGuard.Core;

/// <summary>Результат проверки логического дня при очередном наблюдении.</summary>
public enum DayCycleAction
{
    /// <summary>Состояние инициализировано впервые.</summary>
    Initialized = 0,

    /// <summary>Логический день не изменился.</summary>
    Unchanged = 1,

    /// <summary>Наступил новый логический день — расход нужно сбросить.</summary>
    DayChanged = 2,

    /// <summary>Обнаружен перевод часов назад — день и расход сохраняются.</summary>
    Rollback = 3,
}

/// <summary>Решение о смене логического дня и защите от перевода часов назад.</summary>
public readonly record struct DayCycleDecision(
    DayCycleAction Action,
    DateOnly LogicalDay,
    DateTime LastObservedLocal,
    bool ClockRollbackDetected,
    bool ResetUsage);

/// <summary>
/// Чистая логика жизненного цикла логического дня: инициализация, смена дня,
/// защита от перевода часов назад и отката логического дня.
/// </summary>
public static class DayCycleGuard
{
    public static DayCycleDecision Evaluate(
        string? currentLogicalDay,
        DateTime lastObservedLocal,
        bool clockRollbackDetected,
        DateTime localNow,
        int resetHour)
    {
        var computed = LogicalDay.GetLogicalDay(localNow, resetHour);
        var wallNow = DateTime.SpecifyKind(localNow, DateTimeKind.Unspecified);

        if (string.IsNullOrEmpty(currentLogicalDay))
        {
            return new DayCycleDecision(
                DayCycleAction.Initialized, computed, wallNow, ClockRollbackDetected: false, ResetUsage: true);
        }

        var current = LogicalDay.ParseKey(currentLogicalDay);

        if (wallNow < lastObservedLocal)
        {
            // Часы переведены назад: не сбрасываем день и расход, LastObservedLocal не уменьшаем.
            return new DayCycleDecision(
                DayCycleAction.Rollback, current, lastObservedLocal, ClockRollbackDetected: true, ResetUsage: false);
        }

        if (computed > current)
        {
            // Наступил новый логический день (в том числе при скачке часов вперёд).
            return new DayCycleDecision(
                DayCycleAction.DayChanged, computed, wallNow, ClockRollbackDetected: false, ResetUsage: true);
        }

        if (computed < current)
        {
            // Защита от несогласованного состояния: логический день назад не откатываем.
            return new DayCycleDecision(
                DayCycleAction.Rollback, current, lastObservedLocal, ClockRollbackDetected: true, ResetUsage: false);
        }

        return new DayCycleDecision(
            DayCycleAction.Unchanged, current, wallNow, clockRollbackDetected, ResetUsage: false);
    }
}
