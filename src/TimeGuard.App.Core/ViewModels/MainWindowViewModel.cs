using System.ComponentModel;
using TimeGuard.Agent;
using TimeGuard.App.Core.Commands;
using TimeGuard.App.Core.Services;

namespace TimeGuard.App.Core.ViewModels;

/// <summary>
/// Состояние оболочки главного окна: список разделов, выбранный раздел, общий
/// статус агента для шапки и «Обзора», координатор секций настроек и общая
/// разблокировка защищённых разделов PIN-кодом в сессии ребёнка. Администратор
/// видит все разделы без PIN; подтверждённый PIN хранится только до закрытия окна
/// (новый экземпляр ViewModel снова заблокирован).
/// </summary>
public sealed class MainWindowViewModel : ObservableObject, IDisposable
{
    private static readonly IReadOnlyList<MainWindowSectionItem> ChildSectionList =
    [
        new(MainWindowSection.Overview, "Обзор", IsProtected: false),
        new(MainWindowSection.Limits, "Лимиты", IsProtected: true),
        new(MainWindowSection.Applications, "Приложения", IsProtected: true),
        new(MainWindowSection.Statistics, "Статистика", IsProtected: true),
        new(MainWindowSection.Telegram, "Telegram", IsProtected: true),
        new(MainWindowSection.Pin, "PIN", IsProtected: true),
    ];

    private static readonly IReadOnlyList<MainWindowSectionItem> AdministratorSectionList =
    [
        new(MainWindowSection.Overview, "Обзор", IsProtected: false),
        new(MainWindowSection.Limits, "Лимиты", IsProtected: true),
        new(MainWindowSection.Applications, "Приложения", IsProtected: true),
        new(MainWindowSection.Statistics, "Статистика", IsProtected: true),
        new(MainWindowSection.Telegram, "Telegram", IsProtected: true),
        new(MainWindowSection.Updates, "Updates", IsProtected: false),
        new(MainWindowSection.Pin, "PIN", IsProtected: true),
    ];

    private readonly AgentSessionInfo _session;
    private readonly AgentStatusViewModel _status;
    private readonly IConfirmationService? _confirmations;
    private MainWindowSection _selectedSection = MainWindowSection.Overview;
    private bool _isLoadingSections;
    private bool _shutdownPrepared;
    private Task<bool>? _sectionsLoadTask;

    public MainWindowViewModel(
        AgentSessionInfo session,
        IAgentServiceClient client,
        AgentStatusViewModel status,
        SettingsSectionsViewModel settings,
        IConfirmationService? confirmations = null)
    {
        _session = session ?? throw new ArgumentNullException(nameof(session));
        ArgumentNullException.ThrowIfNull(client);
        _status = status ?? throw new ArgumentNullException(nameof(status));
        Settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _confirmations = confirmations;

        PinUnlock = new PinUnlockViewModel(session, client, OnUnlockedAsync);
        PinUnlock.PropertyChanged += OnPinUnlockPropertyChanged;
        Settings.Limits.PropertyChanged += OnLimitsPropertyChanged;

        NavigateToLimitsCommand = new RelayCommand(
            () => SelectedSection = MainWindowSection.Limits);
        PinUnlock.Hint = BuildHint(SelectedSectionItem.Title);
        Settings.Telegram.SetActive(SelectedSection == MainWindowSection.Telegram);
        Settings.Updates.SetActive(SelectedSection == MainWindowSection.Updates);
    }

    public IReadOnlyList<MainWindowSectionItem> Sections =>
        IsAdministrator ? AdministratorSectionList : ChildSectionList;

    /// <summary>Общий статус агента: шапка окна и раздел «Обзор».</summary>
    public AgentStatusViewModel Status => _status;

    /// <summary>Общий контрол разблокировки защищённых разделов PIN-кодом.</summary>
    public PinUnlockViewModel PinUnlock { get; }

    /// <summary>Координатор секций «Лимиты», «Приложения», «Статистика», «Telegram» и «PIN».</summary>
    public SettingsSectionsViewModel Settings { get; }

    public AgentSessionInfo Session => _session;

    public bool IsAdministrator => _session.IsAdministrator;

    public string SessionTitle => string.IsNullOrWhiteSpace(_session.UserName)
        ? $"Сеанс {_session.SessionId}"
        : $"{_session.UserName} · сеанс {_session.SessionId}";

