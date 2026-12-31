using System.Collections.ObjectModel;
using TimeGuard.Setup.Core.Installation;
using TimeGuard.Setup.Core.Logging;

namespace TimeGuard.Setup.Core.ViewModels;

/// <summary>Страницы деинсталлятора.</summary>
public enum UninstallerPage
{
    Confirm,
    Progress,
    Finish,
    Error,
}

/// <summary>
/// ViewModel деинсталлятора: подтверждение с выбором сохранения данных, прогресс
/// по этапам и итог. Логика удаления — в <see cref="UninstallationOrchestrator"/>.
/// </summary>
public sealed class UninstallerViewModel : ObservableObject
{
    private readonly SetupPaths _paths;
    private readonly ISetupLog _log;
    private readonly IShellLauncher _launcher;
    private readonly Func<UninstallRequest, IProgress<SetupProgressEvent>?, CancellationToken, Task<UninstallResult>> _uninstallOperation;
    private readonly SynchronizationContext? _uiContext;
    private readonly Dictionary<SetupStepKind, SetupStepItem> _stepMap = new();

    private UninstallerPage _page = UninstallerPage.Confirm;
    private bool _removeData;
    private double _overallProgress;
    private string _currentOperation = string.Empty;
    private string _resultTitle = string.Empty;
    private string _resultMessage = string.Empty;
    private string _errorMessage = string.Empty;
    private bool _isBusy;
    private string _logFilePath = string.Empty;

    public UninstallerViewModel(
        SetupPaths paths,
        string version,
        ISetupLog log,
        IShellLauncher launcher,
        Func<UninstallRequest, IProgress<SetupProgressEvent>?, CancellationToken, Task<UninstallResult>> uninstallOperation,
        IEnumerable<SetupStepDefinition>? steps = null)
    {
        _paths = paths ?? throw new ArgumentNullException(nameof(paths));
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _launcher = launcher ?? throw new ArgumentNullException(nameof(launcher));
        _uninstallOperation = uninstallOperation ?? throw new ArgumentNullException(nameof(uninstallOperation));
        Version = string.IsNullOrWhiteSpace(version) ? "1.0.0" : version;
        _logFilePath = log.FilePath ?? string.Empty;
        _uiContext = SynchronizationContext.Current;

        foreach (var definition in steps ?? SetupSteps.Uninstallation)
        {
            var item = new SetupStepItem(definition);
            Steps.Add(item);
            _stepMap[definition.Kind] = item;
        }

        CancelCommand = new RelayCommand(() => CloseRequested?.Invoke(false), () => !IsBusy);
        UninstallCommand = new AsyncRelayCommand(
            () => StartUninstallAsync(RemoveData),
            () => !IsBusy,
            ex => ErrorMessage = ex.Message);
        OpenLogCommand = new RelayCommand(OpenLog, () => HasLogFile);
        FinishCommand = new RelayCommand(() => CloseRequested?.Invoke(true), () => !IsBusy);
        CloseCommand = new RelayCommand(() => CloseRequested?.Invoke(Page == UninstallerPage.Finish), () => !IsBusy);
    }

    /// <summary>Запрос закрытия окна: true — удаление выполнено/подтверждено, false — отмена.</summary>
    public event Action<bool?>? CloseRequested;

    public string Version { get; }

    public ObservableCollection<SetupStepItem> Steps { get; } = [];

    public RelayCommand CancelCommand { get; }

    public AsyncRelayCommand UninstallCommand { get; }

    public RelayCommand OpenLogCommand { get; }

    public RelayCommand FinishCommand { get; }

    public RelayCommand CloseCommand { get; }

    public string InstallDirectory => _paths.InstallDirectory;

    public string DataDirectory => _paths.DataDirectory;

    public string RemoveDataLabel =>
        $"Также удалить настройки, статистику и PIN ({_paths.DataDirectory})";

    public string ConfirmMessage =>
        "TimeGuard будет удалён: служба TimeGuardSvc будет остановлена и удалена, процессы агента " +
        "завершены, ярлыки и запись в списке установленных приложений удалены. " +
        "Каталог установки будет удалён после закрытия окна.";

