using TimeGuard.Agent;
using TimeGuard.App.Core.Services;
using TimeGuard.Ipc.Contracts;

namespace TimeGuard.App.Core.ViewModels;

/// <summary>
/// Координатор секций главного окна: объединяет лимиты, приложения, статистику,
/// Telegram и PIN, загружает начальный снимок статуса и передаёт подтверждённый
/// PIN ребёнка в защищённые секции.
/// </summary>
public sealed class SettingsSectionsViewModel : ObservableObject, IDisposable
{
    private readonly IAgentServiceClient _client;
    private readonly AgentSessionInfo _session;
    private string _loadError = string.Empty;

    public SettingsSectionsViewModel(
        AgentSessionInfo session,
        IAgentServiceClient client,
        IFilePickerService filePicker,
        IApplicationIconProvider iconProvider,
        IClipboardService? clipboard = null,
        TimeProvider? timeProvider = null,
        IExternalLinkService? linkService = null,
        IUpdateDownloader? updateDownloader = null,
        IUpdateFileVerifier? updateFileVerifier = null,
        IUpdateFileStore? updateFileStore = null,
        IUpdateInstallerLauncher? updateInstallerLauncher = null,
        Action? shutdownApp = null,
        IUiDispatcher? uiDispatcher = null)
    {
        _session = session ?? throw new ArgumentNullException(nameof(session));
        _client = client ?? throw new ArgumentNullException(nameof(client));
        ArgumentNullException.ThrowIfNull(filePicker);
        ArgumentNullException.ThrowIfNull(iconProvider);
        var effectiveLinkService = linkService ?? new UnavailableExternalLinkService();
        Limits = new SettingsLimitsViewModel(client);
        Applications = new SettingsApplicationsViewModel(client, filePicker, iconProvider);
        Statistics = new StatisticsViewModel(client, iconProvider);
        Telegram = new SettingsTelegramViewModel(
            client,
            clipboard ?? new UnavailableClipboardService(),
            timeProvider,
            effectiveLinkService);
        Updates = new SettingsUpdatesViewModel(
            session,
            client,
            updateDownloader ?? new UnavailableUpdateDownloader(),
            updateFileVerifier ?? new UnavailableUpdateFileVerifier(),
            updateFileStore ?? new UnavailableUpdateFileStore(),
            updateInstallerLauncher ?? new UnavailableUpdateInstallerLauncher(),
            timeProvider,
            effectiveLinkService,
            shutdownApp,
            uiDispatcher);
        Pin = new SettingsPinViewModel(client, session);

        // Чекбокс «Показывать системные приложения» общий для разделов
        // «Приложения» и «Статистика».
        var syncingFilter = false;
        Applications.PropertyChanged += (_, args) =>
        {
            if (syncingFilter
                || args.PropertyName != nameof(SettingsApplicationsViewModel.ShowSystemApplications))
            {
                return;
            }

            syncingFilter = true;
            try
            {
                Statistics.ShowSystemApplications = Applications.ShowSystemApplications;
            }
            finally
            {
                syncingFilter = false;
            }
        };
        Statistics.PropertyChanged += (_, args) =>
        {
            if (syncingFilter
                || args.PropertyName != nameof(StatisticsViewModel.ShowSystemApplications))
            {
                return;
            }

            syncingFilter = true;
            try
            {
                Applications.ShowSystemApplications = Statistics.ShowSystemApplications;
            }
            finally
            {
                syncingFilter = false;
            }
        };
    }

    public SettingsLimitsViewModel Limits { get; }

    public SettingsApplicationsViewModel Applications { get; }

    public StatisticsViewModel Statistics { get; }

    public SettingsTelegramViewModel Telegram { get; }

    public SettingsUpdatesViewModel Updates { get; }

    public SettingsPinViewModel Pin { get; }

    public string SessionTitle =>
        string.IsNullOrWhiteSpace(_session.UserName)
            ? $"Сеанс {_session.SessionId}"
            : $"{_session.UserName} · сеанс {_session.SessionId}";

    public string RoleText => _session.IsAdministrator
        ? "Родитель-администратор (настройки без PIN)"
        : "Ребёнок (настройки подтверждены PIN)";

    public string LoadError
    {
        get => _loadError;
        private set
        {
            if (SetProperty(ref _loadError, value))
            {
                OnPropertyChanged(nameof(HasLoadError));
            }
        }
    }

    public bool HasLoadError => !string.IsNullOrWhiteSpace(_loadError);

    public bool IsLoaded { get; private set; }

    public async Task<bool> InitializeAsync(
        string? verifiedPin,
        CancellationToken cancellationToken = default)
    {
        IsLoaded = false;
        LoadError = string.Empty;

        var statusResponse = await AgentCommandRunner.ExecuteAsync(
                () => _client.GetStatusAsync(cancellationToken))
            .ConfigureAwait(true);
        if (!statusResponse.Success || statusResponse.Status is null)
        {
            LoadError = statusResponse.Success
                ? "Служба не вернула статус."
                : AgentCommandRunner.GetErrorMessage(statusResponse);
            return false;
        }

        var status = statusResponse.Status;
        if (status.Accounting is null || status.Settings is null)
        {
            LoadError = "Служба вернула неполный снимок настроек.";
            return false;
        }

        Limits.Initialize(status, verifiedPin);
        Applications.Initialize(status, verifiedPin);
        Statistics.SetSystemRoot(status.Settings.SystemRoot);
        Pin.Initialize(status, verifiedPin);

        var telegramResponse = await AgentCommandRunner.ExecuteAsync(
                () => _client.GetTelegramSettingsAsync(verifiedPin, cancellationToken))
            .ConfigureAwait(true);
        var telegramOk = telegramResponse.Success
                         && telegramResponse.TelegramSettings is not null;
        var telegramError = string.Empty;
        if (telegramOk)
        {
            Telegram.Initialize(telegramResponse.TelegramSettings, verifiedPin);
        }
        else
        {
            telegramError = telegramResponse.Success
                ? "Служба не вернула настройки Telegram."
                : AgentCommandRunner.GetErrorMessage(telegramResponse);
            Telegram.Initialize(null, verifiedPin, telegramError);
        }

        var applicationsOk = await Applications.RefreshApplicationsAsync(
            userInitiated: false,
            cancellationToken).ConfigureAwait(true);
        var statisticsOk = await Statistics.LoadAsync(
            cancellationToken: cancellationToken).ConfigureAwait(true);

        if (_session.IsAdministrator)
        {
            await Updates.InitializeAsync(cancellationToken).ConfigureAwait(true);
        }

        if (!telegramOk || !applicationsOk || !statisticsOk)
        {
            var errors = new List<string>();
            if (!telegramOk && !string.IsNullOrWhiteSpace(telegramError))
            {
                errors.Add(telegramError);
            }

            if (!applicationsOk && !string.IsNullOrWhiteSpace(Applications.StatusMessage))
            {
                errors.Add(Applications.StatusMessage);
            }

            if (!statisticsOk && !string.IsNullOrWhiteSpace(Statistics.StatusMessage))
            {
                errors.Add(Statistics.StatusMessage);
            }

            LoadError = string.Join(" ", errors);
        }

        IsLoaded = true;
        return true;
    }

    public void Dispose()
    {
        Telegram.Dispose();
        Updates.Dispose();
    }
}
