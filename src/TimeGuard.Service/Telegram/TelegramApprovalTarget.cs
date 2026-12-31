using TimeGuard.Ipc.Contracts;

namespace TimeGuard.Service.Telegram;

/// <summary>
/// Актуальная цель для отправки сообщений Telegram: проверенный токен бота,
/// привязанный чат и его роль. Значения не покидают службу и не попадают в IPC.
/// </summary>
internal sealed record TelegramApprovalTarget(
    string Token,
    long ChatId,
    string? LinkId = null,
    TelegramChatRole Role = TelegramChatRole.Parent);
