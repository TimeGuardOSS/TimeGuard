using TimeGuard.App.Core.Services;

namespace TimeGuard.App.Core.ViewModels;

/// <summary>
/// Модальный диалог «Добавить время» из «Обзора»: переиспользует общую форму
/// минут и PIN и после успешного добавления запрашивает закрытие окна.
/// </summary>
public sealed class ExtraTimeDialogViewModel : ExtraTimeGrantViewModel
{
    public ExtraTimeDialogViewModel(
        AgentStatusViewModel status,
        IUserNotificationService notifications,
        TimeProvider? timeProvider = null)
        : base(status, notifications, timeProvider)
    {
    }

    /// <summary>Запрос закрыть диалог после успешного добавления времени.</summary>
    public event Action? CloseRequested;

    protected override void OnGranted() => CloseRequested?.Invoke();
}
