using System.Globalization;
using TimeGuard.Agent;
using TimeGuard.App.Core.Commands;
using TimeGuard.App.Core.Services;
using TimeGuard.Core;
using TimeGuard.Ipc.Contracts;

namespace TimeGuard.App.Core.ViewModels;

/// <summary>
/// Administration-only update section: loads service update state, starts manual
/// checks, toggles the daily automatic check, downloads the verified installer with
/// progress and cancellation, verifies its SHA-256 and launches the elevated installer.
/// Platform details are isolated behind service interfaces.
/// </summary>
public sealed class SettingsUpdatesViewModel : ObservableObject, IDisposable
{
    internal static readonly TimeSpan RefreshInterval = TimeSpan.FromSeconds(2);

    private readonly IAgentServiceClient _client;
    private readonly IUpdateDownloader _downloader;
    private readonly IUpdateFileVerifier _verifier;
    private readonly IUpdateFileStore _fileStore;
    private readonly IUpdateInstallerLauncher _launcher;
    private readonly IExternalLinkService _linkService;
    private readonly TimeProvider _timeProvider;
    private readonly Action? _shutdownApp;
    private readonly IUiDispatcher? _dispatcher;
    private readonly TelegramSettingsPoller _poller;
    private readonly bool _isAdministrator;

    private bool _isActive = true;
    private bool _disposed;
    private bool _statusLoaded;
    private bool _autoCheckChangeInProgress;

    private string _currentVersion = string.Empty;
    private string? _latestVersion;
    private UpdateCheckStatus _status = UpdateCheckStatus.Idle;
    private bool _autoCheckEnabled = true;
    private DateTimeOffset? _lastCheckedAtUtc;
    private string? _lastError;
    private string? _installerUrl;
    private long? _installerSizeBytes;
    private string? _installerSha256;
    private string? _releasePageUrl;

    private UpdateDownloadState _downloadState = UpdateDownloadState.Idle;
    private long _downloadBytesReceived;
    private long? _downloadTotalBytes;
    private string? _downloadedFilePath;
    private string? _downloadVersion;
    private string? _downloadSha256;
    private string? _verifiedVersion;
    private string? _verifiedSha256;
    private string? _verifiedPath;
    private CancellationTokenSource? _downloadCancellation;
    private bool _downloadOperationInProgress;
    private int _downloadOperationId;

    private string _statusMessage = string.Empty;
    private StatusMessageKind _statusKind = StatusMessageKind.None;

    public SettingsUpdatesViewModel(
        AgentSessionInfo session,
        IAgentServiceClient client,
        IUpdateDownloader downloader,
        IUpdateFileVerifier verifier,
        IUpdateFileStore fileStore,
        IUpdateInstallerLauncher launcher,
        TimeProvider? timeProvider = null,
        IExternalLinkService? linkService = null,
        Action? shutdownApp = null,
        IUiDispatcher? dispatcher = null)
    {
        ArgumentNullException.ThrowIfNull(session);
        _client = client ?? throw new ArgumentNullException(nameof(client));
        _downloader = downloader ?? throw new ArgumentNullException(nameof(downloader));
        _verifier = verifier ?? throw new ArgumentNullException(nameof(verifier));
        _fileStore = fileStore ?? throw new ArgumentNullException(nameof(fileStore));
        _launcher = launcher ?? throw new ArgumentNullException(nameof(launcher));
        _timeProvider = timeProvider ?? TimeProvider.System;
        _linkService = linkService ?? new UnavailableExternalLinkService();
        _shutdownApp = shutdownApp;
        _dispatcher = dispatcher;
        _isAdministrator = session.IsAdministrator;
        _poller = new TelegramSettingsPoller(
            RefreshInterval,
            _timeProvider,
            () => ShouldPoll,
            () => { },
            RefreshAsync);

        CheckForUpdatesCommand = new AsyncRelayCommand(
            async () => await CheckForUpdatesAsync().ConfigureAwait(true),
            () => CanCheckForUpdates,
            ex => SetStatus(ex.Message, StatusMessageKind.Error));
        DownloadAndInstallCommand = new AsyncRelayCommand(
            async () => await DownloadAndInstallAsync().ConfigureAwait(true),
            () => CanDownloadAndInstall,
            ex => SetStatus(ex.Message, StatusMessageKind.Error));
        CancelDownloadCommand = new RelayCommand(
            CancelDownload,
            () => CanCancelDownload);
        OpenReleasePageCommand = new RelayCommand(
            () => OpenReleasePage(),
            () => CanOpenReleasePage);
    }

