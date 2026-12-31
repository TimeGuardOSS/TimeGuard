using Microsoft.Extensions.Logging;
using TimeGuard.Core;
using TimeGuard.Ipc.Contracts;
using TimeGuard.Service.Updates;

namespace TimeGuard.Service.Tests.Updates;

public sealed class UpdateCheckServiceTests
{
    private const string ShaUpper =
        "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA";
    private const string ShaLower =
        "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";

    [Fact]
    public void Initial_snapshot_is_idle_with_current_version_and_auto_check_setting()
    {
        using var harness = new UpdateTestHarness();

        var snapshot = harness.Service.GetSnapshot();

        Assert.Equal("3.0.0", snapshot.CurrentVersion);
        Assert.Equal(UpdateCheckStatus.Idle, snapshot.Status);
        Assert.True(snapshot.AutoCheckEnabled);
        Assert.Null(snapshot.LatestVersion);
        Assert.Null(snapshot.LastCheckedAtUtc);
        Assert.Null(snapshot.LastError);
        Assert.Null(snapshot.InstallerUrl);
        Assert.Null(snapshot.InstallerSizeBytes);
        Assert.Null(snapshot.InstallerSha256);
        Assert.Null(snapshot.ReleasePageUrl);
    }

    [Fact]
    public async Task Automatic_check_runs_when_due_initially_and_not_again_same_local_day()
    {
        using var harness = new UpdateTestHarness();
        harness.Client.Result = UpdateTestHarness.CreateLookup();
        var startedAt = harness.Time.Now;

        Assert.Equal(TimeSpan.Zero, harness.Service.GetNextAutomaticDelay());
        Assert.True(await harness.Service.RunPendingCheckAsync());

        var snapshot = harness.Service.GetSnapshot();
        Assert.Equal(UpdateCheckStatus.Available, snapshot.Status);
        Assert.Equal("3.1.0", snapshot.LatestVersion);
        Assert.Equal(startedAt, snapshot.LastCheckedAtUtc);
        Assert.Null(snapshot.LastError);
        Assert.Equal(1, harness.Client.Calls);

        var delay = harness.Service.GetNextAutomaticDelay();
        Assert.Equal(TimeSpan.FromHours(14), delay);
        Assert.False(await harness.Service.RunPendingCheckAsync());
        Assert.Equal(1, harness.Client.Calls);

        harness.Time.Now += TimeSpan.FromHours(2);
        Assert.Equal(TimeSpan.FromHours(12), harness.Service.GetNextAutomaticDelay());
        Assert.False(await harness.Service.RunPendingCheckAsync());
        Assert.Equal(1, harness.Client.Calls);
    }

    [Fact]
    public async Task Automatic_check_is_due_again_on_next_local_calendar_day()
    {
        using var harness = new UpdateTestHarness();
        harness.Client.Result = UpdateTestHarness.CreateLookup(includeChecksum: false, installerSha256: null);
        Assert.True(await harness.Service.RunPendingCheckAsync());
        Assert.Equal(1, harness.Client.Calls);

        harness.Time.Now = new DateTimeOffset(2026, 12, 29, 0, 0, 0, TimeSpan.Zero);

        Assert.Equal(TimeSpan.Zero, harness.Service.GetNextAutomaticDelay());
        harness.Client.Result = new UpdateReleaseLookup();
        Assert.True(await harness.Service.RunPendingCheckAsync());
        Assert.Equal(2, harness.Client.Calls);
        Assert.Equal(UpdateCheckStatus.UpToDate, harness.Service.GetSnapshot().Status);
    }

