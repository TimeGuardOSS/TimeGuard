namespace TimeGuard.Ipc.Contracts;

/// <summary>
/// Отвязать один чат Telegram по ключу или все чаты, если ключ не указан.
/// Доступно администратору или по PIN.
/// </summary>
public sealed record UnlinkTelegramChatRequest : PinProtectedRequest
{
    public string? LinkId { get; init; }
}