    public string RoleText => IsAdministrator ? "Родитель-администратор" : "Ребёнок";

    public MainWindowSection SelectedSection
    {
        get => _selectedSection;
        set
        {
            if (_selectedSection == value)
            {
                return;
            }

            if (value == MainWindowSection.Updates && !IsAdministrator)
            {
                return;
            }

            if (_selectedSection == MainWindowSection.Limits
                && value != MainWindowSection.Limits
                && !ConfirmDiscardLimitsChanges(
                    "В разделе «Лимиты» есть несохранённые изменения. " +
                    "Перейти в другой раздел без сохранения?"))
            {
                // Возвращаем визуальное выделение списка на прежний раздел.
                OnPropertyChanged();
                return;
            }

            _selectedSection = value;
            Settings.Telegram.SetActive(value == MainWindowSection.Telegram);
            Settings.Updates.SetActive(value == MainWindowSection.Updates);
            OnPropertyChanged();
            PinUnlock.ClearInput();
            PinUnlock.Hint = BuildHint(SelectedSectionItem.Title);
            OnPropertyChanged(nameof(SelectedSectionItem));
            OnPropertyChanged(nameof(RequiresPinUnlock));

            if (IsUnlocked
                && SelectedSectionItem.IsProtected
                && !Settings.IsLoaded
                && !IsLoadingSections)
            {
                _ = EnsureSectionsLoadedAsync(PinUnlock.VerifiedPin, CancellationToken.None);
            }
        }
    }

    public MainWindowSectionItem SelectedSectionItem => Sections
        .First(item => item.Section == _selectedSection);

    /// <summary>Доступ к защищённым разделам открыт: администратор или введён PIN.</summary>
    public bool IsUnlocked => PinUnlock.IsUnlocked;

    /// <summary>Текущий выбранный раздел требует ввода PIN.</summary>
    public bool RequiresPinUnlock => !IsUnlocked && SelectedSectionItem.IsProtected;

    /// <summary>PIN, подтверждённый службой в этом окне; администратору не нужен.</summary>
    public string? VerifiedPin => PinUnlock.VerifiedPin;

    /// <summary>Введённый в окне PIN до подтверждения; очищается после успеха и смены раздела.</summary>
    public string UnlockPin
    {
        get => PinUnlock.Pin;
        set
        {
            PinUnlock.Pin = value;
            OnPropertyChanged();
        }
    }

    public string UnlockError => PinUnlock.Error;

    public bool IsUnlocking => PinUnlock.IsUnlocking;

    /// <summary>Идёт загрузка секций после разблокировки или при открытии администратором.</summary>
    public bool IsLoadingSections
    {
        get => _isLoadingSections;
        private set => SetProperty(ref _isLoadingSections, value);
    }

    /// <summary>В разделе «Лимиты» есть несохранённые изменения (для общего предупреждения).</summary>
    public bool HasUnsavedLimitsChanges => Settings.Limits.HasUnsavedChanges;

    /// <summary>Переход из «Обзора» в раздел «Лимиты».</summary>
    public RelayCommand NavigateToLimitsCommand { get; }

    /// <summary>Разблокировка защищённых разделов PIN из поля ввода окна.</summary>
    public AsyncRelayCommand UnlockCommand => PinUnlock.UnlockCommand;

    /// <summary>Загружает секции для администратора; ребёнку данные нужны только после PIN.</summary>
    public Task<bool> InitializeAsync(CancellationToken cancellationToken = default)
    {
        if (!IsAdministrator)
        {
            return Task.FromResult(Settings.IsLoaded);
        }

        return EnsureSectionsLoadedAsync(null, cancellationToken);
    }

    /// <summary>Переход в раздел по запросу из трея или из другого раздела.</summary>
    public void SelectSettingsTab(SettingsTab tab)
    {
        SelectedSection = tab switch
        {
            SettingsTab.Limits => MainWindowSection.Limits,
            SettingsTab.Applications => MainWindowSection.Applications,
            SettingsTab.Statistics => MainWindowSection.Statistics,
            SettingsTab.Telegram => MainWindowSection.Telegram,
            SettingsTab.Updates => MainWindowSection.Updates,
            SettingsTab.Pin => MainWindowSection.Pin,
            _ => throw new ArgumentOutOfRangeException(
                nameof(tab),
                tab,
                "Неизвестная вкладка настроек."),
        };
    }