    [Fact]
    public async Task Automatic_check_uses_local_time_zone_for_calendar_day_and_midnight()
    {
        var zone = TimeZoneInfo.CreateCustomTimeZone(
            "TimeGuardTest+02",
            TimeSpan.FromHours(2),
            "TimeGuardTest+02",
            "TimeGuardTest+02");
        using var harness = new UpdateTestHarness(
            nowUtc: new DateTimeOffset(2026, 12, 28, 20, 30, 0, TimeSpan.Zero),
            localTimeZone: zone);
        harness.Client.Result = new UpdateReleaseLookup();

        Assert.True(await harness.Service.RunPendingCheckAsync());
        Assert.Equal(TimeSpan.FromHours(1.5), harness.Service.GetNextAutomaticDelay());
        Assert.False(await harness.Service.RunPendingCheckAsync());

        harness.Time.Now = new DateTimeOffset(2026, 12, 28, 22, 0, 0, TimeSpan.Zero);
        Assert.Equal(TimeSpan.Zero, harness.Service.GetNextAutomaticDelay());
        Assert.True(await harness.Service.RunPendingCheckAsync());
        Assert.Equal(2, harness.Client.Calls);
    }

    [Fact]
    public async Task Manual_check_runs_when_auto_check_is_disabled()
    {
        using var harness = new UpdateTestHarness(autoCheck: false);
        harness.Client.Result = UpdateTestHarness.CreateLookup();

        Assert.Null(harness.Service.GetNextAutomaticDelay());
        Assert.False(await harness.Service.RunPendingCheckAsync());
        Assert.Equal(0, harness.Client.Calls);
        Assert.Equal(UpdateCheckStatus.Idle, harness.Service.GetSnapshot().Status);

        harness.Service.RequestManualCheck();
        Assert.Equal(UpdateCheckStatus.Checking, harness.Service.GetSnapshot().Status);

        Assert.True(await harness.Service.RunPendingCheckAsync());
        Assert.Equal(1, harness.Client.Calls);
        var snapshot = harness.Service.GetSnapshot();
        Assert.Equal(UpdateCheckStatus.Available, snapshot.Status);
        Assert.False(snapshot.AutoCheckEnabled);
    }

    [Fact]
    public async Task Manual_request_marks_checking_immediately_and_single_flights_concurrent_requests()
    {
        using var harness = new UpdateTestHarness(autoCheck: false);
        var gate = new TaskCompletionSource<UpdateReleaseLookup>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        harness.Client.Handler = (_, _) => gate.Task;

        harness.Service.RequestManualCheck();
        Assert.Equal(UpdateCheckStatus.Checking, harness.Service.GetSnapshot().Status);
        var runTask = harness.Service.RunPendingCheckAsync();
        await harness.Client.WaitForCallsAsync(1);

        Assert.Equal(UpdateCheckStatus.Checking, harness.Service.GetSnapshot().Status);
        harness.Service.RequestManualCheck();
        Assert.False(await harness.Service.RunPendingCheckAsync());
        Assert.Equal(1, harness.Client.Calls);

        gate.SetResult(new UpdateReleaseLookup());
        Assert.True(await runTask);
        Assert.False(await harness.Service.RunPendingCheckAsync());
        Assert.Equal(1, harness.Client.Calls);
        Assert.Equal(UpdateCheckStatus.UpToDate, harness.Service.GetSnapshot().Status);
    }

    [Fact]
    public async Task Success_stores_available_release_and_normalizes_checksum()
    {
        using var harness = new UpdateTestHarness();
        var selected = UpdateTestHarness.CreateSelected();
        harness.Client.Result = new UpdateReleaseLookup(selected, ShaUpper);

        Assert.True(await harness.Service.RunPendingCheckAsync());

        var snapshot = harness.Service.GetSnapshot();
        Assert.Equal(UpdateCheckStatus.Available, snapshot.Status);
        Assert.Equal("3.1.0", snapshot.LatestVersion);
        Assert.Equal(selected.Installer!.DownloadUrl, snapshot.InstallerUrl);
        Assert.Equal(123456, snapshot.InstallerSizeBytes);
        Assert.Equal(ShaLower, snapshot.InstallerSha256);
        Assert.Equal(selected.Release.PageUrl, snapshot.ReleasePageUrl);
        Assert.Equal(harness.Time.Now, snapshot.LastCheckedAtUtc);
        Assert.Null(snapshot.LastError);

        var saved = harness.LoadState();
        Assert.Equal("3.1.0", saved.LatestVersion);
        Assert.Equal(selected.Installer!.DownloadUrl, saved.InstallerUrl);
        Assert.Equal(123456, saved.InstallerSizeBytes);
        Assert.Equal(ShaLower, saved.InstallerSha256);
        Assert.Equal(selected.Release.PageUrl, saved.ReleasePageUrl);
        Assert.Equal(harness.Time.Now, saved.LastSuccessfulCheckAtUtc);
        Assert.Equal(harness.Time.Now, saved.LastCheckedAtUtc);
    }

