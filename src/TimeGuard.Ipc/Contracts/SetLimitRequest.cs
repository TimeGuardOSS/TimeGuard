namespace TimeGuard.Ipc.Contracts;

/// <summary>Установить дневной лимит (в минутах) для одного дня недели.</summary>
public sealed record SetLimitRequest : PinProtectedRequest
{
    public required DayOfWeek Day { get; init; }

    public required int Minutes { get; init; }
}
