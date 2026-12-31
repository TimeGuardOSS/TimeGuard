using TimeGuard.Agent;
using TimeGuard.App.Core.Services;
using TimeGuard.App.Core.ViewModels;
using TimeGuard.Ipc;
using TimeGuard.Ipc.Contracts;

namespace TimeGuard.App.Tests;

public sealed class SettingsUpdatesViewModelTests
{
    private const string Sha256 =
        "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private const string InstallerUrl =
        "https://github.com/TimeGuardOSS/TimeGuard/releases/download/v3.1.0/TimeGuard-Setup-3.1.0-win-x64.exe";
    private const string ReleasePageUrl =
        "https://github.com/TimeGuardOSS/TimeGuard/releases/tag/v3.1.0";

    private static AgentSessionInfo Session(bool admin = true) =>
        new(
            admin ? 1 : 2,
            admin ? @"TESTPC\TestAdmin" : @"TESTPC\TestChild",
            "S-1",
            admin);

    private static IpcUpdateStatusSnapshot AvailableSnapshot(
        bool includeInstaller = true,
        bool includeChecksum = true) =>
        AppTestData.UpdateStatus(
            latestVersion: "3.1.0",
            status: UpdateCheckStatus.Available,
            installerUrl: includeInstaller ? InstallerUrl : null,
            installerSizeBytes: includeInstaller ? 1024L : null,
            installerSha256: includeInstaller && includeChecksum ? Sha256 : null,
            releasePageUrl: ReleasePageUrl);

    private static SettingsUpdatesViewModel Create(
        bool admin,
        FakeAgentServiceClient client,
        FakeUpdateDownloader? downloader = null,
        FakeUpdateFileVerifier? verifier = null,
        FakeUpdateFileStore? store = null,
        FakeUpdateInstallerLauncher? launcher = null,
        ManualAppTimeProvider? time = null,
        FakeExternalLinkService? links = null,
        Action? shutdown = null,
        IUiDispatcher? dispatcher = null) =>
        new(
            Session(admin),
            client,
            downloader ?? new FakeUpdateDownloader(),
            verifier ?? new FakeUpdateFileVerifier(),
            store ?? new FakeUpdateFileStore(),
            launcher ?? new FakeUpdateInstallerLauncher(),
            time ?? new ManualAppTimeProvider(),
            links ?? new FakeExternalLinkService(),
            shutdown,
            dispatcher);

    private sealed class QueuedUiDispatcher : IUiDispatcher
    {
        public List<Action> Actions { get; } = [];

        public void Post(Action action) => Actions.Add(action);

        public void Drain()
        {
            var pending = Actions.ToArray();
            Actions.Clear();
            foreach (var action in pending)
            {
                action();
            }
        }
    }

