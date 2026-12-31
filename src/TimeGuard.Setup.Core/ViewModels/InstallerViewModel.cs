using System.Collections.ObjectModel;
using TimeGuard.Setup.Core.Installation;
using TimeGuard.Setup.Core.Logging;
using TimeGuard.Setup.Core.Security;

namespace TimeGuard.Setup.Core.ViewModels;

/// <summary>Страницы мастера установки.</summary>
public enum InstallerPage
{
    Welcome,
    Pin,
    Progress,
    Finish,
    Error,
}

/// <summary>
/// ViewModel мастера установки: приветствие, необязательный PIN, прогресс по этапам,
/// итог или ошибка. Вся логика шагов — в <see cref="InstallationOrchestrator"/>.
/// </summary>
public sealed class InstallerViewModel : ObservableObject
{
    private readonly IInstallationProbe _probe;
    private readonly SetupPaths _paths;
    private readonly ISetupLog _log;
    private readonly IShellLauncher _launcher;
    private readonly Func<InstallRequest, IProgress<SetupProgressEvent>?, CancellationToken, Task<InstallResult>> _installOperation;
    private readonly SynchronizationContext? _uiContext;
    private readonly Dictionary<SetupStepKind, SetupStepItem> _stepMap = new();

    private InstallerPage _page = InstallerPage.Welcome;
    private string _welcomeMessage = string.Empty;
    private string _existingDetails = string.Empty;
    private bool _isReinstall;
    private bool _pinAlreadySet;
    private bool _canSetPin = true;
    private string _pin = string.Empty;
    private string _confirmPin = string.Empty;
    private string _pinError = string.Empty;
    private bool _createDesktopShortcut;
    private double _overallProgress;
    private string _currentOperation = string.Empty;
    private string _resultTitle = string.Empty;
    private string _resultMessage = string.Empty;
    private string _pinResultMessage = string.Empty;
    private string _errorMessage = string.Empty;
    private bool _isBusy;
    private string _logFilePath = string.Empty;

    public InstallerViewModel(
        IInstallationProbe probe,
        SetupPaths paths,
        string version,
        ISetupLog log,
        IShellLauncher launcher,
        Func<InstallRequest, IProgress<SetupProgressEvent>?, CancellationToken, Task<InstallResult>> installOperation,
        IEnumerable<SetupStepDefinition>? steps = null)
    {
        _probe = probe ?? throw new ArgumentNullException(nameof(probe));
        _paths = paths ?? throw new ArgumentNullException(nameof(paths));
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _launcher = launcher ?? throw new ArgumentNullException(nameof(launcher));
        _installOperation = installOperation ?? throw new ArgumentNullException(nameof(installOperation));
        Version = string.IsNullOrWhiteSpace(version) ? "1.0.0" : version;
        _logFilePath = log.FilePath ?? string.Empty;
        _uiContext = SynchronizationContext.Current;

        foreach (var definition in steps ?? SetupSteps.Installation)
        {
            var item = new SetupStepItem(definition);
            Steps.Add(item);
            _stepMap[definition.Kind] = item;
        }

        NextCommand = new AsyncRelayCommand(
            GoNextAsync,
            () => !IsBusy,
            ex => ErrorMessage = ex.Message);
        BackToWelcomeCommand = new RelayCommand(() => Page = InstallerPage.Welcome, () => !IsBusy);
        SkipPinCommand = new AsyncRelayCommand(
            () => StartInstallAsync(null),
            () => !IsBusy,
            ex => ErrorMessage = ex.Message);
        InstallWithPinCommand = new AsyncRelayCommand(
            InstallWithPinAsync,
            () => !IsBusy,
            ex => ErrorMessage = ex.Message);
        OpenLogCommand = new RelayCommand(OpenLog, () => !string.IsNullOrWhiteSpace(LogFilePath));
        CloseCommand = new RelayCommand(() => CloseRequested?.Invoke(true), () => !IsBusy);
        FinishCommand = new RelayCommand(() => CloseRequested?.Invoke(true), () => !IsBusy);
    }

    /// <summary>Запрос закрытия окна: true — успех, false — ошибка/отмена.</summary>
    public event Action<bool?>? CloseRequested;