    public bool CanManageUpdates => _isAdministrator;

    public bool IsAdministrator => _isAdministrator;

    public string CurrentVersion => _currentVersion;

    public string? LatestVersion => _latestVersion;

    public UpdateCheckStatus Status => _status;

    public bool IsChecking => _status == UpdateCheckStatus.Checking;

    public bool IsUpToDate => _status == UpdateCheckStatus.UpToDate;

    public bool IsUpdateAvailable => _status == UpdateCheckStatus.Available;

    public bool HasUpdateError => _status == UpdateCheckStatus.Error;

    public string? LastError => _lastError;

    public DateTimeOffset? LastCheckedAtUtc => _lastCheckedAtUtc;

    public string? ReleasePageUrl => _releasePageUrl;

    public bool HasReleasePage => IsHttpsUrl(_releasePageUrl);

    public bool AutoCheckEnabled
    {
        get => _autoCheckEnabled;
        set
        {
            if (!CanManageUpdates || _disposed || _autoCheckChangeInProgress)
            {
                return;
            }

            if (_autoCheckEnabled == value)
            {
                return;
            }

            _ = SetAutoCheckEnabledAsync(value);
        }
    }

    public bool IsAutoCheckChangeInProgress => _autoCheckChangeInProgress;

    public bool CanToggleAutoCheck =>
        CanManageUpdates && _statusLoaded && !_disposed && !_autoCheckChangeInProgress;

    public bool CanAutoInstall =>
        IsUpdateAvailable
        && _installerSizeBytes is null or >= 0
        && IsHttpsUrl(_installerUrl)
        && Sha256Hash.TryNormalize(_installerSha256, out _)
        && SemanticVersion.TryParse(_latestVersion, out _);

    public bool IsManualOnly => IsUpdateAvailable && !CanAutoInstall;

    public bool ShowUpdateCard => IsUpdateAvailable || IsDownloadBusy;

    public string UpdateStatusTitle => _status switch
    {
        UpdateCheckStatus.Checking => "Checking for updates...",
        UpdateCheckStatus.UpToDate => "You have the latest version",
        UpdateCheckStatus.Available => string.IsNullOrWhiteSpace(_latestVersion)
            ? "An update is available"
            : $"Version {_latestVersion} is available",
        UpdateCheckStatus.Error => "Update check failed",
        _ => "Not checked yet",
    };

    public string LastCheckedText
    {
        get
        {
            if (_lastCheckedAtUtc is not { } checkedAt)
            {
                return "Not checked yet.";
            }

            var local = TimeZoneInfo.ConvertTime(checkedAt, _timeProvider.LocalTimeZone);
            return $"Last checked: {local.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)}.";
        }
    }

    public string ManualInstallHintText => IsManualOnly
        ? "Automatic installation is unavailable because this release has no verified installer. Open the release page to install manually."
        : string.Empty;

    public string AccessibilityText => _isAdministrator
        ? "Update checks and installation are available to administrators."
        : "Updates are managed by an administrator.";

    public UpdateDownloadState DownloadState => _downloadState;

    public bool IsDownloading => _downloadState == UpdateDownloadState.Downloading;

    public bool IsVerifying => _downloadState == UpdateDownloadState.Verifying;

    public bool IsReadyToInstall => _downloadState == UpdateDownloadState.ReadyToInstall;

    public bool IsInstalling => _downloadState == UpdateDownloadState.Installing;

    public bool HasDownloadFailed => _downloadState == UpdateDownloadState.Failed;

    public string DownloadStateText => _downloadState switch
    {
        UpdateDownloadState.Downloading => "Downloading update...",
        UpdateDownloadState.Verifying => "Verifying SHA-256...",
        UpdateDownloadState.ReadyToInstall => "Update is ready to install.",
        UpdateDownloadState.Installing => "Starting installer...",
        UpdateDownloadState.Failed => "Update download failed.",
        _ => string.Empty,
    };

