namespace TimeGuard.Ipc.Contracts;

/// <summary>
/// Приостановить контроль на указанное число минут (от 1 минуты до 72 часов).
/// Доступно администратору или по PIN. Заменяет активный безлимит на сегодня.
/// </summary>
public sealed record GrantControlPauseRequest : PinProtectedRequest
{
    public const int DefaultMinutes = 60;

    public int Minutes { get; init; } = DefaultMinutes;
}
