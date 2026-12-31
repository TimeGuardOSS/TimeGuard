using System.Collections.ObjectModel;
using TimeGuard.Agent;
using TimeGuard.App.Core.Commands;
using TimeGuard.App.Core.Formatting;
using TimeGuard.App.Core.Services;
using TimeGuard.Core;
using TimeGuard.Ipc.Contracts;

namespace TimeGuard.App.Core.ViewModels;

/// <summary>
/// Секция приложений в настройках: свежие и запущенные приложения, выбор .exe,
/// установка статусов «безлимит»/«запрет», удаление пользовательских правил и
/// список системных правил по умолчанию (защищены от изменения из UI).
/// </summary>
public sealed class SettingsApplicationsViewModel : ObservableObject
{
    private static readonly ApplicationSortOption DefaultSortOption =
        new(ApplicationSortMode.Default, "По умолчанию");

    private static readonly ApplicationSortOption NameSortOption =
        new(ApplicationSortMode.Name, "По имени");

    private static readonly ApplicationSortOption LastSeenSortOption =
        new(ApplicationSortMode.LastSeen, "По последнему наблюдению");

    private readonly IAgentServiceClient _client;
    private readonly IFilePickerService _filePicker;
    private readonly IApplicationIconProvider _iconProvider;
    private readonly List<ApplicationItemViewModel> _loadedApplications = [];
    private readonly HashSet<string> _expandedPaths = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _collapsedPaths = new(StringComparer.OrdinalIgnoreCase);
    private string? _pin;
    private string _systemRoot = TimeGuardSettings.DefaultSystemRoot;
    private HashSet<string> _systemRulePaths = new(StringComparer.OrdinalIgnoreCase);
    private ApplicationItemViewModel? _selectedApplication;
    private string _newApplicationPath = string.Empty;
    private AppStatus _newApplicationStatus = AppStatus.Unlimited;
    private ChildInheritanceMode _newChildInheritance = ChildInheritanceMode.None;
    private ChildInheritanceMode _selectedChildInheritance = ChildInheritanceMode.None;
    private string _statusMessage = string.Empty;
    private StatusMessageKind _statusKind = StatusMessageKind.None;
    private bool _showSystemApplications;
    private int _hiddenSystemApplicationsCount;
    private string _searchText = string.Empty;
    private ApplicationSortOption _selectedSortOption = DefaultSortOption;

    public SettingsApplicationsViewModel(
        IAgentServiceClient client,
        IFilePickerService filePicker,
        IApplicationIconProvider iconProvider)
    {
        _client = client ?? throw new ArgumentNullException(nameof(client));
        _filePicker = filePicker ?? throw new ArgumentNullException(nameof(filePicker));
        _iconProvider = iconProvider ?? throw new ArgumentNullException(nameof(iconProvider));
        Applications = [];
        SystemDefaults = [];
        StatusOptions = [new(AppStatus.Unlimited, "Безлимитное"), new(AppStatus.Forbidden, "Запрещённое")];
        InheritanceOptions =
        [
            new(ChildInheritanceMode.None, "Не наследовать"),
            new(ChildInheritanceMode.SameFolder, "Только из папки приложения"),
            new(ChildInheritanceMode.AllDescendants, "Все потомки"),
        ];
        SortOptions = [DefaultSortOption, NameSortOption, LastSeenSortOption];

        RefreshCommand = new AsyncRelayCommand(
            () => RefreshApplicationsAsync(userInitiated: true),
            onError: ex => SetStatus(ex.Message, StatusMessageKind.Error));
        PickExeCommand = new RelayCommand(PickExecutable);
        AddNewCommand = new AsyncRelayCommand(
            AddNewAsync,
            () => !string.IsNullOrWhiteSpace(NewApplicationPath),
            ex => SetStatus(ex.Message, StatusMessageKind.Error));
        SetUnlimitedCommand = new AsyncRelayCommand(
            () => SetSelectedStatusAsync(AppStatus.Unlimited),
            () => CanSetSelectedStatus(AppStatus.Unlimited),
            ex => SetStatus(ex.Message, StatusMessageKind.Error));
        SetForbiddenCommand = new AsyncRelayCommand(
            () => SetSelectedStatusAsync(AppStatus.Forbidden),
            () => CanSetSelectedStatus(AppStatus.Forbidden),
            ex => SetStatus(ex.Message, StatusMessageKind.Error));
        SetNormalCommand = new AsyncRelayCommand(
            () => SetSelectedStatusAsync(AppStatus.Normal),
            () => CanSetSelectedStatus(AppStatus.Normal),
            ex => SetStatus(ex.Message, StatusMessageKind.Error));
        RemoveRuleCommand = new AsyncRelayCommand(
            RemoveSelectedRuleAsync,
            () => SelectedApplication is { CanRemoveRule: true },
            ex => SetStatus(ex.Message, StatusMessageKind.Error));
        ApplyChildInheritanceCommand = new AsyncRelayCommand(
            ApplySelectedChildInheritanceAsync,
            () => CanEditSelectedChildInheritance,
            ex => SetStatus(ex.Message, StatusMessageKind.Error));
        ToggleExpandedCommand = new ParameterizedRelayCommand(
            parameter => ToggleExpanded(parameter as ApplicationItemViewModel),
            parameter => parameter is ApplicationItemViewModel { HasChildren: true });
    }