    /// <summary>
    /// Проверяет PIN службой и разблокирует защищённые разделы до закрытия окна.
    /// Пустой PIN и неверный формат отклоняются локально; неверный или заблокированный —
    /// с текстом ошибки службы.
    /// </summary>
    public Task<bool> UnlockAsync(
        string? pin,
        CancellationToken cancellationToken = default) =>
        PinUnlock.UnlockAsync(pin, cancellationToken);

    /// <summary>Сбрасывает подтверждённый PIN (например, при закрытии окна).</summary>
    public void Lock() => PinUnlock.Lock();

    /// <summary>Останавливает фоновый опрос секций при закрытии окна.</summary>
    public void Dispose() => Settings.Dispose();

    /// <summary>
    /// Allows the window to close during an external shutdown without asking
    /// about unsaved limit changes.
    /// </summary>
    public void PrepareForShutdown()
    {
        _shutdownPrepared = true;
    }

    /// <summary>
    /// Подтверждает уход из раздела «Лимиты» или закрытие окна с несохранёнными
    /// изменениями. Без диалога подтверждения не блокирует действие.
    /// </summary>
    public bool ConfirmDiscardLimitsChanges(string message)
    {
        if (_shutdownPrepared || !Settings.Limits.HasUnsavedChanges)
        {
            return true;
        }

        return _confirmations?.Confirm("Несохранённые изменения", message) ?? true;
    }

    private Task<bool> EnsureSectionsLoadedAsync(string? verifiedPin, CancellationToken cancellationToken)
    {
        if (Settings.IsLoaded)
        {
            return Task.FromResult(true);
        }

        if (_sectionsLoadTask is not null)
        {
            return _sectionsLoadTask;
        }

        var completion = new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        _sectionsLoadTask = completion.Task;
        _ = RunLoadSectionsAsync(verifiedPin, cancellationToken, completion);
        return completion.Task;
    }

    private async Task RunLoadSectionsAsync(
        string? verifiedPin,
        CancellationToken cancellationToken,
        TaskCompletionSource<bool> completion)
    {
        IsLoadingSections = true;
        try
        {
            var loaded = await Settings.InitializeAsync(verifiedPin, cancellationToken)
                .ConfigureAwait(true);
            completion.TrySetResult(loaded);
        }
        catch (OperationCanceledException)
        {
            // Закрытие окна во время загрузки — штатный сценарий.
            completion.TrySetResult(false);
        }
        catch (Exception ex)
        {
            // Сбой загрузки не должен ронять окно; подробности уже в LoadError секций.
            System.Diagnostics.Debug.WriteLine(
                $"TimeGuard: ошибка загрузки разделов настроек: {ex.Message}");
            completion.TrySetResult(false);
        }
        finally
        {
            IsLoadingSections = false;
            _sectionsLoadTask = null;
        }
    }

    private async Task OnUnlockedAsync(string pin, CancellationToken cancellationToken)
    {
        await EnsureSectionsLoadedAsync(pin, cancellationToken).ConfigureAwait(true);
    }

    private void OnPinUnlockPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(PinUnlockViewModel.IsUnlocked):
                OnPropertyChanged(nameof(IsUnlocked));
                OnPropertyChanged(nameof(RequiresPinUnlock));
                break;
            case nameof(PinUnlockViewModel.VerifiedPin):
                OnPropertyChanged(nameof(VerifiedPin));
                break;
            case nameof(PinUnlockViewModel.Pin):
                OnPropertyChanged(nameof(UnlockPin));
                break;
            case nameof(PinUnlockViewModel.Error):
                OnPropertyChanged(nameof(UnlockError));
                break;
            case nameof(PinUnlockViewModel.IsUnlocking):
                OnPropertyChanged(nameof(IsUnlocking));
                break;
        }
    }

    private void OnLimitsPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SettingsLimitsViewModel.HasUnsavedChanges))
        {
            OnPropertyChanged(nameof(HasUnsavedLimitsChanges));
        }
    }

    private static string BuildHint(string sectionTitle) =>
        $"Введите PIN родителя, чтобы открыть раздел «{sectionTitle}».";
}
