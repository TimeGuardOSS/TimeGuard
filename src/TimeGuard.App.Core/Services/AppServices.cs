namespace TimeGuard.App.Core.Services;

/// <summary>Вкладка окна настроек, которую нужно открыть.</summary>
public enum SettingsTab
{
    Limits,
    Applications,
    Statistics,
    Telegram,
    Updates,
    Pin,
}

/// <summary>Навигация оболочки приложения агента (реализуется WPF-слоем, в тестах — fake).</summary>
public interface IAppNavigation
{
    void ShowMainWindow();

    void HideMainWindow();

    Task OpenSettingsAsync(SettingsTab tab);

    void ShowExhaustedWindow();

    /// <summary>Открывает модальный диалог «Добавить время» из «Обзора».</summary>
    Task ShowExtraTimeDialogAsync();

    void ShutdownApp();
}

/// <summary>Запрос ввода PIN для диалога.</summary>
public sealed record PinPromptRequest(
    string Title,
    string Message,
    string? ErrorMessage = null);

/// <summary>Диалог ввода PIN (WPF-реализация — модальное окно, в тестах — fake).</summary>
public interface IPinPromptService
{
    Task<string?> RequestPinAsync(
        PinPromptRequest request,
        CancellationToken cancellationToken = default);
}

/// <summary>Подтверждение действия пользователем (WPF-диалог, в тестах — fake).</summary>
public interface IConfirmationService
{
    bool Confirm(string title, string message);
}

/// <summary>Информационные, предупреждающие и ошибочные уведомления пользователю.</summary>
public interface IUserNotificationService
{
    void ShowInfo(string title, string message);

    void ShowWarning(string title, string message);

    void ShowError(string title, string message);
}

/// <summary>Выбор исполняемого файла .exe в окне настроек.</summary>
public interface IFilePickerService
{
    string? PickExecutableFile();
}

/// <summary>
/// Значок приложения для строк списка в окне настроек. WPF-реализация
/// возвращает замороженный <c>ImageSource</c>; в тестах — произвольный маркер.
/// </summary>
public interface IApplicationIconProvider
{
    /// <summary>Возвращает значок для пути к .exe; при недоступности файла — заглушку или null.</summary>
    object? GetIcon(string executablePath);
}

/// <summary>
/// Открытие окна настроек с учётом роли сессии: администратору без PIN,
/// ребёнку — только после подтверждения PIN службой.
/// </summary>
public interface ISettingsAccessService
{
    Task OpenSettingsAsync(SettingsTab tab, CancellationToken cancellationToken = default);
}

/// <summary>Мост в UI-поток для обновления ViewModel из фонового цикла агента.</summary>
public interface IUiDispatcher
{
    void Post(Action action);
}