    public string Version { get; }

    public ObservableCollection<SetupStepItem> Steps { get; } = [];

    public AsyncRelayCommand NextCommand { get; }

    public RelayCommand BackToWelcomeCommand { get; }

    public AsyncRelayCommand SkipPinCommand { get; }

    public AsyncRelayCommand InstallWithPinCommand { get; }

    public RelayCommand OpenLogCommand { get; }

    public RelayCommand CloseCommand { get; }

    public RelayCommand FinishCommand { get; }

    public InstallerPage Page
    {
        get => _page;
        private set
        {
            if (SetProperty(ref _page, value))
            {
                OnPropertyChanged(nameof(IsWelcomePage));
                OnPropertyChanged(nameof(IsPinPage));
                OnPropertyChanged(nameof(IsProgressPage));
                OnPropertyChanged(nameof(IsFinishPage));
                OnPropertyChanged(nameof(IsErrorPage));
                NextCommand.RaiseCanExecuteChanged();
                BackToWelcomeCommand.RaiseCanExecuteChanged();
                SkipPinCommand.RaiseCanExecuteChanged();
                InstallWithPinCommand.RaiseCanExecuteChanged();
                CloseCommand.RaiseCanExecuteChanged();
                FinishCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public bool IsWelcomePage => Page == InstallerPage.Welcome;

    public bool IsPinPage => Page == InstallerPage.Pin;

    public bool IsProgressPage => Page == InstallerPage.Progress;

    public bool IsFinishPage => Page == InstallerPage.Finish;

    public bool IsErrorPage => Page == InstallerPage.Error;

    public string InstanceInfo => $"Версия установщика: {Version}";

    public string InstallDirectory => _paths.InstallDirectory;

    public string DataDirectory => _paths.DataDirectory;

    public bool IsReinstall
    {
        get => _isReinstall;
        private set => SetProperty(ref _isReinstall, value);
    }

    public bool PinAlreadySet
    {
        get => _pinAlreadySet;
        private set
        {
            if (SetProperty(ref _pinAlreadySet, value))
            {
                OnPropertyChanged(nameof(PinHint));
            }
        }
    }

    public bool CanSetPin
    {
        get => _canSetPin;
        private set => SetProperty(ref _canSetPin, value);
    }

    public string WelcomeMessage
    {
        get => _welcomeMessage;
        private set => SetProperty(ref _welcomeMessage, value);
    }

    public string ExistingDetails
    {
        get => _existingDetails;
        private set => SetProperty(ref _existingDetails, value);
    }

    public string PinHint => PinAlreadySet
        ? "PIN уже задан ранее. Установщик сохранит его без изменений."
        : "Необязательно: задайте PIN из 4–8 цифр для защиты настроек и добавления времени. PIN можно задать позже в окне настроек.";

    public string Pin
    {
        get => _pin;
        set
        {
            if (SetProperty(ref _pin, value ?? string.Empty) && PinError.Length > 0)
            {
                PinError = string.Empty;
            }
        }
    }

    public string ConfirmPin
    {
        get => _confirmPin;
        set
        {
            if (SetProperty(ref _confirmPin, value ?? string.Empty) && PinError.Length > 0)
            {
                PinError = string.Empty;
            }
        }
    }

    public string PinError
    {
        get => _pinError;
        private set
        {
            if (SetProperty(ref _pinError, value))
            {
                OnPropertyChanged(nameof(HasPinError));
            }
        }
    }

    public bool HasPinError => !string.IsNullOrEmpty(PinError);

    public bool CreateDesktopShortcut
    {
        get => _createDesktopShortcut;
        set => SetProperty(ref _createDesktopShortcut, value);
    }

    public double OverallProgress
    {
        get => _overallProgress;
        private set
        {
            if (SetProperty(ref _overallProgress, Math.Clamp(value, 0, 1)))
            {
                OnPropertyChanged(nameof(ProgressPercentText));
            }
        }
    }

    public string ProgressPercentText => $"{Math.Round(OverallProgress * 100)}%";

    public string CurrentOperation
    {
        get => _currentOperation;
        private set => SetProperty(ref _currentOperation, value);
    }

    public string ResultTitle
    {
        get => _resultTitle;
        private set => SetProperty(ref _resultTitle, value);
    }

    public string ResultMessage
    {
        get => _resultMessage;
        private set => SetProperty(ref _resultMessage, value);
    }

    public string PinResultMessage
    {
        get => _pinResultMessage;
        private set
        {
            if (SetProperty(ref _pinResultMessage, value))
            {
                OnPropertyChanged(nameof(HasPinResultMessage));
            }
        }
    }

    public bool HasPinResultMessage => !string.IsNullOrEmpty(PinResultMessage);

    public string ErrorMessage
    {
        get => _errorMessage;
        private set => SetProperty(ref _errorMessage, value);
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                OnPropertyChanged(nameof(CanCloseWindow));
                NextCommand.RaiseCanExecuteChanged();
                BackToWelcomeCommand.RaiseCanExecuteChanged();
                SkipPinCommand.RaiseCanExecuteChanged();
                InstallWithPinCommand.RaiseCanExecuteChanged();
                CloseCommand.RaiseCanExecuteChanged();
                FinishCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public bool CanCloseWindow => !IsBusy;

    public string LogFilePath
    {
        get => _logFilePath;
        private set
        {
            if (SetProperty(ref _logFilePath, value))
            {
                OnPropertyChanged(nameof(HasLogFile));
                OpenLogCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public bool HasLogFile => !string.IsNullOrWhiteSpace(LogFilePath);

    public InstallResult? LastResult { get; private set; }

    /// <summary>Определяет существующую установку и подготавливает страницу приветствия.</summary>
    public void Initialize()
    {
        var existing = _probe.Detect(_paths);
        IsReinstall = existing.IsInstalled;
        PinAlreadySet = existing.PinSet;
        CanSetPin = !existing.PinSet;

        if (!existing.IsInstalled)
        {
            WelcomeMessage =
                "Программа будет установлена в Program Files, служба TimeGuardSvc — зарегистрирована " +
                "и запущена. Ярлык «Настройки TimeGuard» появится в общем меню «Пуск».";
            ExistingDetails = string.Empty;
        }
        else
        {
            var version = string.IsNullOrWhiteSpace(existing.RegisteredVersion)
                ? "версия не указана"
                : $"версия {existing.RegisteredVersion}";
            WelcomeMessage =
                "Обнаружена существующая установка TimeGuard. Файлы программы будут заменены, " +
                "служба перезапущена. Данные, настройки, статистика и PIN сохранятся.";
            ExistingDetails =
                $"Текущая установка: {version}; каталог: {_paths.InstallDirectory}; " +
                $"данные: {_paths.DataDirectory}" +
                (existing.PinSet ? "; PIN уже задан." : "; PIN не задан.");
        }

        Page = InstallerPage.Welcome;
    }

    /// <summary>Переход со страницы приветствия: к вводу PIN или сразу к установке.</summary>
    public async Task GoNextAsync()
    {
        if (CanSetPin)
        {
            Page = InstallerPage.Pin;
            return;
        }

        await StartInstallAsync(null).ConfigureAwait(true);
    }

    /// <summary>Проверяет введённый PIN и запускает установку с ним.</summary>
    public async Task<bool> InstallWithPinAsync()
    {
        var validation = PinSetupPolicy.ValidateWithConfirmation(Pin, ConfirmPin);
        if (!validation.IsValid)
        {
            PinError = validation.ErrorMessage ?? "Некорректный PIN.";
            return false;
        }

        var result = await StartInstallAsync(Pin).ConfigureAwait(true);
        return result.Succeeded;
    }

    /// <summary>Запускает установку (используется также командой «Пропустить» и тихим режимом).</summary>
    public async Task<InstallResult> StartInstallAsync(string? pin, CancellationToken cancellationToken = default)
    {
        if (IsBusy)
        {
            throw new InvalidOperationException("Установка уже выполняется.");
        }

        IsBusy = true;
        PinError = string.Empty;
        ErrorMessage = string.Empty;
        PinResultMessage = string.Empty;
        LastResult = null;
        OverallProgress = 0;
        CurrentOperation = string.Empty;
        foreach (var step in Steps)
        {
            step.Update(SetupStepStatus.Pending, 0, string.Empty);
        }

        Page = InstallerPage.Progress;
        CurrentOperation = "Подготовка к установке…";
        var progress = new InlineProgress<SetupProgressEvent>(OnProgress);

        try
        {
            var result = await _installOperation(
                    new InstallRequest(Version, string.IsNullOrEmpty(pin) ? null : pin, CreateDesktopShortcut),
                    progress,
                    cancellationToken)
                .ConfigureAwait(true);
            LastResult = result;
            LogFilePath = _log.FilePath ?? LogFilePath;

            if (result.Succeeded)
            {
                OverallProgress = 1;
                ResultTitle = IsReinstall ? "TimeGuard обновлён" : "TimeGuard установлен";
                ResultMessage =
                    $"Служба {SetupConstants.ServiceName} запущена. Ярлык «Настройки TimeGuard» создан в меню «Пуск»" +
                    (CreateDesktopShortcut ? " и на рабочем столе." : ".");
                if (!string.IsNullOrWhiteSpace(result.PinMessage))
                {
                    PinResultMessage = result.PinMessage;
                }
                else if (result.PinRequested && result.PinSet)
                {
                    PinResultMessage = "PIN установлен.";
                }
                else if (!result.PinRequested)
                {
                    PinResultMessage = "PIN не задавался. Его можно задать позже в окне настроек (в сеансе администратора).";
                }

                CurrentOperation = "Готово";
                Page = InstallerPage.Finish;
            }
            else
            {
                ErrorMessage = result.ErrorMessage ?? "Не удалось установить TimeGuard.";
                ResultTitle = "Установка не выполнена";
                ResultMessage = result.RollbackAttempted
                    ? "Изменения отменены (насколько это возможно). Подробности — в журнале установки."
                    : "Подробности — в журнале установки.";
                CurrentOperation = "Ошибка";
                Page = InstallerPage.Error;
            }

            return result;
        }
        catch (OperationCanceledException)
        {
            ErrorMessage = "Установка отменена.";
            ResultTitle = "Установка отменена";
            Page = InstallerPage.Error;
            return new InstallResult(false, ErrorMessage, false, false, null, RollbackAttempted: false);
        }
        catch (Exception ex)
        {
            // Исключение до/вне оркестратора (например, открытие payload) — показываем пользователю.
            _log.Error("Непредвиденная ошибка установщика.", ex);
            ErrorMessage = $"Непредвиденная ошибка установщика: {ex.Message}";
            ResultTitle = "Установка не выполнена";
            ResultMessage = "Подробности — в журнале установки.";
            Page = InstallerPage.Error;
            return new InstallResult(false, ErrorMessage, false, false, null, RollbackAttempted: false);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void OnProgress(SetupProgressEvent progress)
    {
        Dispatch(() =>
        {
            if (!_stepMap.TryGetValue(progress.Step, out var item))
            {
                return;
            }

            item.Update(progress.Status, progress.StepFraction, progress.Detail);
            OverallProgress = progress.OverallProgress;

            if (progress.Status == SetupStepStatus.Running)
            {
                CurrentOperation = string.IsNullOrWhiteSpace(progress.Detail)
                    ? item.Title
                    : $"{item.Title}: {progress.Detail}";
            }
            else if (progress.Status is SetupStepStatus.Failed or SetupStepStatus.Warning)
            {
                CurrentOperation = string.IsNullOrWhiteSpace(progress.Detail)
                    ? item.Title
                    : $"{item.Title}: {progress.Detail}";
            }
        });
    }

    private void OpenLog()
    {
        if (string.IsNullOrWhiteSpace(LogFilePath))
        {
            return;
        }

        try
        {
            _launcher.OpenFile(LogFilePath);
        }
        catch (Exception ex)
        {
            _log.Warn($"Не удалось открыть журнал: {ex.Message}");
        }
    }

    private void Dispatch(Action action)
    {
        if (_uiContext is null || ReferenceEquals(SynchronizationContext.Current, _uiContext))
        {
            action();
        }
        else
        {
            _uiContext.Post(_ => action(), null);
        }
    }
}
