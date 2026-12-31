namespace TimeGuard.Ipc.Contracts;

/// <summary>Сменить час сброса логического дня.</summary>
public sealed record SetResetHourRequest : PinProtectedRequest
{
    public int ResetHour { get; init; }
}
