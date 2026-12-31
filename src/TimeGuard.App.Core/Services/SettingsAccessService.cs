using TimeGuard.Agent;

namespace TimeGuard.App.Core.Services;

/// <summary>
/// Открывает главное окно на выбранном разделе. Для ребёнка модальный запрос PIN
/// не показывается: окно открывается сразу, а защищённый раздел разблокируется
/// общим inline-блоком ввода PIN внутри окна. Администратор видит данные без PIN.
/// </summary>
public sealed class SettingsAccessService : ISettingsAccessService
{
    private readonly IUserNotificationService _notifications;
    private readonly IAppNavigation _navigation;
    private int _opening;

    public SettingsAccessService(
        IUserNotificationService notifications,
        IAppNavigation navigation)
    {
        _notifications = notifications ?? throw new ArgumentNullException(nameof(notifications));
        _navigation = navigation ?? throw new ArgumentNullException(nameof(navigation));
    }

    public async Task OpenSettingsAsync(
        SettingsTab tab,
        CancellationToken cancellationToken = default)
    {
        if (Interlocked.Exchange(ref _opening, 1) == 1)
        {
            return;
        }

        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            await _navigation.OpenSettingsAsync(tab).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            // Закрытие приложения во время открытия окна — штатный сценарий.
        }
        catch (Exception ex)
        {
            _notifications.ShowError("Настройки TimeGuard", ex.Message);
        }
        finally
        {
            Interlocked.Exchange(ref _opening, 0);
        }
    }
}
