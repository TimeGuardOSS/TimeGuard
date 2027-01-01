using System;
using System.ComponentModel;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using System.Windows;
using TimeGuard.Agent;
using TimeGuard.App.Core.Services;
using TimeGuard.App.Core.ViewModels;
using TimeGuard.App.Views;

namespace TimeGuard.App.Services;

/// <summary>
/// WPF-навигация оболочки: главное окно с разделами, окно «Время вышло» и
/// завершение приложения. Логика PIN и команд находится в App.Core.
/// </summary>
public sealed class WpfNavigationService : IAppNavigation
{
    private readonly AgentSessionInfo _session;
    private readonly IAgentServiceClient _client;
    private readonly IFilePickerService _filePicker;
    private readonly IApplicationIconProvider _iconProvider;
    private readonly IUserNotificationService _notifications;
    private readonly IConfirmationService _confirmations;
    private readonly IUpdateDownloader _updateDownloader;
    private readonly IUpdateFileVerifier _updateFileVerifier;
    private readonly IUpdateFileStore _updateFileStore;
    private readonly IUpdateInstallerLauncher _updateInstallerLauncher;
    private readonly HttpClient _updateHttpClient;
    private readonly Action _shutdownApp;
    private readonly Action _shutdownAfterUpdate;
    private AgentStatusViewModel? _status;
    private MainWindow? _mainWindow;
    private ExhaustedWindow? _exhaustedWindow;

    public WpfNavigationService(
        AgentSessionInfo session,
        IAgentServiceClient client,
        IFilePickerService filePicker,
        IApplicationIconProvider iconProvider,
        IUserNotificationService notifications,
        IConfirmationService? confirmations = null,
        Action? shutdownApp = null,
        Action? shutdownAfterUpdate = null)
    {
        _session = session ?? throw new ArgumentNullException(nameof(session));
        _client = client ?? throw new ArgumentNullException(nameof(client));
        _filePicker = filePicker ?? throw new ArgumentNullException(nameof(filePicker));
        _iconProvider = iconProvider ?? throw new ArgumentNullException(nameof(iconProvider));
        _notifications = notifications ?? throw new ArgumentNullException(nameof(notifications));
        _confirmations = confirmations ?? new WpfConfirmationService();
        _shutdownApp = shutdownApp ?? (() => Application.Current.Shutdown());
        _shutdownAfterUpdate = shutdownAfterUpdate ?? (() => Application.Current.Shutdown());
        _updateHttpClient = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false })
        {
            Timeout = System.Threading.Timeout.InfiniteTimeSpan,
        };
        _updateDownloader = new HttpUpdateDownloader(_updateHttpClient);
        _updateFileVerifier = new WindowsUpdateFileVerifier();
        var fileStore = new WindowsUpdateFileStore();
        fileStore.CleanupOldDownloads();
        _updateFileStore = fileStore;
        _updateInstallerLauncher = new WindowsUpdateInstallerLauncher();
    }

    public void AttachStatus(AgentStatusViewModel status)
    {
        ArgumentNullException.ThrowIfNull(status);
        _status = status;
        status.PropertyChanged += OnStatusPropertyChanged;
    }

    public void ShowMainWindow()
    {
        var status = _status;
        if (status is null)
        {
            return;
        }

        if (_mainWindow is null)
        {
            var settings = new SettingsSectionsViewModel(
                _session,
                _client,
                _filePicker,
                _iconProvider,
                new WpfClipboardService(),
                linkService: new WpfExternalLinkService(),
                updateDownloader: _updateDownloader,
                updateFileVerifier: _updateFileVerifier,
                updateFileStore: _updateFileStore,
                updateInstallerLauncher: _updateInstallerLauncher,
                shutdownApp: _shutdownAfterUpdate,
                uiDispatcher: new WpfUiDispatcher());
            var viewModel = new MainWindowViewModel(
                _session,
                _client,
                status,
                settings,
                _confirmations);
            var window = new MainWindow { DataContext = viewModel };
            window.Closed += (_, _) =>
            {
                viewModel.Lock();
                viewModel.Dispose();
                if (ReferenceEquals(_mainWindow, window))
                {
                    _mainWindow = null;
                }
            };
            _mainWindow = window;
        }

        _mainWindow.Show();
        if (_mainWindow.WindowState == WindowState.Minimized)
        {
            _mainWindow.WindowState = WindowState.Normal;
        }

        _mainWindow.Activate();
    }

    public void HideMainWindow()
    {
        _mainWindow?.Hide();
    }

    public async Task OpenSettingsAsync(SettingsTab tab)
    {
        ShowMainWindow();
        if (_mainWindow?.DataContext is not MainWindowViewModel viewModel)
        {
            return;
        }

        viewModel.SelectSettingsTab(tab);
        if (viewModel.IsAdministrator)
        {
            await viewModel.InitializeAsync().ConfigureAwait(true);
        }
    }

    public void ShowExhaustedWindow()
    {
        var status = _status;
        if (status is null)
        {
            return;
        }

        if (_exhaustedWindow is not null)
        {
            _exhaustedWindow.Activate();
            return;
        }

        var viewModel = new ExhaustedWindowViewModel(status, _notifications);
        var window = new ExhaustedWindow { DataContext = viewModel };
        window.Closed += (_, _) =>
        {
            viewModel.ClearInput();
            viewModel.Dispose();
            if (ReferenceEquals(_exhaustedWindow, window))
            {
                _exhaustedWindow = null;
            }
        };
        _exhaustedWindow = window;
        window.Show();
        window.Activate();
    }

    public Task ShowExtraTimeDialogAsync()
    {
        var status = _status;
        if (status is null)
        {
            return Task.CompletedTask;
        }

        var viewModel = new ExtraTimeDialogViewModel(status, _notifications);
        var window = new ExtraTimeDialogWindow(viewModel);
        if (_mainWindow is { IsVisible: true })
        {
            window.Owner = _mainWindow;
        }
        else
        {
            window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }

        window.ShowDialog();
        return Task.CompletedTask;
    }

    public void ShutdownApp()
    {
        _shutdownApp();
    }

    /// <summary>
    /// Confirms whether the main window can close without losing unsaved limit changes.
    /// </summary>
    public bool ConfirmShutdown()
    {
        if (_mainWindow?.DataContext is MainWindowViewModel viewModel)
        {
            return viewModel.ConfirmDiscardLimitsChanges(
                "В разделе «Лимиты» есть несохранённые изменения. Закрыть окно без сохранения?");
        }

        return true;
    }

    /// <summary>
    /// Allows the main window to close during an external shutdown without prompting.
    /// </summary>
    public void PrepareForShutdown()
    {
        if (_mainWindow?.DataContext is MainWindowViewModel viewModel)
        {
            viewModel.PrepareForShutdown();
        }
    }

    private void OnStatusPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AgentStatusViewModel.IsExhausted)
            && _status is { IsExhausted: false }
            && _exhaustedWindow is not null)
        {
            _exhaustedWindow.Close();
            _exhaustedWindow = null;
        }
    }
}