    [Fact]
    public async Task Success_without_checksum_offers_release_page_only_and_no_download_url()
    {
        using var harness = new UpdateTestHarness();
        var selected = UpdateTestHarness.CreateSelected(includeChecksum: false);
        harness.Client.Result = new UpdateReleaseLookup(selected, installerSha256: null);

        Assert.True(await harness.Service.RunPendingCheckAsync());

        var snapshot = harness.Service.GetSnapshot();
        Assert.Equal(UpdateCheckStatus.Available, snapshot.Status);
        Assert.Equal("3.1.0", snapshot.LatestVersion);
        Assert.Null(snapshot.InstallerUrl);
        Assert.Null(snapshot.InstallerSizeBytes);
        Assert.Null(snapshot.InstallerSha256);
        Assert.Equal(selected.Release.PageUrl, snapshot.ReleasePageUrl);
    }

    [Fact]
    public async Task Success_without_installer_offers_release_page_only()
    {
        using var harness = new UpdateTestHarness();
        var selected = UpdateTestHarness.CreateSelected(includeInstaller: false);
        harness.Client.Result = new UpdateReleaseLookup(selected, installerSha256: null);

        Assert.True(await harness.Service.RunPendingCheckAsync());

        var snapshot = harness.Service.GetSnapshot();
        Assert.Equal(UpdateCheckStatus.Available, snapshot.Status);
        Assert.Equal("3.1.0", snapshot.LatestVersion);
        Assert.Null(snapshot.InstallerUrl);
        Assert.Null(snapshot.InstallerSizeBytes);
        Assert.Null(snapshot.InstallerSha256);
        Assert.Equal(selected.Release.PageUrl, snapshot.ReleasePageUrl);
        var saved = harness.LoadState();
        Assert.Null(saved.InstallerUrl);
        Assert.Equal(selected.Release.PageUrl, saved.ReleasePageUrl);
    }

    [Fact]
    public async Task Success_with_invalid_checksum_offers_release_page_only()
    {
        using var harness = new UpdateTestHarness();
        var selected = UpdateTestHarness.CreateSelected();
        harness.Client.Result = new UpdateReleaseLookup(selected, installerSha256: "not-a-sha");

        Assert.True(await harness.Service.RunPendingCheckAsync());

        var snapshot = harness.Service.GetSnapshot();
        Assert.Equal(UpdateCheckStatus.Available, snapshot.Status);
        Assert.Equal("3.1.0", snapshot.LatestVersion);
        Assert.Null(snapshot.InstallerUrl);
        Assert.Null(snapshot.InstallerSizeBytes);
        Assert.Null(snapshot.InstallerSha256);
        Assert.Equal(selected.Release.PageUrl, snapshot.ReleasePageUrl);
    }

    [Fact]
    public void Restored_state_with_unverified_installer_hides_download_fields()
    {
        var previous = new DateTimeOffset(2026, 12, 27, 10, 0, 0, TimeSpan.Zero);
        var initialState = new UpdateState
        {
            LastCheckedAtUtc = previous,
            LastSuccessfulCheckAtUtc = previous,
            LatestVersion = "3.1.0",
            InstallerUrl = "https://github.com/TimeGuardOSS/TimeGuard/releases/download/v3.1.0/TimeGuard-Setup-3.1.0-win-x64.exe",
            InstallerSizeBytes = 123456,
            InstallerSha256 = null,
            ReleasePageUrl = "https://github.com/TimeGuardOSS/TimeGuard/releases/tag/v3.1.0",
        };
        using var harness = new UpdateTestHarness(initialState: initialState);

        var snapshot = harness.Service.GetSnapshot();

        Assert.Equal(UpdateCheckStatus.Available, snapshot.Status);
        Assert.Null(snapshot.InstallerUrl);
        Assert.Null(snapshot.InstallerSizeBytes);
        Assert.Null(snapshot.InstallerSha256);
        Assert.Equal(initialState.ReleasePageUrl, snapshot.ReleasePageUrl);
    }