    public bool IsDownloadBusy =>
        _downloadOperationInProgress
        || _downloadState is UpdateDownloadState.Downloading
            or UpdateDownloadState.Verifying
            or UpdateDownloadState.Installing;

    public bool IsDownloadProgressIndeterminate =>
        _downloadState == UpdateDownloadState.Downloading
        && _downloadTotalBytes is not > 0;

    public double DownloadProgressPercent =>
        _downloadTotalBytes is > 0
            ? Math.Clamp(100d * _downloadBytesReceived / _downloadTotalBytes.Value, 0d, 100d)
            : 0d;

    public string DownloadProgressText
    {
        get
        {
            if (_downloadBytesReceived <= 0 && _downloadTotalBytes is not > 0)
            {
                return string.Empty;
            }

            return _downloadTotalBytes is > 0
                ? $"{FormatBytes(_downloadBytesReceived)} / {FormatBytes(_downloadTotalBytes.Value)}"
                : FormatBytes(_downloadBytesReceived);
        }
    }

    public string? DownloadedFilePath => _downloadedFilePath;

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

    public AsyncRelayCommand CheckForUpdatesCommand { get; }

    public AsyncRelayCommand DownloadAndInstallCommand { get; }

    public RelayCommand CancelDownloadCommand { get; }

    public RelayCommand OpenReleasePageCommand { get; }

    public bool CanCheckForUpdates =>
        CanManageUpdates && _statusLoaded && !_disposed && !IsDownloadBusy && !IsChecking;

    public bool CanDownloadAndInstall =>
        CanManageUpdates && !_disposed && !IsDownloadBusy && CanAutoInstall;

    public bool CanCancelDownload =>
        CanManageUpdates && !_disposed && _downloadCancellation is not null
        && _downloadState is UpdateDownloadState.Downloading or UpdateDownloadState.Verifying;

    public bool CanOpenReleasePage =>
        CanManageUpdates && !_disposed && HasReleasePage && !IsDownloadBusy;

    public async Task<bool> InitializeAsync(CancellationToken cancellationToken = default)
    {
        if (!CanManageUpdates || _disposed)
        {
            return false;
        }

        StopPolling();
        var response = await AgentCommandRunner.ExecuteAsync(
                () => _client.GetUpdateStatusAsync(cancellationToken))
            .ConfigureAwait(true);
        if (_disposed || cancellationToken.IsCancellationRequested)
        {
            return false;
        }

        _statusLoaded = true;
        if (!response.Success || response.UpdateStatus is null)
        {
            SetStatus(
                response.Success
                    ? "The service did not return update status."
                    : AgentCommandRunner.GetErrorMessage(response),
                StatusMessageKind.Error);
            UpdatePolling();
            UpdateCommandStates();
            return false;
        }

        ApplySnapshot(response.UpdateStatus);
        SetStatus(string.Empty, StatusMessageKind.None);
        UpdatePolling();
        return true;
    }

    public async Task<bool> RefreshAsync(CancellationToken cancellationToken = default)
    {
        if (!CanManageUpdates || _disposed)
        {
            return false;
        }

        var response = await AgentCommandRunner.ExecuteAsync(
                () => _client.GetUpdateStatusAsync(cancellationToken))
            .ConfigureAwait(true);
        if (_disposed || cancellationToken.IsCancellationRequested)
        {
            return false;
        }

        if (!response.Success || response.UpdateStatus is null)
        {
            return false;
        }

        _statusLoaded = true;
        ApplySnapshot(response.UpdateStatus);
        UpdatePolling();
        return true;
    }

    public async Task<bool> CheckForUpdatesAsync(CancellationToken cancellationToken = default)
    {
        if (!CanCheckForUpdates)
        {
            return false;
        }

        var response = await AgentCommandRunner.ExecuteAsync(
                () => _client.CheckForUpdatesAsync(cancellationToken))
            .ConfigureAwait(true);
        if (_disposed || cancellationToken.IsCancellationRequested)
        {
            return false;
        }

        if (!response.Success || response.UpdateStatus is null)
        {
            SetStatus(
                response.Success
                    ? "The service did not return update status."
                    : AgentCommandRunner.GetErrorMessage(response),
                StatusMessageKind.Error);
            UpdateCommandStates();
            return false;
        }

        ApplySnapshot(response.UpdateStatus);
        if (response.UpdateStatus.Status == UpdateCheckStatus.Checking)
        {
            SetStatus("Checking for updates...", StatusMessageKind.Info);
        }
        else
        {
            SetStatus(string.Empty, StatusMessageKind.None);
        }

        UpdatePolling();
        return true;
    }

