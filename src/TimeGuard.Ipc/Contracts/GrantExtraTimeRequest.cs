namespace TimeGuard.Ipc.Contracts;

/// <summary>Начислить дополнительное время на текущий логический день (15 минут по умолчанию).</summary>
public sealed record GrantExtraTimeRequest : PinProtectedRequest
{
    public const int DefaultMinutes = 15;

    public int Minutes { get; init; } = DefaultMinutes;
}
