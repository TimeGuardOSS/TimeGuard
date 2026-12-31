using Microsoft.Extensions.Logging;
using TimeGuard.Core;
using TimeGuard.Service.Agents;
using TimeGuard.Service.Configuration;
using TimeGuard.Service.Enforcement;
using TimeGuard.Service.Monitoring;
using TimeGuard.Service.Runtime;

namespace TimeGuard.Service.Scheduling;

/// <summary>
/// Один шаг периодического учёта: получает рассчитанный интервал тика, собирает
/// снимок мониторинга, выбирает учитываемое приложение через
/// <see cref="UsageTickPlanner"/>, списывает активное время в <see cref="RuntimeState"/>,
/// передаёт снимок в <see cref="EnforcementCoordinator"/> и поручает периодическое
/// сохранение состояния <see cref="PeriodicStateSaver"/>. Не блокирует поток
/// ожиданием принудительного закрытия.
/// </summary>
public sealed class UsageTickProcessor
{
    private readonly MonitoringSnapshotCollector _snapshotCollector;
    private readonly ISettingsService _settingsService;
    private readonly RuntimeState _runtimeState;
    private readonly EnforcementCoordinator _enforcementCoordinator;
    private readonly AgentTelemetryOptions _agentTelemetryOptions;
    private readonly TickTimingTracker _timingTracker;
    private readonly PeriodicStateSaver _stateSaver;
    private readonly TrackingEventLogger _trackingEventLogger;
    private readonly IObservedApplicationStore? _observedApplications;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<UsageTickProcessor> _logger;
    private readonly string[] _protectedApplicationPaths;
    private readonly object _settingsCacheSync = new();
    private TimeGuardSettings? _cachedSettings;
    private AppRuleMatcher? _cachedMatcher;
    private long _cachedSettingsRevision = -1;

    public UsageTickProcessor(
        MonitoringSnapshotCollector snapshotCollector,
        ISettingsService settingsService,
        RuntimeState runtimeState,
        EnforcementCoordinator enforcementCoordinator,
        AgentTelemetryOptions agentTelemetryOptions,
        SchedulingOptions schedulingOptions,
        TimeProvider timeProvider,
        ILogger<UsageTickProcessor> logger,
        IObservedApplicationStore? observedApplications = null,
        AgentOptions? agentOptions = null)
    {
        _snapshotCollector = snapshotCollector ?? throw new ArgumentNullException(nameof(snapshotCollector));
        _settingsService = settingsService ?? throw new ArgumentNullException(nameof(settingsService));
        _runtimeState = runtimeState ?? throw new ArgumentNullException(nameof(runtimeState));
        _enforcementCoordinator = enforcementCoordinator
                                  ?? throw new ArgumentNullException(nameof(enforcementCoordinator));
        _agentTelemetryOptions = agentTelemetryOptions
                                 ?? throw new ArgumentNullException(nameof(agentTelemetryOptions));
        ArgumentNullException.ThrowIfNull(schedulingOptions);
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _observedApplications = observedApplications;
        _protectedApplicationPaths = [];

        _agentTelemetryOptions.Validate();
        schedulingOptions.Validate();
        if (agentOptions is not null)
        {
            agentOptions.Validate();
            _protectedApplicationPaths = [agentOptions.ExecutablePath];
        }

        _timingTracker = new TickTimingTracker(schedulingOptions, _timeProvider);
        _stateSaver = new PeriodicStateSaver(_runtimeState, schedulingOptions, _logger);
        _trackingEventLogger = new TrackingEventLogger(_logger, _agentTelemetryOptions);
    }

    /// <summary>Выполняет один тик мониторинга, учёта времени и принуждения.</summary>
    public void Tick()
    {
        var timing = _timingTracker.ObserveNextTick();
        var nowUtc = timing.NowUtc;
        var elapsed = timing.Elapsed;

        var snapshot = _snapshotCollector.Collect();
        var (settings, matcher) = GetSettingsAndMatcher();
        var resolver = matcher.CreateResolver(snapshot.Processes);
        _observedApplications?.Observe(snapshot, settings.SystemRoot, nowUtc, resolver);
        var plan = UsageTickPlanner.Plan(
            snapshot,
            resolver,
            nowUtc,
            _agentTelemetryOptions.ReportTimeout);

        var localNow = _timeProvider.GetLocalNow().DateTime;
        if (_runtimeState.GetStatus().IsControlPaused)
        {
            // Пауза контроля: не списываем время и не применяем ограничения,
            // но фиксируем длительность паузы в истории дня.
            var pausedStatus = _runtimeState.RecordPausedTime(localNow, elapsed);
            _trackingEventLogger.Observe(snapshot, plan, pausedStatus, nowUtc);
            try
            {
                _enforcementCoordinator.ClearPending();
            }
            finally
            {
                _stateSaver.SaveIfDue(nowUtc);
            }

            _logger.LogDebug(
                "Тик учёта на паузе контроля: действие {Action} пропущено, интервал {ElapsedMs} мс, " +
                "пауза за день {Paused}.",
                plan.Action,
                elapsed.TotalMilliseconds,
                pausedStatus.Paused);
            return;
        }

        TimeGuardStatus status;
        if (plan.Action == UsageTickAction.Consume
            && elapsed > TimeSpan.Zero
            && !string.IsNullOrWhiteSpace(plan.AppPath))
        {
            try
            {
                status = _runtimeState.RecordActiveTime(
                    localNow,
                    plan.AppPath!,
                    plan.AppSha256,
                    elapsed);
            }
            catch (Exception ex)
            {
                _logger.LogError(
                    ex,
                    "Не удалось учесть активное время приложения {AppPath} ({ElapsedMs} мс).",
                    plan.AppPath,
                    elapsed.TotalMilliseconds);
                status = _runtimeState.GetStatus();
            }
        }
        else
        {
            status = _runtimeState.GetStatus();
        }

        _trackingEventLogger.Observe(snapshot, plan, status, nowUtc);

        try
        {
            _enforcementCoordinator.Apply(snapshot, resolver, status.IsExhausted);
        }
        finally
        {
            _stateSaver.SaveIfDue(nowUtc);
        }

        _logger.LogDebug(
            "Тик учёта: действие {Action}, приложение {AppPath}, причина паузы {PauseReason}, " +
            "интервал {ElapsedMs} мс, израсходовано {Spent}, осталось {Remaining}, лимит исчерпан {Exhausted}.",
            plan.Action,
            plan.AppPath,
            plan.PauseReason,
            elapsed.TotalMilliseconds,
            status.Spent,
            status.Remaining,
            status.IsExhausted);
    }

    private (TimeGuardSettings Settings, AppRuleMatcher Matcher) GetSettingsAndMatcher()
    {
        lock (_settingsCacheSync)
        {
            while (true)
            {
                var revision = _settingsService.Revision;
                if (_cachedSettings is not null
                    && _cachedMatcher is not null
                    && _cachedSettingsRevision == revision)
                {
                    return (_cachedSettings, _cachedMatcher);
                }

                var settings = _settingsService.GetSnapshot();
                if (_settingsService.Revision != revision)
                {
                    // Настройки изменились между чтением ревизии и снимка: перечитываем,
                    // чтобы не связать новую ревизию со старым снимком.
                    continue;
                }

                var matcher = new AppRuleMatcher(
                    settings.AppRules,
                    settings.SystemRoot,
                    _protectedApplicationPaths);
                _cachedSettings = settings;
                _cachedMatcher = matcher;
                _cachedSettingsRevision = revision;
                return (settings, matcher);
            }
        }
    }
}