    public UninstallerPage Page
    {
        get => _page;
        private set
        {
            if (SetProperty(ref _page, value))
            {
                OnPropertyChanged(nameof(IsConfirmPage));
                OnPropertyChanged(nameof(IsProgressPage));
                OnPropertyChanged(nameof(IsFinishPage));
                OnPropertyChanged(nameof(IsErrorPage));
                CancelCommand.RaiseCanExecuteChanged();
                UninstallCommand.RaiseCanExecuteChanged();
                FinishCommand.RaiseCanExecuteChanged();
                CloseCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public bool IsConfirmPage => Page == UninstallerPage.Confirm;

    public bool IsProgressPage => Page == UninstallerPage.Progress;

    public bool IsFinishPage => Page == UninstallerPage.Finish;

    public bool IsErrorPage => Page == UninstallerPage.Error;

    public bool RemoveData
    {
        get => _removeData;
        set => SetProperty(ref _removeData, value);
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

    public string ErrorMessage
    {
        get => _errorMessage;
        private set
        {
            if (SetProperty(ref _errorMessage, value))
            {
                OnPropertyChanged(nameof(ErrorDetails));
            }
        }
    }

    public string ErrorDetails => string.IsNullOrWhiteSpace(ErrorMessage)
        ? string.Empty
        : $"Подробности — в журнале удаления. {ErrorMessage}";

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                OnPropertyChanged(nameof(CanCloseWindow));
                CancelCommand.RaiseCanExecuteChanged();
                UninstallCommand.RaiseCanExecuteChanged();
                FinishCommand.RaiseCanExecuteChanged();
                CloseCommand.RaiseCanExecuteChanged();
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

    public UninstallResult? LastResult { get; private set; }

    /// <summary>Запускает удаление. Вызывается командой подтверждения или тихим режимом.</summary>
    public async Task<UninstallResult> StartUninstallAsync(bool removeData, CancellationToken cancellationToken = default)
    {
        if (IsBusy)
        {
            throw new InvalidOperationException("Удаление уже выполняется.");
        }

        IsBusy = true;
        RemoveData = removeData;
        LastResult = null;
        ErrorMessage = string.Empty;
        OverallProgress = 0;
        CurrentOperation = "Подготовка к удалению…";
        foreach (var step in Steps)
        {
            step.Update(SetupStepStatus.Pending, 0, string.Empty);
        }

        Page = UninstallerPage.Progress;
        var progress = new InlineProgress<SetupProgressEvent>(OnProgress);

        try
        {
            var result = await _uninstallOperation(new UninstallRequest(removeData), progress, cancellationToken)
                .ConfigureAwait(true);
            LastResult = result;
            LogFilePath = _log.FilePath ?? LogFilePath;

            if (result.Succeeded)
            {
                OverallProgress = 1;
                ResultTitle = "TimeGuard удалён";
                ResultMessage =
                    "Служба и запись в списке приложений удалены. Файлы программы будут удалены " +
                    "сразу после закрытия этого окна." +
                    (removeData
                        ? " Настройки, статистика и PIN удалены."
                        : $" Настройки, статистика и PIN сохранены в {_paths.DataDirectory}.");
                CurrentOperation = "Готово";
                Page = UninstallerPage.Finish;
            }
            else
            {
                ErrorMessage = result.ErrorMessage ?? "Не удалось удалить TimeGuard.";
                ResultTitle = "Удаление не выполнено";
                CurrentOperation = "Ошибка";
                Page = UninstallerPage.Error;
            }

            return result;
        }
        catch (OperationCanceledException)
        {
            ErrorMessage = "Удаление отменено.";
            ResultTitle = "Удаление отменено";
            Page = UninstallerPage.Error;
            return new UninstallResult(false, ErrorMessage);
        }
        catch (Exception ex)
        {
            _log.Error("Непредвиденная ошибка деинсталлятора.", ex);
            ErrorMessage = $"Непредвиденная ошибка деинсталлятора: {ex.Message}";
            ResultTitle = "Удаление не выполнено";
            Page = UninstallerPage.Error;
            return new UninstallResult(false, ErrorMessage);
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
            if (progress.Status is SetupStepStatus.Running or SetupStepStatus.Failed)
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
