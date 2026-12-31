using Microsoft.Extensions.Logging;
using TimeGuard.Core;
using TimeGuard.Ipc.Contracts;
using TimeGuard.Service.Configuration;

namespace TimeGuard.Service.Updates;

/// <summary>
/// Coordinates daily and manual update checks, keeps the latest snapshot in memory,
/// persists results in update-state.json and wakes the background worker. Only one
/// check runs at a time; all state access is synchronized.
/// </summary>
public sealed class UpdateCheckService : IUpdateCheckService
{
    private readonly IUpdateReleaseClient _releaseClient;
    private readonly ISettingsService _settingsService;
    private readonly IUpdateStateStore _stateStore;
    private readonly UpdateOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<UpdateCheckService> _logger;
    private readonly SemanticVersion _currentVersion;
    private readonly object _sync = new();
    private readonly SemaphoreSlim _workSignal = new(0, 1);
    private UpdateState? _state;
    private bool _isChecking;
    private bool _manualRequested;

    public UpdateCheckService(
        IUpdateReleaseClient releaseClient,
        ISettingsService settingsService,
        IUpdateStateStore stateStore,
        UpdateOptions options,
        TimeProvider timeProvider,
        ILogger<UpdateCheckService> logger)
        : this(
            releaseClient,
            settingsService,
            stateStore,
            options,
            timeProvider,
            logger,
            ServiceVersion.Current)
    {
    }

    internal UpdateCheckService(
        IUpdateReleaseClient releaseClient,
        ISettingsService settingsService,
        IUpdateStateStore stateStore,
        UpdateOptions options,
        TimeProvider timeProvider,
        ILogger<UpdateCheckService> logger,
        SemanticVersion currentVersion)
    {
        _releaseClient = releaseClient ?? throw new ArgumentNullException(nameof(releaseClient));
        _settingsService = settingsService ?? throw new ArgumentNullException(nameof(settingsService));
        _stateStore = stateStore ?? throw new ArgumentNullException(nameof(stateStore));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _currentVersion = currentVersion ?? throw new ArgumentNullException(nameof(currentVersion));
        _options.Validate();
    }

    public void Initialize(UpdateState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var copy = state.Clone();
        copy.Validate();
        NormalizeInstallerState(copy);

        lock (_sync)
        {
            if (_state is not null)
            {
                throw new InvalidOperationException("The update check service is already initialized.");
            }

            _state = copy;
        }
    }

    public IpcUpdateStatusSnapshot GetSnapshot()
    {
        lock (_sync)
        {
            var state = CurrentStateLocked;
            var autoCheckEnabled = _settingsService.GetSnapshot().AutoCheckForUpdates;
            var status = DetermineStatusLocked(state, _isChecking || _manualRequested);
            var upToDate = status == UpdateCheckStatus.UpToDate;
            return new IpcUpdateStatusSnapshot
            {
                CurrentVersion = _currentVersion.ToString(),
                LatestVersion = state.LatestVersion,
                Status = status,
                AutoCheckEnabled = autoCheckEnabled,
                LastCheckedAtUtc = state.LastCheckedAtUtc,
                LastError = state.LastError,
                InstallerUrl = upToDate ? null : state.InstallerUrl,
                InstallerSizeBytes = upToDate ? null : state.InstallerSizeBytes,
                InstallerSha256 = upToDate ? null : state.InstallerSha256,
                ReleasePageUrl = upToDate ? null : state.ReleasePageUrl,
            };
        }
    }

    public void RequestManualCheck()
    {
        lock (_sync)
        {
            _ = CurrentStateLocked;
            if (!_isChecking)
            {
                _manualRequested = true;
            }
        }

        SignalWorker();
    }

    public IpcUpdateStatusSnapshot SetAutoCheckEnabled(bool enabled)
    {
        _settingsService.Update(settings => settings.AutoCheckForUpdates = enabled);
        if (enabled)
        {
            SignalWorker();
        }

        return GetSnapshot();
    }

