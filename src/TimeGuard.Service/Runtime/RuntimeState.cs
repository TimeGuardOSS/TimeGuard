using Microsoft.Extensions.Logging;
using TimeGuard.Core;
using TimeGuard.Service.Configuration;
using TimeGuard.Service.Storage;

namespace TimeGuard.Service.Runtime;

/// <summary>
/// Потокобезопасный держатель <see cref="TimeGuardEngine"/> для службы. Синхронизирует
/// настройки через <see cref="ISettingsSubscriber"/> и хранит состояние в памяти.
/// Учёт активного времени помечает состояние изменённым и не пишет файл на каждом тике:
/// вызывающая сторона периодически и при остановке службы сбрасывает его через
/// <see cref="SaveIfDirty"/>. Выдача бонуса по IPC сохраняет состояние сразу.
/// Бизнес-логика учёта остаётся в TimeGuard.Core.
/// </summary>
public sealed class RuntimeState : IRuntimeState, ISettingsSubscriber
{
    private readonly object _sync = new();
    private readonly IStateStore _stateStore;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<RuntimeState> _logger;
    private TimeGuardEngine? _engine;
    private bool _dirty;

    public RuntimeState(
        IStateStore stateStore,
        TimeProvider timeProvider,
        ILogger<RuntimeState> logger)
    {
        ArgumentNullException.ThrowIfNull(stateStore);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        _stateStore = stateStore;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    /// <summary>Инициализирует движок из загруженных настроек и состояния. Вызывается один раз при старте.</summary>
    public void Initialize(TimeGuardSettings settings, TimeGuardState state)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(state);

        var engine = new TimeGuardEngine(settings.Clone(), state.Clone());

        lock (_sync)
        {
            if (_engine is not null)
            {
                throw new InvalidOperationException("Состояние службы уже инициализировано.");
            }

            _engine = engine;
            _dirty = false;
        }
    }

    public int ResetHour
    {
        get
        {
            lock (_sync)
            {
                return EnsureEngine().Settings.ResetHour;
            }
        }
    }

    public TimeGuardSettings GetSettingsSnapshot()
    {
        lock (_sync)
        {
            return EnsureEngine().Settings.Clone();
        }
    }

    public TimeGuardStatus GetStatus()
    {
        lock (_sync)
        {
            var engine = EnsureEngine();
            var before = StateFingerprint.Capture(engine.State);
            var status = engine.GetStatus(Now());
            MarkDirtyIfRefreshed(before, StateFingerprint.Capture(engine.State));
            return status;
        }
    }

    public TimeGuardStatus GrantExtraTime(TimeSpan extra)
    {
        if (extra <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(extra), extra, "Дополнительное время должно быть положительным.");
        }

