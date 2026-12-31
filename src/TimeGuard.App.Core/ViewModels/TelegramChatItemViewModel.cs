using TimeGuard.Ipc.Contracts;

namespace TimeGuard.App.Core.ViewModels;

/// <summary>Строка списка привязанных чатов Telegram в настройках.</summary>
public sealed record TelegramChatItemViewModel(
    string LinkId,
    string Title,
    TelegramChatRole Role)
{
    public string RoleText => Role == TelegramChatRole.Observer
        ? "Наблюдатель · уведомления без права одобрения"
        : "Родитель · заявки и управление контролем";
}