    public async Task<bool> SetAutoCheckEnabledAsync(
        bool enabled,
        CancellationToken cancellationToken = default)
    {
        if (!CanManageUpdates || _disposed || _autoCheckChangeInProgress)
        {
            return false;
        }

        if (_autoCheckEnabled == enabled)
        {
            return true;
        }

        var previous = _autoCheckEnabled;
        SetAutoCheckChangeInProgress(true);
        SetProperty(ref _autoCheckEnabled, enabled, nameof(AutoCheckEnabled));
        try
        {
            var response = await AgentCommandRunner.ExecuteAsync(
                    () => _client.SetUpdateAutoCheckAsync(enabled, cancellationToken))
                .ConfigureAwait(true);
            if (_disposed)
            {
                return false;
            }

            if (cancellationToken.IsCancellationRequested
                || !response.Success
                || response.UpdateStatus is null)
            {
                SetAutoCheckField(previous);
                if (!cancellationToken.IsCancellationRequested)
                {
                    SetStatus(
                        response.Success
                            ? "The service did not return update status."
                            : AgentCommandRunner.GetErrorMessage(response),
                        StatusMessageKind.Error);
                }

                return false;
            }

            ApplySnapshot(response.UpdateStatus, forceAutoCheck: true);
            SetStatus(
                enabled
                    ? "Automatic update checks enabled."
                    : "Automatic update checks disabled.",
                StatusMessageKind.Success);
            return true;
        }
        catch (OperationCanceledException)
        {
            SetAutoCheckField(previous);
            return false;
        }
        finally
        {
            SetAutoCheckChangeInProgress(false);
            UpdateCommandStates();
        }
    }