    private static async Task WaitUntilAsync(Func<bool> condition, string description)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!condition())
        {
            if (DateTime.UtcNow >= deadline)
            {
                throw new TimeoutException($"Timed out waiting for: {description}");
            }

            await Task.Delay(10);
        }
    }

    [Fact]
    public async Task Initialize_loads_available_update_and_enables_check_and_download_commands()
    {
        var client = new FakeAgentServiceClient
        {
            UpdateStatusHandler = _ => Task.FromResult(
                AppTestData.OkUpdateStatus(AvailableSnapshot())),
        };
        using var vm = Create(admin: true, client);

        Assert.True(vm.CanManageUpdates);
        Assert.False(vm.IsUpdateAvailable);
        Assert.False(vm.CheckForUpdatesCommand.CanExecute(null));
        Assert.False(vm.DownloadAndInstallCommand.CanExecute(null));
        Assert.False(vm.CancelDownloadCommand.CanExecute(null));
        Assert.False(vm.OpenReleasePageCommand.CanExecute(null));

        Assert.True(await vm.InitializeAsync());

        Assert.Equal("3.0.0", vm.CurrentVersion);
        Assert.Equal("3.1.0", vm.LatestVersion);
        Assert.Equal(UpdateCheckStatus.Available, vm.Status);
        Assert.True(vm.IsUpdateAvailable);
        Assert.False(vm.IsChecking);
        Assert.False(vm.IsUpToDate);
        Assert.True(vm.CanAutoInstall);
        Assert.False(vm.IsManualOnly);
        Assert.Equal("Version 3.1.0 is available", vm.UpdateStatusTitle);
        Assert.True(vm.HasReleasePage);
        Assert.True(vm.CheckForUpdatesCommand.CanExecute(null));
        Assert.True(vm.DownloadAndInstallCommand.CanExecute(null));
        Assert.True(vm.OpenReleasePageCommand.CanExecute(null));
        Assert.False(vm.CancelDownloadCommand.CanExecute(null));
        Assert.Equal(1, client.UpdateStatusCalls);
        Assert.IsType<UpdateStatusRequest>(Assert.Single(client.Requests));
    }

    [Fact]
    public async Task Initialize_reports_service_error_and_up_to_date_status()
    {
        var failingClient = new FakeAgentServiceClient
        {
            UpdateStatusHandler = _ => Task.FromResult(
                IpcResponse.Error(IpcErrorCodes.InternalError, "Service unavailable.")),
        };
        using (var vm = Create(admin: true, failingClient))
        {
            Assert.False(await vm.InitializeAsync());
            Assert.Equal("Service unavailable.", vm.StatusMessage);
            Assert.Equal(StatusMessageKind.Error, vm.StatusKind);
            Assert.False(vm.IsUpdateAvailable);
        }

        var upToDateClient = new FakeAgentServiceClient
        {
            UpdateStatusHandler = _ => Task.FromResult(AppTestData.OkUpdateStatus(
                AppTestData.UpdateStatus(
                    latestVersion: "3.0.0",
                    status: UpdateCheckStatus.UpToDate,
                    lastCheckedAtUtc: AppTestData.Now))),
        };
        using (var vm = Create(admin: true, upToDateClient))
        {
            Assert.True(await vm.InitializeAsync());
            Assert.True(vm.IsUpToDate);
            Assert.Equal("You have the latest version", vm.UpdateStatusTitle);
            Assert.Equal("Last checked: 2026-12-26 10:00.", vm.LastCheckedText);
            Assert.False(vm.DownloadAndInstallCommand.CanExecute(null));
        }
    }

    [Fact]
    public async Task Child_session_has_no_update_actions_and_never_calls_update_services()
    {
        var client = new FakeAgentServiceClient
        {
            UpdateStatusHandler = _ => Task.FromResult(AppTestData.OkUpdateStatus(AvailableSnapshot())),
        };
        var downloader = new FakeUpdateDownloader();
        var verifier = new FakeUpdateFileVerifier();
        var launcher = new FakeUpdateInstallerLauncher();
        using var vm = Create(
            admin: false,
            client,
            downloader,
            verifier,
            launcher: launcher);

        Assert.False(vm.CanManageUpdates);
        Assert.False(vm.IsAdministrator);
        Assert.Contains("administrator", vm.AccessibilityText, StringComparison.OrdinalIgnoreCase);
        Assert.False(await vm.InitializeAsync());
        Assert.False(await vm.CheckForUpdatesAsync());
        Assert.False(await vm.DownloadAndInstallAsync());
        Assert.False(await vm.SetAutoCheckEnabledAsync(false));
        vm.AutoCheckEnabled = false;
        Assert.False(vm.OpenReleasePage());
        vm.CancelDownload();
        await vm.RefreshAsync();

        Assert.Empty(client.Requests);
        Assert.Equal(0, downloader.Calls);
        Assert.Equal(0, verifier.Calls);
        Assert.Equal(0, launcher.Calls);
        Assert.True(vm.AutoCheckEnabled);
        Assert.False(vm.CheckForUpdatesCommand.CanExecute(null));
        Assert.False(vm.DownloadAndInstallCommand.CanExecute(null));
        Assert.False(vm.CancelDownloadCommand.CanExecute(null));
        Assert.False(vm.OpenReleasePageCommand.CanExecute(null));
    }

    [Fact]
    public async Task Check_for_updates_starts_service_check_and_poller_refreshes_available_status()
    {
        var time = new ManualAppTimeProvider();
        var statusCalls = 0;
        var client = new FakeAgentServiceClient
        {
            UpdateStatusHandler = _ =>
            {
                var call = Interlocked.Increment(ref statusCalls);
                return Task.FromResult(AppTestData.OkUpdateStatus(
                    call == 1
                        ? AppTestData.UpdateStatus(lastCheckedAtUtc: AppTestData.Now)
                        : AvailableSnapshot()));
            },
            CheckForUpdatesHandler = _ => Task.FromResult(AppTestData.OkUpdateStatus(
                AppTestData.UpdateStatus(status: UpdateCheckStatus.Checking))),
        };
        using var vm = Create(admin: true, client, time: time);
        Assert.True(await vm.InitializeAsync());
        Assert.Equal(UpdateCheckStatus.Idle, vm.Status);
        Assert.Equal("Not checked yet", vm.UpdateStatusTitle);

        Assert.True(await vm.CheckForUpdatesAsync());

        Assert.True(vm.IsChecking);
        Assert.Equal("Checking for updates...", vm.UpdateStatusTitle);
        Assert.Equal("Checking for updates...", vm.StatusMessage);
        Assert.Equal(StatusMessageKind.Info, vm.StatusKind);
        Assert.False(vm.CheckForUpdatesCommand.CanExecute(null));
        Assert.IsType<CheckForUpdatesRequest>(
            Assert.Single(client.Requests.OfType<CheckForUpdatesRequest>()));

        time.Advance(SettingsUpdatesViewModel.RefreshInterval);
        await WaitUntilAsync(() => vm.IsUpdateAvailable, "available status after poll");

        Assert.Equal("Version 3.1.0 is available", vm.UpdateStatusTitle);
        Assert.True(vm.DownloadAndInstallCommand.CanExecute(null));
        Assert.Equal(2, client.UpdateStatusCalls);
        Assert.Equal(string.Empty, vm.StatusMessage);
        Assert.Equal(StatusMessageKind.None, vm.StatusKind);
    }

    [Fact]
    public async Task Auto_check_toggle_persists_via_service_and_reverts_on_error()
    {
        var client = new FakeAgentServiceClient
        {
            SetUpdateAutoCheckHandler = (enabled, _) => Task.FromResult(
                AppTestData.OkUpdateStatus(AppTestData.UpdateStatus(autoCheckEnabled: enabled))),
        };
        using var vm = Create(admin: true, client);
        Assert.True(await vm.InitializeAsync());

        Assert.True(await vm.SetAutoCheckEnabledAsync(false));

        Assert.False(vm.AutoCheckEnabled);
        var request = Assert.IsType<SetUpdateAutoCheckRequest>(
            Assert.Single(client.Requests.OfType<SetUpdateAutoCheckRequest>()));
        Assert.False(request.Enabled);
        Assert.Equal("Automatic update checks disabled.", vm.StatusMessage);
        Assert.Equal(StatusMessageKind.Success, vm.StatusKind);

        vm.AutoCheckEnabled = true;
        await WaitUntilAsync(() => vm.AutoCheckEnabled, "auto-check property toggle");
        Assert.Contains(
            client.Requests.OfType<SetUpdateAutoCheckRequest>(),
            item => item.Enabled);

        client.SetUpdateAutoCheckHandler = (_, _) => Task.FromResult(
            IpcResponse.Error(IpcErrorCodes.StorageError, "Could not save settings."));
        Assert.False(await vm.SetAutoCheckEnabledAsync(false));
        Assert.True(vm.AutoCheckEnabled);
        Assert.Equal("Could not save settings.", vm.StatusMessage);
        Assert.Equal(StatusMessageKind.Error, vm.StatusKind);
    }

    [Fact]
    public async Task Auto_check_toggle_is_disabled_while_request_is_in_flight()
    {
        var gate = new TaskCompletionSource<IpcResponse>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var client = new FakeAgentServiceClient
        {
            SetUpdateAutoCheckHandler = (_, _) => gate.Task,
        };
        using var vm = Create(admin: true, client);
        Assert.True(await vm.InitializeAsync());

        var toggle = vm.SetAutoCheckEnabledAsync(false);

        Assert.True(vm.IsAutoCheckChangeInProgress);
        Assert.False(vm.CanToggleAutoCheck);
        Assert.False(await vm.SetAutoCheckEnabledAsync(true));
        Assert.False(vm.AutoCheckEnabled);
        Assert.Single(client.Requests.OfType<SetUpdateAutoCheckRequest>());

        gate.SetResult(AppTestData.OkUpdateStatus(
            AppTestData.UpdateStatus(autoCheckEnabled: false)));
        Assert.True(await toggle);
        Assert.False(vm.IsAutoCheckChangeInProgress);
        Assert.True(vm.CanToggleAutoCheck);
        Assert.False(vm.AutoCheckEnabled);
        Assert.Equal("Automatic update checks disabled.", vm.StatusMessage);
    }

    [Fact]
    public async Task Download_full_cycle_reports_progress_verifies_and_launches_installer()
    {
        var client = new FakeAgentServiceClient
        {
            UpdateStatusHandler = _ => Task.FromResult(
                AppTestData.OkUpdateStatus(AvailableSnapshot())),
        };
        var downloader = new FakeUpdateDownloader();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        downloader.Handler = async (_, _, progress, cancellationToken) =>
        {
            progress?.Report(new UpdateDownloadProgress(512, 1024));
            started.TrySetResult();
            await gate.Task.WaitAsync(cancellationToken);
            progress?.Report(new UpdateDownloadProgress(1024, 1024));
        };
        var verifier = new FakeUpdateFileVerifier();
        var store = new FakeUpdateFileStore();
        var launcher = new FakeUpdateInstallerLauncher();
        var shutdownCalls = 0;
        using var vm = Create(
            admin: true,
            client,
            downloader,
            verifier,
            store,
            launcher,
            shutdown: () => shutdownCalls++);
        Assert.True(await vm.InitializeAsync());
        var states = new List<UpdateDownloadState>();
        vm.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(SettingsUpdatesViewModel.DownloadState))
            {
                states.Add(vm.DownloadState);
            }
        };

        var task = vm.DownloadAndInstallAsync();
        await started.Task.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Equal(UpdateDownloadState.Downloading, vm.DownloadState);
        Assert.True(vm.IsDownloading);
        Assert.True(vm.IsDownloadBusy);
        Assert.Equal(50d, vm.DownloadProgressPercent);
        Assert.Equal("512 B / 1.0 KB", vm.DownloadProgressText);
        Assert.False(vm.IsDownloadProgressIndeterminate);
        Assert.False(vm.DownloadAndInstallCommand.CanExecute(null));
        Assert.False(await vm.DownloadAndInstallAsync());
        Assert.Equal(1, downloader.Calls);
        Assert.Equal("3.1.0", downloader.Requests[0].Version);
        Assert.Equal("TimeGuard-Setup-3.1.0-win-x64.exe", downloader.Requests[0].FileName);
        Assert.Equal(InstallerUrl, downloader.Requests[0].Url);
        Assert.Equal(Sha256, downloader.Requests[0].Sha256);
        Assert.Equal(1024L, downloader.Requests[0].SizeBytes);

        gate.SetResult();
        Assert.True(await task.WaitAsync(TimeSpan.FromSeconds(2)));

        Assert.Equal(UpdateDownloadState.Installing, vm.DownloadState);
        Assert.Equal((downloader.Destinations[0], Sha256), verifier.Requests[0]);
        Assert.Equal(1, launcher.Calls);
        Assert.Equal(1, shutdownCalls);
        Assert.Equal(2, verifier.Calls);
        Assert.Equal("Installer started.", vm.StatusMessage);
        Assert.Equal(
            [
                UpdateDownloadState.Downloading,
                UpdateDownloadState.Verifying,
                UpdateDownloadState.ReadyToInstall,
                UpdateDownloadState.Installing,
            ],
            states);
    }

    [Fact]
    public async Task Cancel_download_deletes_partial_file_and_allows_new_attempt()
    {
        var client = new FakeAgentServiceClient
        {
            UpdateStatusHandler = _ => Task.FromResult(
                AppTestData.OkUpdateStatus(AvailableSnapshot())),
        };
        var downloader = new FakeUpdateDownloader();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        downloader.Handler = async (_, _, _, cancellationToken) =>
        {
            started.TrySetResult();
            await Task.Delay(Timeout.Infinite, cancellationToken);
        };
        var verifier = new FakeUpdateFileVerifier();
        var store = new FakeUpdateFileStore();
        var launcher = new FakeUpdateInstallerLauncher();
        using var vm = Create(admin: true, client, downloader, verifier, store, launcher);
        Assert.True(await vm.InitializeAsync());

        var task = vm.DownloadAndInstallAsync();
        await started.Task.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.True(vm.CancelDownloadCommand.CanExecute(null));

        vm.CancelDownloadCommand.Execute(null);
        Assert.False(await task.WaitAsync(TimeSpan.FromSeconds(2)));

        Assert.Equal(UpdateDownloadState.Idle, vm.DownloadState);
        Assert.Equal("Update download cancelled.", vm.StatusMessage);
        Assert.Equal(StatusMessageKind.Info, vm.StatusKind);
        Assert.Single(store.DeletedFiles);
        Assert.Equal(0, verifier.Calls);
        Assert.Equal(0, launcher.Calls);
        Assert.True(vm.DownloadAndInstallCommand.CanExecute(null));

        downloader.Handler = null;
        Assert.True(await vm.DownloadAndInstallAsync());
        Assert.Equal(2, downloader.Calls);
    }

    [Fact]
    public async Task Invalid_hash_deletes_file_reports_error_and_blocks_installer()
    {
        var client = new FakeAgentServiceClient
        {
            UpdateStatusHandler = _ => Task.FromResult(
                AppTestData.OkUpdateStatus(AvailableSnapshot())),
        };
        var downloader = new FakeUpdateDownloader();
        var verifier = new FakeUpdateFileVerifier { Result = false };
        var store = new FakeUpdateFileStore();
        var launcher = new FakeUpdateInstallerLauncher();
        using var vm = Create(admin: true, client, downloader, verifier, store, launcher);
        Assert.True(await vm.InitializeAsync());

        Assert.False(await vm.DownloadAndInstallAsync());

        Assert.Equal(1, downloader.Calls);
        Assert.Equal(1, verifier.Calls);
        Assert.Equal(0, launcher.Calls);
        Assert.Equal(UpdateDownloadState.Failed, vm.DownloadState);
        Assert.True(vm.HasDownloadFailed);
        Assert.Contains("SHA-256", vm.StatusMessage);
        Assert.Equal(StatusMessageKind.Error, vm.StatusKind);
        Assert.Single(store.DeletedFiles);
        Assert.True(vm.DownloadAndInstallCommand.CanExecute(null));
    }

    [Fact]
    public async Task Download_error_reports_error_and_retry_downloads_again()
    {
        var client = new FakeAgentServiceClient
        {
            UpdateStatusHandler = _ => Task.FromResult(
                AppTestData.OkUpdateStatus(AvailableSnapshot())),
        };
        var downloader = new FakeUpdateDownloader();
        var downloadCalls = 0;
        downloader.Handler = (_, _, _, _) =>
        {
            if (Interlocked.Increment(ref downloadCalls) == 1)
            {
                return Task.FromException(new IOException("Network download failed."));
            }

            return Task.CompletedTask;
        };
        var verifier = new FakeUpdateFileVerifier();
        var store = new FakeUpdateFileStore();
        var launcher = new FakeUpdateInstallerLauncher();
        var shutdownCalls = 0;
        using var vm = Create(
            admin: true,
            client,
            downloader,
            verifier,
            store,
            launcher,
            shutdown: () => shutdownCalls++);
        Assert.True(await vm.InitializeAsync());

        Assert.False(await vm.DownloadAndInstallAsync());
        Assert.Equal(UpdateDownloadState.Failed, vm.DownloadState);
        Assert.Equal("Network download failed.", vm.StatusMessage);
        Assert.Equal(StatusMessageKind.Error, vm.StatusKind);
        Assert.Equal(0, verifier.Calls);
        Assert.Equal(0, launcher.Calls);
        Assert.Single(store.DeletedFiles);

        Assert.True(await vm.DownloadAndInstallAsync());
        Assert.Equal(2, downloader.Calls);
        Assert.Equal(2, verifier.Calls);
        Assert.Equal(1, launcher.Calls);
        Assert.Equal(1, shutdownCalls);
        Assert.Equal(UpdateDownloadState.Installing, vm.DownloadState);
    }

    [Fact]
    public async Task Uac_cancel_keeps_verified_file_and_retry_launches_without_redownload()
    {
        var client = new FakeAgentServiceClient
        {
            UpdateStatusHandler = _ => Task.FromResult(
                AppTestData.OkUpdateStatus(AvailableSnapshot())),
        };
        var downloader = new FakeUpdateDownloader();
        var verifier = new FakeUpdateFileVerifier();
        var store = new FakeUpdateFileStore();
        var launcher = new FakeUpdateInstallerLauncher();
        var launchCalls = 0;
        launcher.Handler = (_, _) => Task.FromResult(
            Interlocked.Increment(ref launchCalls) == 1
                ? OperationResult.Cancel()
                : OperationResult.Ok());
        var shutdownCalls = 0;
        using var vm = Create(
            admin: true,
            client,
            downloader,
            verifier,
            store,
            launcher,
            shutdown: () => shutdownCalls++);
        Assert.True(await vm.InitializeAsync());

        Assert.False(await vm.DownloadAndInstallAsync());

        Assert.Equal(UpdateDownloadState.ReadyToInstall, vm.DownloadState);
        Assert.True(vm.IsReadyToInstall);
        Assert.Equal("Installation was cancelled.", vm.StatusMessage);
        Assert.Equal(StatusMessageKind.Warning, vm.StatusKind);
        Assert.Equal(1, downloader.Calls);
        Assert.Equal(2, verifier.Calls);
        Assert.Equal(1, launcher.Calls);
        Assert.Empty(store.DeletedFiles);
        Assert.True(vm.DownloadAndInstallCommand.CanExecute(null));

        Assert.True(await vm.DownloadAndInstallAsync());

        Assert.Equal(1, downloader.Calls);
        Assert.Equal(3, verifier.Calls);
        Assert.Equal(2, launcher.Calls);
        Assert.Equal(1, shutdownCalls);
        Assert.Equal(UpdateDownloadState.Installing, vm.DownloadState);
    }

    [Fact]
    public async Task Cached_verified_file_is_reverified_before_elevated_launch()
    {
        var client = new FakeAgentServiceClient
        {
            UpdateStatusHandler = _ => Task.FromResult(
                AppTestData.OkUpdateStatus(AvailableSnapshot())),
        };
        var downloader = new FakeUpdateDownloader();
        var verifier = new FakeUpdateFileVerifier();
        var verifyCalls = 0;
        verifier.Handler = (_, _, _) => Task.FromResult(
            Interlocked.Increment(ref verifyCalls) <= 2);
        var store = new FakeUpdateFileStore();
        var launcher = new FakeUpdateInstallerLauncher
        {
            Handler = (_, _) => Task.FromResult(OperationResult.Cancel()),
        };
        using var vm = Create(admin: true, client, downloader, verifier, store, launcher);
        Assert.True(await vm.InitializeAsync());

        Assert.False(await vm.DownloadAndInstallAsync());
        Assert.Equal(UpdateDownloadState.ReadyToInstall, vm.DownloadState);
        Assert.Equal(2, verifyCalls);
        Assert.Equal(1, launcher.Calls);

        Assert.False(await vm.DownloadAndInstallAsync());

        Assert.Equal(UpdateDownloadState.Failed, vm.DownloadState);
        Assert.Contains("SHA-256", vm.StatusMessage);
        Assert.Equal(3, verifyCalls);
        Assert.Equal(1, launcher.Calls);
        Assert.Equal(1, downloader.Calls);
        Assert.Single(store.DeletedFiles);
    }

    [Fact]
    public async Task Update_card_stays_visible_while_downloading_when_service_status_changes()
    {
        var client = new FakeAgentServiceClient
        {
            UpdateStatusHandler = _ => Task.FromResult(
                AppTestData.OkUpdateStatus(AvailableSnapshot())),
        };
        var downloader = new FakeUpdateDownloader();
        var started = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        downloader.Handler = async (_, _, _, cancellationToken) =>
        {
            started.TrySetResult();
            await Task.Delay(Timeout.Infinite, cancellationToken);
        };
        using var vm = Create(admin: true, client, downloader);
        Assert.True(await vm.InitializeAsync());
        var download = vm.DownloadAndInstallAsync();
        await started.Task.WaitAsync(TimeSpan.FromSeconds(2));

        client.UpdateStatusHandler = _ => Task.FromResult(
            AppTestData.OkUpdateStatus(
                AppTestData.UpdateStatus(status: UpdateCheckStatus.Checking)));
        Assert.True(await vm.RefreshAsync());

        Assert.False(vm.IsUpdateAvailable);
        Assert.True(vm.IsDownloading);
        Assert.True(vm.ShowUpdateCard);
        Assert.True(vm.CancelDownloadCommand.CanExecute(null));

        vm.CancelDownload();
        Assert.False(await download.WaitAsync(TimeSpan.FromSeconds(2)));
    }

    [Fact]
    public async Task Cancel_during_verification_discards_verified_file_and_next_attempt_redownloads()
    {
        var client = new FakeAgentServiceClient
        {
            UpdateStatusHandler = _ => Task.FromResult(
                AppTestData.OkUpdateStatus(AvailableSnapshot())),
        };
        var downloader = new FakeUpdateDownloader();
        var verifier = new FakeUpdateFileVerifier();
        var verifyingStarted = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var verifyGate = new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        verifier.Handler = async (_, _, _) =>
        {
            verifyingStarted.TrySetResult();
            return await verifyGate.Task;
        };
        var store = new FakeUpdateFileStore();
        var launcher = new FakeUpdateInstallerLauncher();
        using var vm = Create(admin: true, client, downloader, verifier, store, launcher);
        Assert.True(await vm.InitializeAsync());

        var task = vm.DownloadAndInstallAsync();
        await verifyingStarted.Task.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(UpdateDownloadState.Verifying, vm.DownloadState);
        Assert.True(vm.CancelDownloadCommand.CanExecute(null));

        vm.CancelDownload();
        verifyGate.SetResult(true);
        Assert.False(await task.WaitAsync(TimeSpan.FromSeconds(2)));

        Assert.Equal(UpdateDownloadState.Idle, vm.DownloadState);
        Assert.Equal("Update download cancelled.", vm.StatusMessage);
        Assert.Single(store.DeletedFiles);
        Assert.Equal(0, launcher.Calls);

        verifier.Handler = null;
        Assert.Equal(1, downloader.Calls);
        Assert.True(await vm.DownloadAndInstallAsync());
        Assert.Equal(2, downloader.Calls);
        Assert.Equal(1, launcher.Calls);
    }

    [Fact]
    public async Task Progress_reports_are_marshaled_and_stale_reports_are_ignored()
    {
        var client = new FakeAgentServiceClient
        {
            UpdateStatusHandler = _ => Task.FromResult(
                AppTestData.OkUpdateStatus(AvailableSnapshot())),
        };
        var downloader = new FakeUpdateDownloader();
        var started = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var downloadGate = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        IProgress<UpdateDownloadProgress>? capturedProgress = null;
        downloader.Handler = async (_, _, progress, cancellationToken) =>
        {
            capturedProgress = progress;
            progress?.Report(new UpdateDownloadProgress(256, 1024));
            started.TrySetResult();
            await downloadGate.Task.WaitAsync(cancellationToken);
        };
        var dispatcher = new QueuedUiDispatcher();
        using var vm = Create(
            admin: true,
            client,
            downloader,
            dispatcher: dispatcher);
        Assert.True(await vm.InitializeAsync());

        var task = vm.DownloadAndInstallAsync();
        await started.Task.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Single(dispatcher.Actions);
        Assert.Equal(0d, vm.DownloadProgressPercent);

        dispatcher.Drain();
        Assert.Equal(25d, vm.DownloadProgressPercent);
        Assert.Equal("256 B / 1.0 KB", vm.DownloadProgressText);
        Assert.Equal("Downloading update...", vm.DownloadStateText);

        vm.CancelDownload();
        Assert.False(await task);
        dispatcher.Drain();
        capturedProgress!.Report(new UpdateDownloadProgress(900, 1024));
        dispatcher.Drain();
        Assert.Equal(0d, vm.DownloadProgressPercent);
        Assert.Equal(UpdateDownloadState.Idle, vm.DownloadState);
    }

    [Fact]
    public async Task Unavailable_platform_services_report_error_instead_of_throwing()
    {
        var client = new FakeAgentServiceClient
        {
            UpdateStatusHandler = _ => Task.FromResult(
                AppTestData.OkUpdateStatus(AvailableSnapshot())),
        };
        using var vm = new SettingsUpdatesViewModel(
            Session(admin: true),
            client,
            new UnavailableUpdateDownloader(),
            new UnavailableUpdateFileVerifier(),
            new UnavailableUpdateFileStore(),
            new UnavailableUpdateInstallerLauncher(),
            new ManualAppTimeProvider(),
            new FakeExternalLinkService());
        Assert.True(await vm.InitializeAsync());

        Assert.False(await vm.DownloadAndInstallAsync());
        Assert.Equal(UpdateDownloadState.Failed, vm.DownloadState);
        Assert.Equal(StatusMessageKind.Error, vm.StatusKind);
        Assert.Contains("unavailable", vm.StatusMessage, StringComparison.OrdinalIgnoreCase);
        Assert.False(vm.IsDownloadBusy);
    }

    [Fact]
    public async Task Active_flag_controls_polling_and_dispose_cancels_download()
    {
        var time = new ManualAppTimeProvider();
        var client = new FakeAgentServiceClient
        {
            UpdateStatusHandler = _ => Task.FromResult(
                AppTestData.OkUpdateStatus(AppTestData.UpdateStatus())),
        };
        var downloader = new FakeUpdateDownloader();
        var downloadStarted = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        downloader.Handler = async (_, _, _, cancellationToken) =>
        {
            downloadStarted.TrySetResult();
            await Task.Delay(Timeout.Infinite, cancellationToken);
        };
        var store = new FakeUpdateFileStore();
        var vm = Create(admin: true, client, downloader, store: store, time: time);
        vm.SetActive(false);
        Assert.True(await vm.InitializeAsync());
        Assert.Equal(1, client.UpdateStatusCalls);

        time.Advance(SettingsUpdatesViewModel.RefreshInterval);
        await Task.Delay(30);
        Assert.Equal(1, client.UpdateStatusCalls);

        vm.SetActive(true);
        time.Advance(SettingsUpdatesViewModel.RefreshInterval);
        await WaitUntilAsync(() => client.UpdateStatusCalls >= 2, "polling after activation");
        var calls = client.UpdateStatusCalls;
        vm.SetActive(false);
        await Task.Delay(30);
        time.Advance(SettingsUpdatesViewModel.RefreshInterval);
        await Task.Delay(30);
        Assert.Equal(calls, client.UpdateStatusCalls);

        client.UpdateStatusHandler = _ => Task.FromResult(
            AppTestData.OkUpdateStatus(AvailableSnapshot()));
        Assert.True(await vm.RefreshAsync());
        Assert.True(vm.IsUpdateAvailable);
        var downloadTask = vm.DownloadAndInstallAsync();
        await downloadStarted.Task.WaitAsync(TimeSpan.FromSeconds(2));

        vm.Dispose();

        Assert.False(await downloadTask.WaitAsync(TimeSpan.FromSeconds(2)));
        Assert.Equal(UpdateDownloadState.Idle, vm.DownloadState);
        Assert.Single(store.DeletedFiles);
        Assert.False(vm.DownloadAndInstallCommand.CanExecute(null));
        Assert.Empty(store.ExistingFiles);
    }

    [Fact]
    public async Task Refresh_failure_keeps_previous_snapshot()
    {
        var client = new FakeAgentServiceClient
        {
            UpdateStatusHandler = _ => Task.FromResult(
                AppTestData.OkUpdateStatus(AvailableSnapshot())),
        };
        using var vm = Create(admin: true, client);
        Assert.True(await vm.InitializeAsync());
        client.UpdateStatusHandler = _ => Task.FromResult(
            IpcResponse.Error(IpcErrorCodes.InternalError, "Service unavailable."));

        Assert.False(await vm.RefreshAsync());

        Assert.True(vm.IsUpdateAvailable);
        Assert.Equal("3.1.0", vm.LatestVersion);
        Assert.Equal(StatusMessageKind.None, vm.StatusKind);
    }

    [Fact]
    public async Task Manual_only_update_offers_release_page_and_never_starts_download()
    {
        var client = new FakeAgentServiceClient
        {
            UpdateStatusHandler = _ => Task.FromResult(AppTestData.OkUpdateStatus(
                AvailableSnapshot(includeInstaller: false))),
        };
        var downloader = new FakeUpdateDownloader();
        var links = new FakeExternalLinkService();
        using var vm = Create(admin: true, client, downloader, links: links);
        Assert.True(await vm.InitializeAsync());

        Assert.True(vm.IsUpdateAvailable);
        Assert.False(vm.CanAutoInstall);
        Assert.True(vm.IsManualOnly);
        Assert.Contains("Open the release page", vm.ManualInstallHintText);
        Assert.True(vm.OpenReleasePageCommand.CanExecute(null));
        Assert.False(vm.DownloadAndInstallCommand.CanExecute(null));
        Assert.False(await vm.DownloadAndInstallAsync());
        Assert.Equal(0, downloader.Calls);

        Assert.True(vm.OpenReleasePage());
        Assert.Equal([ReleasePageUrl], links.OpenedUrls);
    }

    [Fact]
    public async Task Missing_checksum_is_manual_only_even_if_service_supplied_url()
    {
        var client = new FakeAgentServiceClient
        {
            UpdateStatusHandler = _ => Task.FromResult(AppTestData.OkUpdateStatus(
                AvailableSnapshot(includeInstaller: true, includeChecksum: false))),
        };
        var downloader = new FakeUpdateDownloader();
        using var vm = Create(admin: true, client, downloader);
        Assert.True(await vm.InitializeAsync());

        Assert.True(vm.IsManualOnly);
        Assert.False(vm.CanAutoInstall);
        Assert.False(await vm.DownloadAndInstallAsync());
        Assert.Equal(0, downloader.Calls);
    }
}
