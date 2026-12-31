namespace TimeGuard.Service.Security;

/// <summary>Результат проверки PIN: статус, остаток попыток и время до разблокировки.</summary>
public sealed record PinVerificationResult(
    PinVerificationStatus Status,
    int RemainingAttempts,
    TimeSpan? RetryAfter)
{
    public bool Succeeded => Status == PinVerificationStatus.Success;
}