    public async Task<bool> DownloadAndInstallAsync(CancellationToken cancellationToken = default)
    {
        if (!CanManageUpdates
            || _disposed
            || _downloadOperationInProgress
            || IsDownloadBusy
            || !CanDownloadAndInstall)
        {
            return false;
        }

        if (!TryBuildDownloadRequest(out var request, out var requestError))
        {
            SetStatus(requestError, StatusMessageKind.Warning);
            return false;
        }

        _downloadOperationInProgress = true;
        _downloadOperationId++;
        var operationId = _downloadOperationId;
        var cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _downloadCancellation = cancellation;
        _downloadVersion = request.Version;
        _downloadSha256 = request.Sha256;
        UpdateCommandStates();

        try
        {
            var useVerifiedFile = TryGetUsableVerifiedPath(request, out var verifiedPath);
            string installerPath;
            if (useVerifiedFile)
            {
                installerPath = verifiedPath;
                _downloadedFilePath = verifiedPath;
                SetDownloadProgress(
                    _downloadTotalBytes ?? request.SizeBytes ?? 0,
                    request.SizeBytes);
            }
            else
            {
                ClearVerifiedDownload();
                installerPath = _fileStore.GetDownloadPath(request);
                _downloadedFilePath = installerPath;
                SetDownloadProgress(0, request.SizeBytes);
                SetDownloadState(UpdateDownloadState.Downloading);
                var progress = new CallbackProgress<UpdateDownloadProgress>(
                    updateProgress => OnDownloadProgress(operationId, updateProgress));
                try
                {
                    await _downloader.DownloadAsync(
                            request,
                            installerPath,
                            progress,
                            cancellation.Token)
                        .ConfigureAwait(true);
                }
                catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
                {
                    CleanupPartialDownload(installerPath);
                    ResetDownloadAfterCancellation();
                    return false;
                }
                catch (Exception ex)
                {
                    CleanupPartialDownload(installerPath);
                    SetDownloadState(UpdateDownloadState.Failed);
                    SetStatus(DescribeError(ex, "The update download failed."), StatusMessageKind.Error);
                    return false;
                }

                if (_disposed || cancellation.IsCancellationRequested)
                {
                    CleanupPartialDownload(installerPath);
                    ResetDownloadAfterCancellation();
                    return false;
                }

                SetDownloadState(UpdateDownloadState.Verifying);
                bool verified;
                try
                {
                    verified = await _verifier.VerifyAsync(
                            installerPath,
                            request.Sha256,
                            cancellation.Token)
                        .ConfigureAwait(true);
                }
                catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
                {
                    CleanupPartialDownload(installerPath);
                    ResetDownloadAfterCancellation();
                    return false;
                }
                catch (Exception ex)
                {
                    CleanupPartialDownload(installerPath);
                    SetDownloadState(UpdateDownloadState.Failed);
                    SetStatus(
                        DescribeError(ex, "Could not verify the update file."),
                        StatusMessageKind.Error);
                    return false;
                }

                if (_disposed || cancellation.IsCancellationRequested)
                {
                    CleanupPartialDownload(installerPath);
                    ResetDownloadAfterCancellation();
                    return false;
                }

                if (!verified)
                {
                    CleanupPartialDownload(installerPath);
                    SetDownloadState(UpdateDownloadState.Failed);
                    SetStatus(
                        "The downloaded update failed SHA-256 verification and was deleted.",
                        StatusMessageKind.Error);
                    return false;
                }

                _verifiedVersion = request.Version;
                _verifiedSha256 = request.Sha256;
                _verifiedPath = installerPath;
            }

            if (_disposed || cancellation.IsCancellationRequested)
            {
                ResetDownloadAfterCancellation();
                return false;
            }

            // Verify again immediately before the elevated launch, including a cached
            // file from a previous cancelled UAC prompt.
            SetDownloadState(UpdateDownloadState.Verifying);
            bool launchVerified;
            try
            {
                launchVerified = await _verifier.VerifyAsync(
                        installerPath,
                        request.Sha256,
                        cancellation.Token)
                    .ConfigureAwait(true);
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
            {
                ClearVerifiedDownload();
                ResetDownloadAfterCancellation();
                return false;
            }
            catch (Exception ex)
            {
                ClearVerifiedDownload();
                SetDownloadState(UpdateDownloadState.Failed);
                SetStatus(
                    DescribeError(ex, "Could not verify the update file."),
                    StatusMessageKind.Error);
                return false;
            }

            if (_disposed || cancellation.IsCancellationRequested)
            {
                ClearVerifiedDownload();
                ResetDownloadAfterCancellation();
                return false;
            }

            if (!launchVerified)
            {
                ClearVerifiedDownload();
                SetDownloadState(UpdateDownloadState.Failed);
                SetStatus(
                    "The downloaded update failed SHA-256 verification and was deleted.",
                    StatusMessageKind.Error);
                return false;
            }

            _verifiedVersion = request.Version;
            _verifiedSha256 = request.Sha256;
            _verifiedPath = installerPath;
            SetDownloadState(UpdateDownloadState.ReadyToInstall);
            SetStatus("Update is ready to install.", StatusMessageKind.Success);
            SetDownloadState(UpdateDownloadState.Installing);

            OperationResult launchResult;
            try
            {
                launchResult = await _launcher.LaunchAsync(installerPath, cancellation.Token)
                    .ConfigureAwait(true);
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
            {
                SetDownloadState(UpdateDownloadState.ReadyToInstall);
                SetStatus("Installation was cancelled.", StatusMessageKind.Warning);
                return false;
            }
            catch (Exception ex)
            {
                SetDownloadState(UpdateDownloadState.Failed);
                SetStatus(DescribeError(ex, "Could not start the installer."), StatusMessageKind.Error);
                return false;
            }

            if (launchResult.Succeeded)
            {
                SetStatus("Installer started.", StatusMessageKind.Success);
                _shutdownApp?.Invoke();
                return true;
            }

            if (launchResult.Cancelled)
            {
                SetDownloadState(UpdateDownloadState.ReadyToInstall);
                SetStatus("Installation was cancelled.", StatusMessageKind.Warning);
                return false;
            }

            SetDownloadState(UpdateDownloadState.Failed);
            SetStatus(
                string.IsNullOrWhiteSpace(launchResult.ErrorMessage)
                    ? "Could not start the installer."
                    : launchResult.ErrorMessage,
                StatusMessageKind.Error);
            return false;
        }
        catch (Exception ex) when (ex is IOException
            or UnauthorizedAccessException
            or InvalidOperationException
            or NotSupportedException)
        {
            SetDownloadState(UpdateDownloadState.Failed);
            SetStatus(DescribeError(ex, "The update could not be prepared."), StatusMessageKind.Error);
            return false;
        }
        finally
        {
            if (ReferenceEquals(_downloadCancellation, cancellation))
            {
                _downloadCancellation = null;
            }

            cancellation.Dispose();
            _downloadOperationInProgress = false;
            UpdateCommandStates();
        }
    }

    public void CancelDownload()
    {
        if (!CanManageUpdates || _disposed)
        {
            return;
        }

        var cancellation = _downloadCancellation;
        if (cancellation is null)
        {
            return;
        }

        try
        {
            cancellation.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // The download already completed.
        }

        SetStatus("Cancelling update download...", StatusMessageKind.Info);
        UpdateCommandStates();
    }

    public bool OpenReleasePage()
    {
        if (!CanOpenReleasePage)
        {
            return false;
        }

        bool opened;
        try
        {
            opened = _linkService.TryOpen(_releasePageUrl!);
        }
        catch (Exception)
        {
            opened = false;
        }

        if (!opened)
        {
            SetStatus("Could not open the release page.", StatusMessageKind.Error);
            return false;
        }

        SetStatus(string.Empty, StatusMessageKind.None);
        return true;
    }

    public void SetActive(bool isActive)
    {
        if (_disposed || !CanManageUpdates || _isActive == isActive)
        {
            return;
        }

        _isActive = isActive;
        if (!_isActive)
        {
            StopPolling();
            return;
        }

        UpdatePolling();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _poller.Dispose();
        var cancellation = _downloadCancellation;
        if (cancellation is not null)
        {
            try
            {
                cancellation.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // The download already completed.
            }
        }

        UpdateCommandStates();
    }

    private bool ShouldPoll => !_disposed && _isActive && CanManageUpdates;

    private void ApplySnapshot(IpcUpdateStatusSnapshot snapshot, bool forceAutoCheck = false)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        _currentVersion = snapshot.CurrentVersion ?? string.Empty;
        _latestVersion = snapshot.LatestVersion;
        _status = snapshot.Status;
        if (forceAutoCheck || !_autoCheckChangeInProgress)
        {
            SetAutoCheckField(snapshot.AutoCheckEnabled);
        }

        _lastCheckedAtUtc = snapshot.LastCheckedAtUtc;
        _lastError = snapshot.LastError;
        _installerUrl = snapshot.InstallerUrl;
        _installerSizeBytes = snapshot.InstallerSizeBytes;
        _installerSha256 = snapshot.InstallerSha256;
        _releasePageUrl = snapshot.ReleasePageUrl;

        if (StatusKind == StatusMessageKind.Info
            && string.Equals(StatusMessage, "Checking for updates...", StringComparison.Ordinal)
            && snapshot.Status != UpdateCheckStatus.Checking)
        {
            SetStatus(string.Empty, StatusMessageKind.None);
        }

        if (!IsDownloadBusy && _downloadState != UpdateDownloadState.Idle)
        {
            var matchesDownload = IsUpdateAvailable
                                  && CanAutoInstall
                                  && string.Equals(_downloadVersion, _latestVersion, StringComparison.Ordinal)
                                  && string.Equals(_downloadSha256, _installerSha256, StringComparison.Ordinal);
            if (!matchesDownload)
            {
                ClearVerifiedDownload();
                ResetDownloadState();
            }
        }

        NotifySnapshotPropertiesChanged();
        UpdateCommandStates();
    }

    private bool TryBuildDownloadRequest(
        out UpdateDownloadRequest request,
        out string error)
    {
        request = null!;
        error = string.Empty;
        if (!IsUpdateAvailable
            || !IsHttpsUrl(_installerUrl)
            || !Sha256Hash.TryNormalize(_installerSha256, out var normalizedSha)
            || !SemanticVersion.TryParse(_latestVersion, out var version))
        {
            error = "No verified installer is available for this update.";
            return false;
        }

        request = new UpdateDownloadRequest(
            version.ToString(),
            UpdateReleaseSelector.GetInstallerFileName(version),
            _installerUrl!,
            normalizedSha,
            _installerSizeBytes is >= 0 ? _installerSizeBytes : null);
        return true;
    }

    private bool TryGetUsableVerifiedPath(UpdateDownloadRequest request, out string path)
    {
        path = string.Empty;
        if (!string.Equals(_verifiedVersion, request.Version, StringComparison.Ordinal)
            || !string.Equals(_verifiedSha256, request.Sha256, StringComparison.Ordinal)
            || string.IsNullOrWhiteSpace(_verifiedPath))
        {
            return false;
        }

        try
        {
            if (!_fileStore.Exists(_verifiedPath))
            {
                return false;
            }

            path = _verifiedPath;
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private void OnDownloadProgress(int operationId, UpdateDownloadProgress progress)
    {
        ArgumentNullException.ThrowIfNull(progress);

        void Apply()
        {
            if (_disposed
                || operationId != _downloadOperationId
                || _downloadState != UpdateDownloadState.Downloading)
            {
                return;
            }

            SetDownloadProgress(
                Math.Max(0, progress.BytesReceived),
                progress.TotalBytes is > 0 ? progress.TotalBytes : _downloadTotalBytes);
        }

        if (_dispatcher is null)
        {
            Apply();
        }
        else
        {
            _dispatcher.Post(Apply);
        }
    }

    private void SetDownloadProgress(long bytesReceived, long? totalBytes)
    {
        _downloadBytesReceived = Math.Max(0, bytesReceived);
        _downloadTotalBytes = totalBytes is > 0 ? totalBytes : null;
        OnPropertyChanged(nameof(DownloadProgressPercent));
        OnPropertyChanged(nameof(DownloadProgressText));
        OnPropertyChanged(nameof(IsDownloadProgressIndeterminate));
    }

    private void SetDownloadState(UpdateDownloadState state)
    {
        if (_downloadState == state)
        {
            return;
        }

        _downloadState = state;
        NotifyDownloadPropertiesChanged();
        UpdateCommandStates();
    }

    private void ResetDownloadAfterCancellation()
    {
        SetDownloadState(UpdateDownloadState.Idle);
        SetDownloadProgress(0, null);
        SetStatus("Update download cancelled.", StatusMessageKind.Info);
    }

    private void ResetDownloadState()
    {
        SetDownloadState(UpdateDownloadState.Idle);
        SetDownloadProgress(0, null);
        _downloadVersion = null;
        _downloadSha256 = null;
        _downloadedFilePath = null;
    }

    private void ClearVerifiedDownload()
    {
        var path = _verifiedPath ?? _downloadedFilePath;
        _verifiedVersion = null;
        _verifiedSha256 = null;
        _verifiedPath = null;
        if (!string.IsNullOrWhiteSpace(path))
        {
            CleanupPartialDownload(path);
        }
    }

    private void CleanupPartialDownload(string path)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(path))
            {
                _fileStore.Delete(path);
            }
        }
        catch (Exception)
        {
            // Cleanup failure must not hide the original download or verification result.
        }
    }

