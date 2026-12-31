namespace TimeGuard.Ipc.Contracts;

/// <summary>
/// Отправить тестовое сообщение в привязанный родительский чат Telegram.
/// Доступно администратору или по PIN.
/// </summary>
public sealed record SendTelegramTestMessageRequest : PinProtectedRequest;
