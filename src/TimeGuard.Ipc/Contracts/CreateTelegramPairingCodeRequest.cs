namespace TimeGuard.Ipc.Contracts;

/// <summary>
/// Создать новый одноразовый код привязки чата Telegram с выбранной ролью.
/// Доступно администратору или по PIN.
/// </summary>
public sealed record CreateTelegramPairingCodeRequest : PinProtectedRequest
{
    public TelegramChatRole Role { get; init; } = TelegramChatRole.Parent;
}
