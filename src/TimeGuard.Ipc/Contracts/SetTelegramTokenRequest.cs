namespace TimeGuard.Ipc.Contracts;

/// <summary>Задать или заменить токен Telegram-бота. Доступно администратору или по PIN.</summary>
public sealed record SetTelegramTokenRequest : PinProtectedRequest
{
    public string Token { get; init; } = string.Empty;
}