    [Fact]
    public async Task Up_to_date_check_clears_previous_installer_fields()
    {
        var previousTime = new DateTimeOffset(2026, 12, 27, 10, 0, 0, TimeSpan.Zero);
        var previous = UpdateTestHarness.CreateLookup();
        var initialState = new UpdateState
        {
            LastCheckedAtUtc = previousTime,
            LastSuccessfulCheckAtUtc = previousTime,
            LatestVersion = "3.1.0",
            InstallerUrl = previous.Selected!.Installer!.DownloadUrl,
            InstallerSizeBytes = previous.Selected.Installer.SizeBytes,
            InstallerSha256 = ShaLower,
            ReleasePageUrl = previous.Selected.Release.PageUrl,
        };
        using var harness = new UpdateTestHarness(initialState: initialState);
        harness.Client.Result = new UpdateReleaseLookup();

        Assert.True(await harness.Service.RunPendingCheckAsync());

        var snapshot = harness.Service.GetSnapshot();
        Assert.Equal(UpdateCheckStatus.UpToDate, snapshot.Status);
        Assert.Equal("3.0.0", snapshot.LatestVersion);
        Assert.Null(snapshot.InstallerUrl);
        Assert.Null(snapshot.InstallerSizeBytes);
        Assert.Null(snapshot.InstallerSha256);
        Assert.Null(snapshot.ReleasePageUrl);

        var saved = harness.LoadState();
        Assert.Equal("3.0.0", saved.LatestVersion);
        Assert.Null(saved.InstallerUrl);
        Assert.Null(saved.InstallerSizeBytes);
        Assert.Null(saved.InstallerSha256);
        Assert.Null(saved.ReleasePageUrl);
    }