        lock (_sync)
        {
            var engine = EnsureEngine();
            // Применяем изменение к копии и сохраняем её: при ошибке записи
            // состояние в памяти остаётся прежним.
            var candidate = new TimeGuardEngine(engine.Settings.Clone(), engine.State.Clone());
            var status = candidate.GrantExtraTime(Now(), extra);

            _stateStore.Save(candidate.State);
            _engine = candidate;
            _dirty = false;

            _logger.LogInformation(
                "Выдано дополнительное время: {ExtraMinutes} мин; бонус за день: {BonusMinutes} мин, " +
                "остаток: {RemainingMinutes} мин.",
                extra.TotalMinutes,
                status.Bonus.TotalMinutes,
                status.Remaining.TotalMinutes);

            return status;
        }
    }

    public TimeGuardStatus GrantBonusDay()
    {
        lock (_sync)
        {
            var engine = EnsureEngine();
            var candidate = new TimeGuardEngine(engine.Settings.Clone(), engine.State.Clone());
            var status = candidate.GrantBonusDay(Now());

            _stateStore.Save(candidate.State);
            _engine = candidate;
            _dirty = false;

            _logger.LogInformation(
                "Выдан безлимит на сегодня: логический день {LogicalDay}, действует до {ExpiresLocal:yyyy-MM-dd HH:mm}.",
                status.LogicalDay,
                status.ControlOverrideExpiresLocal);
            return status;
        }
    }

    public TimeGuardStatus GrantControlPause(TimeSpan duration)
    {
        ControlOverrideRules.ValidatePauseDuration(duration);

        lock (_sync)
        {
            var engine = EnsureEngine();
            var candidate = new TimeGuardEngine(engine.Settings.Clone(), engine.State.Clone());
            var status = candidate.GrantControlPause(Now(), duration);

            _stateStore.Save(candidate.State);
            _engine = candidate;
            _dirty = false;

            _logger.LogInformation(
                "Контроль приостановлен на {PauseMinutes} мин: действует до {ExpiresLocal:yyyy-MM-dd HH:mm}.",
                Math.Round(duration.TotalMinutes, 2),
                status.ControlOverrideExpiresLocal);
            return status;
        }
    }

    public TimeGuardStatus CancelControlOverride()
    {
        lock (_sync)
        {
            var engine = EnsureEngine();
            var candidate = new TimeGuardEngine(engine.Settings.Clone(), engine.State.Clone());
            var status = candidate.CancelControlOverride(Now());

            _stateStore.Save(candidate.State);
            _engine = candidate;
            _dirty = false;

            _logger.LogInformation("Временное послабление контроля снято досрочно.");
            return status;
        }
    }

    public TimeGuardStatus RecordPausedTime(DateTime localNow, TimeSpan elapsed)
    {
        if (elapsed < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(elapsed), elapsed, "Интервал не может быть отрицательным.");
        }

        lock (_sync)
        {
            var engine = EnsureEngine();
            var before = StateFingerprint.Capture(engine.State);
            var status = engine.RecordPausedTime(localNow, elapsed);
            if (before != StateFingerprint.Capture(engine.State))
            {
                _dirty = true;
            }

            return status;
        }
    }

    public UsageStatistics GetUsageStatistics(int days = UsageStatistics.DefaultDays)
    {
        lock (_sync)
        {
            var engine = EnsureEngine();
            var before = StateFingerprint.Capture(engine.State);
            var statistics = engine.GetUsageStatistics(Now(), days);
            MarkDirtyIfRefreshed(before, StateFingerprint.Capture(engine.State));
            return statistics;
        }
    }

    /// <summary>
    /// Учитывает активное время приложения на текущем логическом дне в памяти и помечает
    /// состояние изменённым только при фактическом изменении. Вход и настройки
    /// проверяются до мутации состояния. Файл state.json не пишется на каждом тике:
    /// изменения сохраняет <see cref="SaveIfDirty"/> по расписанию и при остановке службы.
    /// </summary>
    public TimeGuardStatus RecordActiveTime(
        DateTime localNow,
        string appPath,
        string? sha256,
        TimeSpan elapsed)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(appPath);
        if (elapsed <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(elapsed), elapsed, "Учитываемый интервал должен быть положительным.");
        }

        lock (_sync)
        {
            var engine = EnsureEngine();
            var before = StateFingerprint.Capture(engine.State);
            var status = engine.RecordActiveTimeWithStatus(localNow, elapsed, appPath, sha256);
            if (before != StateFingerprint.Capture(engine.State))
            {
                _dirty = true;
            }

            return status;
        }
    }

    /// <summary>
    /// Сохраняет накопленные изменения состояния в state.json, если с последней записи
    /// они есть. Возвращает <c>true</c>, если файл был записан. При ошибке записи
    /// изменения остаются в памяти и помеченными несохранёнными для повторной попытки.
    /// </summary>
    public bool SaveIfDirty()
    {
        lock (_sync)
        {
            var engine = EnsureEngine();
            if (!_dirty)
            {
                return false;
            }

            _stateStore.Save(engine.State);
            _dirty = false;
            return true;
        }
    }

    public void OnSettingsChanged(TimeGuardSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        lock (_sync)
        {
            _engine?.UpdateSettings(settings.Clone());
        }
    }

    private TimeGuardEngine EnsureEngine()
    {
        return _engine ?? throw new InvalidOperationException("Состояние службы ещё не инициализировано.");
    }

    private void MarkDirtyIfRefreshed(StateFingerprint before, StateFingerprint after)
    {
        // Первичная инициализация пустого дня без расхода не требует немедленной
        // записи state.json: файл появится при первом расходе, бонусе или смене дня.
        if (before != after && !string.IsNullOrEmpty(before.LogicalDay))
        {
            _dirty = true;
        }
    }

    private DateTime Now() => _timeProvider.GetLocalNow().DateTime;

    /// <summary>
    /// Поля состояния, которые могут измениться при обновлении логического дня
    /// в запросах статуса и статистики: смена дня или откат часов должны быть
    /// сохранены на диск, даже если активного учёта в этот момент не было.
    /// </summary>
    private readonly record struct StateFingerprint(
        string LogicalDay,
        long SpentMs,
        long BonusMs,
        bool ClockRollbackDetected,
        int HistoryCount,
        int SpentByAppCount,
        ControlOverrideKind ControlOverride,
        DateTime? ControlOverrideExpiresLocal,
        bool BonusDayGranted,
        long PausedMs)
    {
        public static StateFingerprint Capture(TimeGuardState state) => new(
            state.LogicalDay,
            state.SpentMs,
            state.BonusMs,
            state.ClockRollbackDetected,
            state.History.Count,
            state.SpentByAppMs.Count,
            state.ControlOverride,
            state.ControlOverrideExpiresLocal,
            state.BonusDayGranted,
            state.PausedMs);
    }
}