    /// <summary>
    /// Runs a pending manual check or an automatic check when due. Returns true when a
    /// check was attempted, false when no check should run now.
    /// </summary>
    public async Task<bool> RunPendingCheckAsync(CancellationToken cancellationToken = default)
    {
        bool manual;
        lock (_sync)
        {
            var state = CurrentStateLocked;
            if (_isChecking)
            {
                return false;
            }

            manual = _manualRequested;
            if (!manual && !IsAutomaticCheckDueLocked(state, _timeProvider.GetUtcNow()))
            {
                return false;
            }

            _manualRequested = false;
            _isChecking = true;
        }

        try
        {
            UpdateReleaseLookup lookup;
            try
            {
                lookup = await _releaseClient
                    .GetLatestAsync(_currentVersion, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                var message = TruncateError(
                    ex is UpdateCheckException
                        ? ex.Message
                        : "The update check failed.");
                var now = _timeProvider.GetUtcNow();
                UpdateState saved;
                lock (_sync)
                {
                    var state = CurrentStateLocked;
                    state.LastCheckedAtUtc = now;
                    state.LastError = message;
                    state.LastErrorAtUtc = now;
                    saved = state.Clone();
                }

                _logger.LogWarning(ex, "Update check failed: {Reason}", message);
                PersistState(saved);
                return true;
            }

            var completedAt = _timeProvider.GetUtcNow();
            UpdateState snapshot;
            lock (_sync)
            {
                var state = CurrentStateLocked;
                state.LastCheckedAtUtc = completedAt;
                state.LastSuccessfulCheckAtUtc = completedAt;
                state.LastError = null;
                state.LastErrorAtUtc = null;

                if (lookup.Selected is not null)
                {
                    var selected = lookup.Selected;
                    var checksum = NormalizeChecksum(lookup.InstallerSha256);
                    var autoInstallable = selected.Installer is not null && checksum is not null;
                    state.LatestVersion = selected.Version.ToString();
                    state.InstallerUrl = autoInstallable ? selected.Installer!.DownloadUrl : null;
                    state.InstallerSizeBytes = autoInstallable ? selected.Installer!.SizeBytes : null;
                    state.InstallerSha256 = autoInstallable ? checksum : null;
                    state.ReleasePageUrl = selected.Release.PageUrl;
                }
                else
                {
                    state.LatestVersion = _currentVersion.ToString();
                    state.InstallerUrl = null;
                    state.InstallerSizeBytes = null;
                    state.InstallerSha256 = null;
                    state.ReleasePageUrl = null;
                }

                snapshot = state.Clone();
            }

            PersistState(snapshot);
            _logger.LogInformation(
                "Update check completed: latest version {LatestVersion}.",
                snapshot.LatestVersion);
            return true;
        }
        finally
        {
            lock (_sync)
            {
                _isChecking = false;
            }
        }
    }

    /// <summary>
    /// Returns the delay until the next automatic check, null when automatic checks are
    /// disabled, zero when a check is due, the retry delay after a failed check and the
    /// time until the next local midnight after a successful check today.
    /// </summary>
    public TimeSpan? GetNextAutomaticDelay()
    {
        lock (_sync)
        {
            var state = CurrentStateLocked;
            if (!_settingsService.GetSnapshot().AutoCheckForUpdates)
            {
                return null;
            }

            var nowUtc = _timeProvider.GetUtcNow();
            if (TryGetFailureRetryDelayLocked(state, nowUtc, out var retryDelay))
            {
                return retryDelay;
            }

            if (IsDailyCheckDueLocked(state, nowUtc))
            {
                return TimeSpan.Zero;
            }

            return GetDelayToNextLocalMidnight(nowUtc);
        }
    }

    /// <summary>
    /// Waits until a manual check is requested, the worker is signalled, the delay
    /// elapses or cancellation is requested. Returns true when work was signalled or a
    /// manual check is already pending.
    /// </summary>
    public async Task<bool> WaitForWorkAsync(TimeSpan? delay, CancellationToken cancellationToken)
    {
        lock (_sync)
        {
            _ = CurrentStateLocked;
            if (_manualRequested)
            {
                DrainWorkSignalLocked();
                return true;
            }
        }

        if (delay is { } wait && wait <= TimeSpan.Zero)
        {
            return true;
        }

        var timeout = delay ?? Timeout.InfiniteTimeSpan;
        return await _workSignal.WaitAsync(timeout, cancellationToken).ConfigureAwait(false);
    }

    private UpdateState CurrentStateLocked =>
        _state ?? throw new InvalidOperationException(
            "The update check service is not initialized.");

    private UpdateCheckStatus DetermineStatusLocked(UpdateState state, bool isChecking)
    {
        if (isChecking)
        {
            return UpdateCheckStatus.Checking;
        }

        var hasError = state.LastError is not null;
        if (hasError
            && (state.LastSuccessfulCheckAtUtc is null
                || state.LastErrorAtUtc is null
                || state.LastErrorAtUtc >= state.LastSuccessfulCheckAtUtc))
        {
            return UpdateCheckStatus.Error;
        }

        if (state.LastSuccessfulCheckAtUtc is null)
        {
            return UpdateCheckStatus.Idle;
        }

        if (SemanticVersion.TryParse(state.LatestVersion, out var latest)
            && latest.CompareTo(_currentVersion) > 0)
        {
            return UpdateCheckStatus.Available;
        }

        return UpdateCheckStatus.UpToDate;
    }

    private bool IsAutomaticCheckDueLocked(UpdateState state, DateTimeOffset nowUtc)
    {
        if (!_settingsService.GetSnapshot().AutoCheckForUpdates)
        {
            return false;
        }

        if (TryGetFailureRetryDelayLocked(state, nowUtc, out _))
        {
            return false;
        }

        return IsDailyCheckDueLocked(state, nowUtc);
    }

    private bool TryGetFailureRetryDelayLocked(
        UpdateState state,
        DateTimeOffset nowUtc,
        out TimeSpan delay)
    {
        delay = TimeSpan.Zero;
        if (state.LastErrorAtUtc is not { } errorAt)
        {
            return false;
        }

        // A timestamp in the future usually means the clock moved backwards after the
        // state was saved. Do not let it suppress the retry until the clock catches up.
        if (errorAt > nowUtc)
        {
            return false;
        }

        if (state.LastSuccessfulCheckAtUtc is { } successAt && errorAt < successAt)
        {
            return false;
        }

        if (errorAt > DateTimeOffset.MaxValue - _options.RetryDelay)
        {
            return false;
        }

        var nextRetry = errorAt + _options.RetryDelay;
        if (nextRetry <= nowUtc)
        {
            return false;
        }

        delay = nextRetry - nowUtc;
        return true;
    }

    private bool IsDailyCheckDueLocked(UpdateState state, DateTimeOffset nowUtc)
    {
        // Ignore future timestamps left by a previous clock correction; the next check
        // will overwrite them with the current time and restore the daily schedule.
        if (state.LastSuccessfulCheckAtUtc is not { } successAt || successAt > nowUtc)
        {
            return true;
        }

        var timeZone = _timeProvider.LocalTimeZone;
        var lastLocal = TimeZoneInfo.ConvertTime(successAt, timeZone);
        var nowLocal = TimeZoneInfo.ConvertTime(nowUtc, timeZone);
        return DateOnly.FromDateTime(lastLocal.DateTime) < DateOnly.FromDateTime(nowLocal.DateTime);
    }

    private TimeSpan GetDelayToNextLocalMidnight(DateTimeOffset nowUtc)
    {
        var timeZone = _timeProvider.LocalTimeZone;
        var nowLocal = TimeZoneInfo.ConvertTime(nowUtc, timeZone);
        var nextMidnightLocal = DateTime.SpecifyKind(
            nowLocal.Date.AddDays(1),
            DateTimeKind.Unspecified);
        var offset = timeZone.GetUtcOffset(nextMidnightLocal);
        var nextMidnightUtc = new DateTimeOffset(nextMidnightLocal, offset).ToUniversalTime();
        var delay = nextMidnightUtc - nowUtc;
        return delay > TimeSpan.Zero ? delay : TimeSpan.Zero;
    }

    private void PersistState(UpdateState state)
    {
        try
        {
            _stateStore.Save(state);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to save update state: {Reason}", ex.Message);
        }
    }

    private static void NormalizeInstallerState(UpdateState state)
    {
        if (state.InstallerUrl is not null
            && Sha256Hash.TryNormalize(state.InstallerSha256, out var normalized))
        {
            state.InstallerSha256 = normalized;
            return;
        }

        state.InstallerUrl = null;
        state.InstallerSizeBytes = null;
        state.InstallerSha256 = null;
    }

    private static string? NormalizeChecksum(string? value)
    {
        if (value is null)
        {
            return null;
        }

        return Sha256Hash.TryNormalize(value, out var normalized) ? normalized : null;
    }

    private static string TruncateError(string? message)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return "The update check failed.";
        }

        return message.Length <= UpdateState.MaxLastErrorLength
            ? message
            : message[..UpdateState.MaxLastErrorLength];
    }

    private void DrainWorkSignalLocked()
    {
        while (_workSignal.Wait(0))
        {
        }
    }

    private void SignalWorker()
    {
        try
        {
            _workSignal.Release();
        }
        catch (SemaphoreFullException)
        {
            // A signal is already pending: one wake-up is enough.
        }
    }
}