    public ObservableCollection<ApplicationItemViewModel> Applications { get; }

    public ObservableCollection<SystemRuleItemViewModel> SystemDefaults { get; }

    public IReadOnlyList<AppStatusOption> StatusOptions { get; }

    public IReadOnlyList<ChildInheritanceOption> InheritanceOptions { get; }

    public IReadOnlyList<ApplicationSortOption> SortOptions { get; }

    public string AllDescendantsWarningText =>
        "Приложение сможет запускать другие программы без учёта времени.";

    /// <summary>Показывать ли системные приложения в списке наблюдаемых приложений.</summary>
    public bool ShowSystemApplications
    {
        get => _showSystemApplications;
        set
        {
            if (SetProperty(ref _showSystemApplications, value))
            {
                RebuildVisibleApplications();
            }
        }
    }

    /// <summary>Поиск по имени файла и полному пути приложения.</summary>
    public string SearchText
    {
        get => _searchText;
        set
        {
            if (SetProperty(ref _searchText, value ?? string.Empty))
            {
                RebuildVisibleApplications();
            }
        }
    }

    /// <summary>Сортировка строк внутри групп «Ограничиваемые» и «Безлимитные».</summary>
    public ApplicationSortOption SelectedSortOption
    {
        get => _selectedSortOption;
        set
        {
            if (value is not null && SetProperty(ref _selectedSortOption, value))
            {
                RebuildVisibleApplications();
            }
        }
    }

    public int HiddenSystemApplicationsCount
    {
        get => _hiddenSystemApplicationsCount;
        private set
        {
            if (SetProperty(ref _hiddenSystemApplicationsCount, value))
            {
                OnPropertyChanged(nameof(HiddenSystemApplicationsText));
                OnPropertyChanged(nameof(HasHiddenSystemApplications));
                OnPropertyChanged(nameof(EmptyApplicationsText));
            }
        }
    }

    public string HiddenSystemApplicationsText =>
        $"Скрыто системных приложений: {HiddenSystemApplicationsCount}";

    public bool HasHiddenSystemApplications => HiddenSystemApplicationsCount > 0;

    public bool HasNoVisibleApplications => Applications.Count == 0;

    public string EmptyApplicationsText
    {
        get
        {
            if (Applications.Count > 0)
            {
                return string.Empty;
            }

            if (!string.IsNullOrWhiteSpace(_searchText))
            {
                return "По запросу ничего не найдено.";
            }

            if (_loadedApplications.Count == 0)
            {
                return "Список приложений пуст.";
            }

            return HiddenSystemApplicationsCount > 0
                ? "Все приложения скрыты как системные."
                : "Нет приложений для отображения.";
        }
    }

    public ApplicationItemViewModel? SelectedApplication
    {
        get => _selectedApplication;
        set
        {
            if (SetProperty(ref _selectedApplication, value))
            {
                SetUnlimitedCommand.RaiseCanExecuteChanged();
                SetForbiddenCommand.RaiseCanExecuteChanged();
                SetNormalCommand.RaiseCanExecuteChanged();
                RemoveRuleCommand.RaiseCanExecuteChanged();
                SyncSelectedChildInheritance();
            }
        }
    }