    private void SetAutoCheckField(bool value)
    {
        if (_autoCheckEnabled == value)
        {
            return;
        }

        _autoCheckEnabled = value;
        OnPropertyChanged(nameof(AutoCheckEnabled));
    }

    private void SetAutoCheckChangeInProgress(bool value)
    {
        if (_autoCheckChangeInProgress == value)
        {
            return;
        }

        _autoCheckChangeInProgress = value;
        OnPropertyChanged(nameof(IsAutoCheckChangeInProgress));
        OnPropertyChanged(nameof(CanToggleAutoCheck));
    }

    private void NotifySnapshotPropertiesChanged()
    {
        OnPropertyChanged(nameof(CurrentVersion));
        OnPropertyChanged(nameof(LatestVersion));
        OnPropertyChanged(nameof(Status));
        OnPropertyChanged(nameof(IsChecking));
        OnPropertyChanged(nameof(IsUpToDate));
        OnPropertyChanged(nameof(IsUpdateAvailable));
        OnPropertyChanged(nameof(HasUpdateError));
        OnPropertyChanged(nameof(LastError));
        OnPropertyChanged(nameof(LastCheckedAtUtc));
        OnPropertyChanged(nameof(LastCheckedText));
        OnPropertyChanged(nameof(ReleasePageUrl));
        OnPropertyChanged(nameof(HasReleasePage));
        OnPropertyChanged(nameof(AutoCheckEnabled));
        OnPropertyChanged(nameof(CanAutoInstall));
        OnPropertyChanged(nameof(IsManualOnly));
        OnPropertyChanged(nameof(ShowUpdateCard));
        OnPropertyChanged(nameof(UpdateStatusTitle));
        OnPropertyChanged(nameof(ManualInstallHintText));
    }

