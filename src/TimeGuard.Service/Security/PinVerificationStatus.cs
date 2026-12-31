namespace TimeGuard.Service.Security;

/// <summary>Результат проверки PIN.</summary>
public enum PinVerificationStatus
{
    Success,
    NotConfigured,
    Invalid,
    LockedOut,
}
