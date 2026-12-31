using TimeGuard.App.Core.Services;

namespace TimeGuard.App.Core.ViewModels;

/// <summary>
/// Окно «Время вышло»: показывает состояние исчерпанного лимита и добавляет
/// выбранное количество минут. В сессии ребёнка PIN вводится прямо в окне
/// (без вложенного модального диалога), ошибки показываются в форме;
/// администратору PIN не нужен.
/// </summary>
public sealed class ExhaustedWindowViewModel : ExtraTimeGrantViewModel
{
    public ExhaustedWindowViewModel(
        AgentStatusViewModel status,
        IUserNotificationService notifications,
        TimeProvider? timeProvider = null)
        : base(status, notifications, timeProvider)
    {
    }
}
