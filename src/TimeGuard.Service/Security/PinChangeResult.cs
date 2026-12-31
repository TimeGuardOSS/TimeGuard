namespace TimeGuard.Service.Security;

/// <summary>Результат смены PIN: статус, остаток попыток и время до разблокировки.</summary>
public sealed record PinChangeResult(
    PinChangeStatus Status,
    int RemainingAttempts,
    TimeSpan? RetryAfter)
{
    public bool Succeeded => Status == PinChangeStatus.Changed;
}
