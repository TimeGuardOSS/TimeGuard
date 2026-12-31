namespace TimeGuard.Ipc.Contracts;

/// <summary>
/// Задает пороги предупреждений об остатке лимита в минутах (строго по убыванию;
/// пустой список отключает предупреждения).
/// </summary>
public sealed record SetWarningThresholdsRequest : PinProtectedRequest
{
    public List<int>? Minutes { get; init; }
}