    [Fact]
    public async Task Error_preserves_last_successful_metadata_and_reports_error_status()
    {
        using var harness = new UpdateTestHarness();
        harness.Client.Result = UpdateTestHarness.CreateLookup();
        Assert.True(await harness.Service.RunPendingCheckAsync());
        var successTime = harness.Time.Now;
        var expected = harness.Service.GetSnapshot();

        harness.Time.Now += TimeSpan.FromHours(2);
        harness.Client.Handler = (_, _) => Task.FromException<UpdateReleaseLookup>(
            new UpdateCheckException("GitHub returned HTTP 503 while checking for updates."));
        harness.Service.RequestManualCheck();
        Assert.True(await harness.Service.RunPendingCheckAsync());

        var snapshot = harness.Service.GetSnapshot();
        Assert.Equal(UpdateCheckStatus.Error, snapshot.Status);
        Assert.Equal("GitHub returned HTTP 503 while checking for updates.", snapshot.LastError);
        Assert.Equal(harness.Time.Now, snapshot.LastCheckedAtUtc);
        Assert.Equal("3.1.0", snapshot.LatestVersion);
        Assert.Equal(expected.InstallerUrl, snapshot.InstallerUrl);
        Assert.Equal(expected.InstallerSizeBytes, snapshot.InstallerSizeBytes);
        Assert.Equal(expected.InstallerSha256, snapshot.InstallerSha256);
        Assert.Equal(expected.ReleasePageUrl, snapshot.ReleasePageUrl);

        var saved = harness.LoadState();
        Assert.Equal(successTime, saved.LastSuccessfulCheckAtUtc);
        Assert.Equal(harness.Time.Now, saved.LastErrorAtUtc);
        Assert.Equal("GitHub returned HTTP 503 while checking for updates.", saved.LastError);
        Assert.Equal(expected.InstallerUrl, saved.InstallerUrl);
        Assert.Contains(harness.Logger.Entries, entry =>
            entry.Level == LogLevel.Warning
            && entry.Message.Contains("Update check failed", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Failed_check_waits_for_retry_delay_then_retries()
    {
        using var harness = new UpdateTestHarness(
            options: new UpdateOptions { RetryDelay = TimeSpan.FromHours(1) });
        harness.Client.Handler = (_, _) => Task.FromException<UpdateReleaseLookup>(
            new UpdateCheckException("Could not reach GitHub while checking for updates."));

        Assert.True(await harness.Service.RunPendingCheckAsync());
        Assert.Equal(1, harness.Client.Calls);
        Assert.Equal(UpdateCheckStatus.Error, harness.Service.GetSnapshot().Status);
        Assert.Equal(TimeSpan.FromHours(1), harness.Service.GetNextAutomaticDelay());

        harness.Time.Now += TimeSpan.FromMinutes(30);
        Assert.Equal(TimeSpan.FromMinutes(30), harness.Service.GetNextAutomaticDelay());
        Assert.False(await harness.Service.RunPendingCheckAsync());
        Assert.Equal(1, harness.Client.Calls);

        harness.Time.Now += TimeSpan.FromMinutes(30);
        harness.Client.Handler = null;
        harness.Client.Result = UpdateTestHarness.CreateLookup();
        Assert.Equal(TimeSpan.Zero, harness.Service.GetNextAutomaticDelay());
        Assert.True(await harness.Service.RunPendingCheckAsync());
        Assert.Equal(2, harness.Client.Calls);

        var snapshot = harness.Service.GetSnapshot();
        Assert.Equal(UpdateCheckStatus.Available, snapshot.Status);
        Assert.Null(snapshot.LastError);
        var saved = harness.LoadState();
        Assert.Null(saved.LastError);
        Assert.Null(saved.LastErrorAtUtc);
        Assert.Equal(harness.Time.Now, saved.LastSuccessfulCheckAtUtc);
    }

    [Fact]
    public async Task Manual_check_bypasses_retry_delay_and_success_clears_error()
    {
        using var harness = new UpdateTestHarness(
            autoCheck: false,
            options: new UpdateOptions { RetryDelay = TimeSpan.FromHours(1) });
        harness.Client.Handler = (_, _) => Task.FromException<UpdateReleaseLookup>(
            new UpdateCheckException("Could not reach GitHub while checking for updates."));
        harness.Service.RequestManualCheck();
        Assert.True(await harness.Service.RunPendingCheckAsync());
        Assert.Equal(UpdateCheckStatus.Error, harness.Service.GetSnapshot().Status);

        harness.Time.Now += TimeSpan.FromMinutes(5);
        Assert.False(await harness.Service.RunPendingCheckAsync());
        Assert.Equal(1, harness.Client.Calls);

        harness.Client.Handler = null;
        harness.Client.Result = new UpdateReleaseLookup();
        harness.Service.RequestManualCheck();
        Assert.True(await harness.Service.RunPendingCheckAsync());
        Assert.Equal(2, harness.Client.Calls);

        var snapshot = harness.Service.GetSnapshot();
        Assert.Equal(UpdateCheckStatus.UpToDate, snapshot.Status);
        Assert.Null(snapshot.LastError);
        Assert.Null(snapshot.InstallerUrl);
        var saved = harness.LoadState();
        Assert.Null(saved.LastError);
        Assert.Null(saved.LastErrorAtUtc);
        Assert.Equal(harness.Time.Now, saved.LastSuccessfulCheckAtUtc);
    }

    [Fact]
    public async Task State_is_persisted_and_loaded_by_a_new_service_instance()
    {
        using var harness = new UpdateTestHarness();
        harness.Client.Result = UpdateTestHarness.CreateLookup();
        Assert.True(await harness.Service.RunPendingCheckAsync());
        var expected = harness.Service.GetSnapshot();

        var restarted = harness.CreateRestartedService();
        var restored = restarted.GetSnapshot();

        Assert.Equal(expected.Status, restored.Status);
        Assert.Equal(expected.LatestVersion, restored.LatestVersion);
        Assert.Equal(expected.InstallerUrl, restored.InstallerUrl);
        Assert.Equal(expected.InstallerSizeBytes, restored.InstallerSizeBytes);
        Assert.Equal(expected.InstallerSha256, restored.InstallerSha256);
        Assert.Equal(expected.ReleasePageUrl, restored.ReleasePageUrl);
        Assert.Equal(expected.LastCheckedAtUtc, restored.LastCheckedAtUtc);

        Assert.False(await restarted.RunPendingCheckAsync());
        Assert.Equal(1, harness.Client.Calls);
        Assert.True(restarted.GetNextAutomaticDelay() > TimeSpan.Zero);
    }

    [Fact]
    public async Task Storage_save_failure_is_logged_and_does_not_crash_check()
    {
        var store = new ThrowingSaveUpdateStateStore();
        using var harness = new UpdateTestHarness(
            autoCheck: false,
            stateStore: store);
        harness.Client.Result = UpdateTestHarness.CreateLookup();

        harness.Service.RequestManualCheck();
        Assert.True(await harness.Service.RunPendingCheckAsync());

        Assert.Equal(UpdateCheckStatus.Available, harness.Service.GetSnapshot().Status);
        Assert.Equal(1, store.SaveCalls);
        Assert.Contains(harness.Logger.Entries, entry =>
            entry.Level == LogLevel.Error
            && entry.Message.Contains("Failed to save update state", StringComparison.Ordinal));

        harness.Client.Handler = (_, _) => Task.FromException<UpdateReleaseLookup>(
            new UpdateCheckException("The update check failed."));
        harness.Service.RequestManualCheck();
        Assert.True(await harness.Service.RunPendingCheckAsync());
        Assert.Equal(UpdateCheckStatus.Error, harness.Service.GetSnapshot().Status);
        Assert.Equal(2, store.SaveCalls);
        Assert.True(harness.Logger.Entries.Count(entry => entry.Level == LogLevel.Error) >= 2);
    }

    [Fact]
    public async Task Cancellation_of_check_does_not_store_error()
    {
        using var harness = new UpdateTestHarness();
        harness.Client.Handler = async (_, cancellationToken) =>
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return new UpdateReleaseLookup();
        };
        using var cts = new CancellationTokenSource();

        var runTask = harness.Service.RunPendingCheckAsync(cts.Token);
        await harness.Client.WaitForCallsAsync(1);
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => runTask);
        var snapshot = harness.Service.GetSnapshot();
        Assert.Equal(UpdateCheckStatus.Idle, snapshot.Status);
        Assert.Null(snapshot.LastError);
        Assert.Null(snapshot.LastCheckedAtUtc);
        var saved = harness.LoadState();
        Assert.Null(saved.LastError);
        Assert.Null(saved.LastCheckedAtUtc);
        Assert.DoesNotContain(harness.Logger.Entries, entry =>
            entry.Level == LogLevel.Warning
            && entry.Message.Contains("Update check failed", StringComparison.Ordinal));

        harness.Client.Handler = null;
        harness.Client.Result = new UpdateReleaseLookup();
        harness.Service.RequestManualCheck();
        Assert.True(await harness.Service.RunPendingCheckAsync());
    }

    [Fact]
    public async Task Future_success_timestamp_does_not_suppress_daily_checks_after_clock_rollback()
    {
        var future = new DateTimeOffset(2027, 6, 1, 10, 0, 0, TimeSpan.Zero);
        var initialState = new UpdateState
        {
            LastCheckedAtUtc = future,
            LastSuccessfulCheckAtUtc = future,
            LatestVersion = "3.1.0",
        };
        using var harness = new UpdateTestHarness(initialState: initialState);
        harness.Client.Result = new UpdateReleaseLookup();

        Assert.Equal(TimeSpan.Zero, harness.Service.GetNextAutomaticDelay());
        Assert.True(await harness.Service.RunPendingCheckAsync());
        Assert.Equal(1, harness.Client.Calls);
        Assert.Equal(UpdateCheckStatus.UpToDate, harness.Service.GetSnapshot().Status);
        Assert.Equal(harness.Time.Now, harness.LoadState().LastSuccessfulCheckAtUtc);
    }

    [Fact]
    public async Task Future_or_max_error_timestamp_does_not_suppress_retry_or_overflow()
    {
        foreach (var future in new[]
                 {
                     new DateTimeOffset(2027, 6, 1, 10, 0, 0, TimeSpan.Zero),
                     DateTimeOffset.MaxValue,
                 })
        {
            var initialState = new UpdateState
            {
                LastCheckedAtUtc = future,
                LastErrorAtUtc = future,
                LastError = "The update check failed.",
            };
            using var harness = new UpdateTestHarness(initialState: initialState);
            harness.Client.Result = new UpdateReleaseLookup();

            Assert.Equal(TimeSpan.Zero, harness.Service.GetNextAutomaticDelay());
            Assert.True(await harness.Service.RunPendingCheckAsync());
            Assert.Equal(1, harness.Client.Calls);
            Assert.Null(harness.Service.GetSnapshot().LastError);
        }
    }

    [Fact]
    public async Task Overlong_error_message_is_truncated_before_snapshot_and_persistence()
    {
        using var harness = new UpdateTestHarness(autoCheck: false);
        var longMessage = new string('x', UpdateState.MaxLastErrorLength + 100);
        harness.Client.Handler = (_, _) => Task.FromException<UpdateReleaseLookup>(
            new UpdateCheckException(longMessage));

        harness.Service.RequestManualCheck();
        Assert.True(await harness.Service.RunPendingCheckAsync());

        var snapshot = harness.Service.GetSnapshot();
        Assert.Equal(UpdateState.MaxLastErrorLength, snapshot.LastError!.Length);
        var saved = harness.LoadState();
        Assert.Equal(UpdateState.MaxLastErrorLength, saved.LastError!.Length);
        Assert.DoesNotContain(harness.Logger.Entries, entry =>
            entry.Level == LogLevel.Error
            && entry.Message.Contains("Failed to save update state", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Set_auto_check_enabled_persists_setting_wakes_worker_and_returns_snapshot()
    {
        using var harness = new UpdateTestHarness(autoCheck: false);
        var waitTask = harness.Service.WaitForWorkAsync(null, CancellationToken.None);

        var enabledSnapshot = harness.Service.SetAutoCheckEnabled(true);

        Assert.True(enabledSnapshot.AutoCheckEnabled);
        Assert.Equal(1, harness.SettingsStore.SaveCalls);
        Assert.True(harness.SettingsStore.Stored.AutoCheckForUpdates);
        Assert.True(await waitTask.WaitAsync(TimeSpan.FromSeconds(2)));

        var disabledSnapshot = harness.Service.SetAutoCheckEnabled(false);

        Assert.False(disabledSnapshot.AutoCheckEnabled);
        Assert.Equal(2, harness.SettingsStore.SaveCalls);
        Assert.False(harness.SettingsStore.Stored.AutoCheckForUpdates);
    }

    [Fact]
    public async Task Next_automatic_delay_covers_disabled_due_success_retry_and_timezone_cases()
    {
        using (var harness = new UpdateTestHarness(autoCheck: false))
        {
            Assert.Null(harness.Service.GetNextAutomaticDelay());
        }

        using (var harness = new UpdateTestHarness())
        {
            Assert.Equal(TimeSpan.Zero, harness.Service.GetNextAutomaticDelay());
        }

        using (var harness = new UpdateTestHarness())
        {
            harness.Client.Result = new UpdateReleaseLookup();
            Assert.True(await harness.Service.RunPendingCheckAsync());
            Assert.Equal(TimeSpan.FromHours(14), harness.Service.GetNextAutomaticDelay());

            harness.Time.Now = new DateTimeOffset(2026, 12, 29, 10, 0, 0, TimeSpan.Zero);
            Assert.Equal(TimeSpan.Zero, harness.Service.GetNextAutomaticDelay());
        }

        using (var harness = new UpdateTestHarness(
            options: new UpdateOptions { RetryDelay = TimeSpan.FromHours(1) }))
        {
            harness.Client.Handler = (_, _) => Task.FromException<UpdateReleaseLookup>(
                new UpdateCheckException("The update check timed out."));
            Assert.True(await harness.Service.RunPendingCheckAsync());
            Assert.Equal(TimeSpan.FromHours(1), harness.Service.GetNextAutomaticDelay());

            harness.Time.Now += TimeSpan.FromMinutes(20);
            Assert.Equal(TimeSpan.FromMinutes(40), harness.Service.GetNextAutomaticDelay());
        }
    }
}
