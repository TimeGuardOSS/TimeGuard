namespace TimeGuard.Service.Security;

/// <summary>Результат установки или смены PIN.</summary>
public enum PinChangeStatus
{
    Changed,
    InvalidCurrentPin,
    LockedOut,
}