    private void NotifyDownloadPropertiesChanged()
    {
        OnPropertyChanged(nameof(DownloadState));
        OnPropertyChanged(nameof(IsDownloading));
        OnPropertyChanged(nameof(IsVerifying));
        OnPropertyChanged(nameof(IsReadyToInstall));
        OnPropertyChanged(nameof(IsInstalling));
        OnPropertyChanged(nameof(HasDownloadFailed));
        OnPropertyChanged(nameof(DownloadStateText));
        OnPropertyChanged(nameof(IsDownloadBusy));
        OnPropertyChanged(nameof(ShowUpdateCard));
        OnPropertyChanged(nameof(IsDownloadProgressIndeterminate));
        OnPropertyChanged(nameof(DownloadProgressPercent));
        OnPropertyChanged(nameof(DownloadProgressText));
        OnPropertyChanged(nameof(DownloadedFilePath));
        OnPropertyChanged(nameof(CanCancelDownload));
    }

    private void UpdateCommandStates()
    {
        OnPropertyChanged(nameof(CanCheckForUpdates));
        OnPropertyChanged(nameof(CanDownloadAndInstall));
        OnPropertyChanged(nameof(CanCancelDownload));
        OnPropertyChanged(nameof(CanOpenReleasePage));
        OnPropertyChanged(nameof(CanToggleAutoCheck));
        OnPropertyChanged(nameof(IsDownloadBusy));
        OnPropertyChanged(nameof(ShowUpdateCard));
        CheckForUpdatesCommand.RaiseCanExecuteChanged();
        DownloadAndInstallCommand.RaiseCanExecuteChanged();
        CancelDownloadCommand.RaiseCanExecuteChanged();
        OpenReleasePageCommand.RaiseCanExecuteChanged();
    }

