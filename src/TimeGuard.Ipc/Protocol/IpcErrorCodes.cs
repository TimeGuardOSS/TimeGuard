namespace TimeGuard.Ipc;

/// <summary>Коды ошибок в ответах службы по именованному каналу.</summary>
public static class IpcErrorCodes
{
    public const string AccessDenied = "access-denied";
    public const string InvalidRequest = "invalid-request";
    public const string ProtocolMismatch = "protocol-mismatch";
    public const string StorageError = "storage-error";
    public const string InternalError = "internal-error";
    public const string PinRequired = "pin-required";
    public const string PinInvalid = "pin-invalid";
    public const string PinLocked = "pin-locked";
    public const string TelegramUnavailable = "telegram-unavailable";
}
