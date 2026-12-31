namespace TimeGuard.Agent;

/// <summary>Сработавший порог предупреждения об остатке дневного лимита.</summary>
public sealed record UsageWarning(
    int ThresholdMinutes,
    DateOnly LogicalDay,
    TimeSpan Remaining,
    TimeSpan Limit);