    private void UpdatePolling() => _poller.Update();

    private void StopPolling() => _poller.Stop();

    private void SetStatus(string message, StatusMessageKind kind)
    {
        StatusMessage = message ?? string.Empty;
        StatusKind = string.IsNullOrWhiteSpace(StatusMessage)
            ? StatusMessageKind.None
            : kind;
    }

    private static bool IsHttpsUrl(string? value) =>
        !string.IsNullOrWhiteSpace(value)
        && Uri.TryCreate(value, UriKind.Absolute, out var uri)
        && string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
        && string.IsNullOrEmpty(uri.UserInfo);

    private static string DescribeError(Exception exception, string fallback) =>
        string.IsNullOrWhiteSpace(exception.Message) ? fallback : exception.Message;

    private static string FormatBytes(long bytes)
    {
        const double kilobyte = 1024d;
        const double megabyte = kilobyte * 1024d;
        const double gigabyte = megabyte * 1024d;
        if (bytes >= gigabyte)
        {
            return (bytes / gigabyte).ToString("0.0", CultureInfo.InvariantCulture) + " GB";
        }

        if (bytes >= megabyte)
        {
            return (bytes / megabyte).ToString("0.0", CultureInfo.InvariantCulture) + " MB";
        }

        if (bytes >= kilobyte)
        {
            return (bytes / kilobyte).ToString("0.0", CultureInfo.InvariantCulture) + " KB";
        }

        return bytes.ToString(CultureInfo.InvariantCulture) + " B";
    }

    private sealed class CallbackProgress<T> : IProgress<T>
    {
        private readonly Action<T> _callback;

        public CallbackProgress(Action<T> callback)
        {
            _callback = callback;
        }

        public void Report(T value) => _callback(value);
    }
}
