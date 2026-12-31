namespace TimeGuard.Core;

/// <summary>Результат одного шага учёта времени.</summary>
public sealed record UsageResult(
    AppStatus AppStatus,
    TimeSpan Consumed,
    TimeSpan Remaining,
    bool IsExhausted,
    bool DayChanged,
    bool ClockRollbackDetected,
    DateOnly LogicalDay);
