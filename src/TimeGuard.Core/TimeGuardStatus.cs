namespace TimeGuard.Core;

/// <summary>Снимок состояния учёта на момент локального времени.</summary>
public sealed record TimeGuardStatus(
    DateOnly LogicalDay,
    TimeSpan Limit,
    TimeSpan Spent,
    TimeSpan Remaining,
    bool IsExhausted,
    bool ClockRollbackDetected,
    IReadOnlyDictionary<string, long> SpentByAppMs,
    bool DayChanged,
    TimeSpan Bonus = default,
    ControlOverrideKind ControlOverride = ControlOverrideKind.None,
    DateTime? ControlOverrideExpiresLocal = null,
    TimeSpan Paused = default)
{
    public bool IsBonusDay => ControlOverride == ControlOverrideKind.BonusDay;

    public bool IsControlPaused => ControlOverride == ControlOverrideKind.Pause;

    public bool HasControlOverride => ControlOverride != ControlOverrideKind.None;
}