    public string NewApplicationPath
    {
        get => _newApplicationPath;
        set
        {
            if (SetProperty(ref _newApplicationPath, value ?? string.Empty))
            {
                AddNewCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public AppStatus NewApplicationStatus
    {
        get => _newApplicationStatus;
        set
        {
            if (SetProperty(ref _newApplicationStatus, value))
            {
                OnPropertyChanged(nameof(IsNewInheritanceVisible));
                OnPropertyChanged(nameof(ShowNewInheritanceWarning));
            }
        }
    }

    /// <summary>Режим наследования для нового безлимитного правила.</summary>
    public ChildInheritanceMode NewChildInheritance
    {
        get => _newChildInheritance;
        set
        {
            if (SetProperty(ref _newChildInheritance, value))
            {
                OnPropertyChanged(nameof(ShowNewInheritanceWarning));
            }
        }
    }

    public bool IsNewInheritanceVisible => NewApplicationStatus == AppStatus.Unlimited;

    public bool ShowNewInheritanceWarning =>
        IsNewInheritanceVisible && NewChildInheritance == ChildInheritanceMode.AllDescendants;

    /// <summary>Режим наследования выбранного безлимитного правила.</summary>
    public ChildInheritanceMode SelectedChildInheritance
    {
        get => _selectedChildInheritance;
        set
        {
            if (SetProperty(ref _selectedChildInheritance, value))
            {
                OnPropertyChanged(nameof(ShowSelectedInheritanceWarning));
                ApplyChildInheritanceCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public bool CanEditSelectedChildInheritance =>
        SelectedApplication is { IsSystemDefault: false, Status: AppStatus.Unlimited, HasOwnRule: true };

    public bool ShowSelectedInheritanceWarning =>
        CanEditSelectedChildInheritance
        && SelectedChildInheritance == ChildInheritanceMode.AllDescendants;

    public string StatusMessage
    {
        get => _statusMessage;
        private set => SetProperty(ref _statusMessage, value);
    }

    public StatusMessageKind StatusKind
    {
        get => _statusKind;
        private set
        {
            if (SetProperty(ref _statusKind, value))
            {
                OnPropertyChanged(nameof(HasStatusMessage));
            }
        }
    }

    public bool HasStatusMessage => StatusKind != StatusMessageKind.None;

    public AsyncRelayCommand RefreshCommand { get; }

    public RelayCommand PickExeCommand { get; }

    public AsyncRelayCommand AddNewCommand { get; }

    public AsyncRelayCommand SetUnlimitedCommand { get; }

    public AsyncRelayCommand SetForbiddenCommand { get; }

    public AsyncRelayCommand SetNormalCommand { get; }

    public AsyncRelayCommand RemoveRuleCommand { get; }

    public AsyncRelayCommand ApplyChildInheritanceCommand { get; }

    public ParameterizedRelayCommand ToggleExpandedCommand { get; }

    public void Initialize(IpcStatusSnapshot status, string? pin = null)
    {
        ArgumentNullException.ThrowIfNull(status);
        _pin = pin;
        _systemRoot = string.IsNullOrWhiteSpace(status.Settings?.SystemRoot)
            ? TimeGuardSettings.DefaultSystemRoot
            : status.Settings.SystemRoot;
        var defaults = DefaultAppRules.Create(_systemRoot);
        _systemRulePaths = new HashSet<string>(
            defaults.Select(rule => rule.Path!).Where(path => !string.IsNullOrWhiteSpace(path)),
            StringComparer.OrdinalIgnoreCase);

        SystemDefaults.Clear();
        foreach (var rule in defaults)
        {
            if (!string.IsNullOrWhiteSpace(rule.Path))
            {
                SystemDefaults.Add(new SystemRuleItemViewModel(
                    rule.Path,
                    _iconProvider.GetIcon(rule.Path)));
            }
        }

        _loadedApplications.Clear();
        _expandedPaths.Clear();
        _collapsedPaths.Clear();
        SetProperty(ref _showSystemApplications, false, nameof(ShowSystemApplications));
        SetProperty(ref _searchText, string.Empty, nameof(SearchText));
        SetProperty(ref _selectedSortOption, DefaultSortOption, nameof(SelectedSortOption));
        SetProperty(ref _newChildInheritance, ChildInheritanceMode.None, nameof(NewChildInheritance));
        OnPropertyChanged(nameof(IsNewInheritanceVisible));
        OnPropertyChanged(nameof(ShowNewInheritanceWarning));
        HiddenSystemApplicationsCount = 0;
        Applications.Clear();
        SelectedApplication = null;
        RebuildVisibleApplications();
        SetStatus(string.Empty, StatusMessageKind.None);
    }

    public async Task<bool> RefreshApplicationsAsync(
        bool userInitiated = false,
        CancellationToken cancellationToken = default)
    {
        var response = await AgentCommandRunner.ExecuteAsync(
                () => _client.GetApplicationsAsync(cancellationToken))
            .ConfigureAwait(true);
        if (!response.Success || response.Applications is null)
        {
            SetStatus(
                response.Success
                    ? "Служба не вернула список приложений."
                    : AgentCommandRunner.GetErrorMessage(response),
                StatusMessageKind.Error);
            return false;
        }

        _loadedApplications.Clear();
        foreach (var item in response.Applications.Items ?? [])
        {
            if (string.IsNullOrWhiteSpace(item.Path))
            {
                continue;
            }

            var isSystemDefault = _systemRulePaths.Contains(item.Path);
            var isSystemApplication = SystemApplicationPolicy.IsSystemApplication(item.Path, _systemRoot);
            _loadedApplications.Add(new ApplicationItemViewModel(
                item,
                isSystemDefault,
                _iconProvider.GetIcon(item.Path),
                isSystemApplication));
        }

        RebuildVisibleApplications();
        if (userInitiated)
        {
            SetStatus("Список приложений обновлён.", StatusMessageKind.Info);
        }

        return true;
    }

    private void RebuildVisibleApplications()
    {
        var selectedPath = SelectedApplication?.Path;
        var result = ApplicationListFilter.Apply(
            _loadedApplications,
            ShowSystemApplications,
            _searchText,
            _selectedSortOption.Mode,
            _expandedPaths,
            _collapsedPaths);

        Applications.Clear();
        foreach (var viewModel in result.Items)
        {
            Applications.Add(viewModel);
        }

        HiddenSystemApplicationsCount = result.HiddenCount;
        SelectedApplication = selectedPath is null
            ? null
            : Applications.FirstOrDefault(
                item => string.Equals(item.Path, selectedPath, StringComparison.OrdinalIgnoreCase));
        OnPropertyChanged(nameof(HasNoVisibleApplications));
        OnPropertyChanged(nameof(EmptyApplicationsText));
    }

    private void ToggleExpanded(ApplicationItemViewModel? application)
    {
        if (application is null || !application.HasChildren)
        {
            return;
        }

        if (application.IsExpanded)
        {
            _expandedPaths.Remove(application.Path);
            _collapsedPaths.Add(application.Path);
        }
        else
        {
            _expandedPaths.Add(application.Path);
            _collapsedPaths.Remove(application.Path);
        }

        RebuildVisibleApplications();
    }

    private void SyncSelectedChildInheritance()
    {
        SetProperty(
            ref _selectedChildInheritance,
            SelectedApplication?.ChildInheritance ?? ChildInheritanceMode.None,
            nameof(SelectedChildInheritance));
        OnPropertyChanged(nameof(ShowSelectedInheritanceWarning));
        OnPropertyChanged(nameof(CanEditSelectedChildInheritance));
        ApplyChildInheritanceCommand.RaiseCanExecuteChanged();
    }

    private void PickExecutable()
    {
        var path = _filePicker.PickExecutableFile();
        if (!string.IsNullOrWhiteSpace(path))
        {
            NewApplicationPath = path.Trim();
            SetStatus($"Выбран файл: {NewApplicationPath}", StatusMessageKind.Info);
        }
    }

    private async Task AddNewAsync()
    {
        var path = NewApplicationPath.Trim();
        if (path.Length == 0)
        {
            SetStatus("Укажите путь к .exe или выберите файл.", StatusMessageKind.Warning);
            return;
        }

        var childInheritance = NewApplicationStatus == AppStatus.Unlimited
            ? NewChildInheritance
            : ChildInheritanceMode.None;
        var response = await AgentCommandRunner.ExecuteAsync(
                () => _client.AddRuleAsync(path, null, NewApplicationStatus, childInheritance, _pin))
            .ConfigureAwait(true);
        if (!response.Success)
        {
            SetStatus(AgentCommandRunner.GetErrorMessage(response), StatusMessageKind.Error);
            return;
        }

        NewApplicationPath = string.Empty;
        NewChildInheritance = ChildInheritanceMode.None;
        if (!await RefreshApplicationsAsync(userInitiated: false).ConfigureAwait(true))
        {
            var refreshError = StatusMessage;
            SetStatus(
                $"Правило добавлено, но список не обновлён: {refreshError}",
                StatusMessageKind.Warning);
            return;
        }

        SelectedApplication = Applications.FirstOrDefault(
            item => string.Equals(item.Path, path, StringComparison.OrdinalIgnoreCase));
        SetStatus(
            $"Правило добавлено: {path} ({AgentFormatting.GetAppStatusText(NewApplicationStatus)}).",
            StatusMessageKind.Success);
    }

    private bool CanSetSelectedStatus(AppStatus status)
    {
        if (SelectedApplication is not { IsSystemDefault: false } selected)
        {
            return false;
        }

        return status == AppStatus.Normal
            ? selected.IsInherited && !selected.HasOwnRule
            : selected.Status != status;
    }

    private async Task SetSelectedStatusAsync(AppStatus status)
    {
        var selected = SelectedApplication;
        if (selected is null)
        {
            SetStatus("Выберите приложение в списке.", StatusMessageKind.Warning);
            return;
        }

        if (selected.IsSystemDefault)
        {
            SetStatus("Системное правило по умолчанию изменить нельзя.", StatusMessageKind.Warning);
            return;
        }

        var response = await AgentCommandRunner.ExecuteAsync(
                () => _client.AddRuleAsync(
                    selected.Path,
                    null,
                    status,
                    ChildInheritanceMode.None,
                    _pin))
            .ConfigureAwait(true);
        if (!response.Success)
        {
            SetStatus(AgentCommandRunner.GetErrorMessage(response), StatusMessageKind.Error);
            return;
        }

        if (!await RefreshApplicationsAsync(userInitiated: false).ConfigureAwait(true))
        {
            var refreshError = StatusMessage;
            SetStatus(
                $"Статус изменён, но список не обновлён: {refreshError}",
                StatusMessageKind.Warning);
            return;
        }

        SelectedApplication = Applications.FirstOrDefault(
            item => string.Equals(item.Path, selected.Path, StringComparison.OrdinalIgnoreCase));
        SetStatus(
            $"Статус изменён: {selected.Path} — {AgentFormatting.GetAppStatusText(status)}.",
            StatusMessageKind.Success);
    }

    private async Task ApplySelectedChildInheritanceAsync()
    {
        var selected = SelectedApplication;
        if (selected is null)
        {
            SetStatus("Выберите безлимитное правило в списке.", StatusMessageKind.Warning);
            return;
        }

        if (!CanEditSelectedChildInheritance)
        {
            SetStatus(
                "Режим наследования доступен только для выбранного безлимитного правила.",
                StatusMessageKind.Warning);
            return;
        }

        var mode = SelectedChildInheritance;
        var response = await AgentCommandRunner.ExecuteAsync(
                () => _client.AddRuleAsync(
                    selected.Path,
                    null,
                    AppStatus.Unlimited,
                    mode,
                    _pin))
            .ConfigureAwait(true);
        if (!response.Success)
        {
            SetStatus(AgentCommandRunner.GetErrorMessage(response), StatusMessageKind.Error);
            return;
        }

        if (!await RefreshApplicationsAsync(userInitiated: false).ConfigureAwait(true))
        {
            var refreshError = StatusMessage;
            SetStatus(
                $"Наследование изменено, но список не обновлён: {refreshError}",
                StatusMessageKind.Warning);
            return;
        }

        SelectedApplication = Applications.FirstOrDefault(
            item => string.Equals(item.Path, selected.Path, StringComparison.OrdinalIgnoreCase));
        SetStatus(
            $"Наследование изменено: {selected.Path} — {AgentFormatting.GetChildInheritanceText(mode)}.",
            StatusMessageKind.Success);
    }

    private async Task RemoveSelectedRuleAsync()
    {
        var selected = SelectedApplication;
        if (selected is null)
        {
            SetStatus("Выберите приложение в списке.", StatusMessageKind.Warning);
            return;
        }

        if (selected.IsSystemDefault)
        {
            SetStatus("Системное правило по умолчанию удалить нельзя.", StatusMessageKind.Warning);
            return;
        }

        if (!selected.CanRemoveRule)
        {
            SetStatus("У приложения нет собственного правила для удаления.", StatusMessageKind.Warning);
            return;
        }

        var response = await AgentCommandRunner.ExecuteAsync(
                () => _client.RemoveRuleAsync(selected.Path, null, null, _pin))
            .ConfigureAwait(true);
        if (!response.Success)
        {
            SetStatus(AgentCommandRunner.GetErrorMessage(response), StatusMessageKind.Error);
            return;
        }

        if (!await RefreshApplicationsAsync(userInitiated: false).ConfigureAwait(true))
        {
            var refreshError = StatusMessage;
            SetStatus(
                $"Правило удалено, но список не обновлён: {refreshError}",
                StatusMessageKind.Warning);
            return;
        }

        SetStatus($"Правило удалено: {selected.Path}.", StatusMessageKind.Success);
    }

    private void SetStatus(string message, StatusMessageKind kind)
    {
        StatusMessage = message;
        StatusKind = string.IsNullOrWhiteSpace(message) ? StatusMessageKind.None : kind;
    }
}
