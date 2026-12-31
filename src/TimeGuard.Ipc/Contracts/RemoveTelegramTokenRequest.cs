namespace TimeGuard.Ipc.Contracts;

/// <summary>Удалить токен Telegram-бота и отвязать чат. Доступно администратору или по PIN.</summary>
public sealed record RemoveTelegramTokenRequest : PinProtectedRequest;
