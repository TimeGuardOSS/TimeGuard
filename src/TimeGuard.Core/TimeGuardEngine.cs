namespace TimeGuard.Core;

/// <summary>
/// Фасад учёта времени без вызовов Windows API. Координирует применение настроек,
/// проверку правил, смену логического дня и списание времени через <see cref="UsageLedger"/>.
/// </summary>
public sealed class TimeGuardEngine
{
    private TimeGuardSettings _settings;
    private readonly TimeGuardState _state;
    private AppRuleMatcher _matcher;

    public TimeGuardEngine(TimeGuardSettings settings, TimeGuardState? state = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        settings.Validate();

        _settings = settings;
        _matcher = new AppRuleMatcher(settings.AppRules, settings.SystemRoot);

        if (state is null)
        {
            _state = new TimeGuardState();
        }
        else
        {
            state.SpentByAppMs ??= new Dictionary<string, long>(StringComparer.Ordinal);
            state.Validate();
            _state = state;
        }
    }

    public TimeGuardSettings Settings => _settings;

    /// <summary>Текущее состояние для сохранения через <see cref="TimeGuardJson.SerializeState"/>.</summary>
    public TimeGuardState State => _state;

    /// <summary>Статус приложения по текущим правилам (запрет &gt; безлимит &gt; обычное).</summary>
    public AppStatus Classify(string? appPath, string? sha256 = null) => _matcher.Classify(appPath, sha256);

    /// <summary>
    /// Заменяет настройки, сохраняя накопленный расход и логический день.
    /// Новый лимит применяется сразу, в том числе задним числом к уже потраченному времени.
    /// </summary>
    public void UpdateSettings(TimeGuardSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        settings.Validate();

        var matcher = new AppRuleMatcher(settings.AppRules, settings.SystemRoot);
        _settings = settings;
        _matcher = matcher;
    }

    /// <summary>
    /// Текущий статус. Вызов также обновляет логический день (сброс в час сброса)
    /// и фиксирует факт перевода часов назад.
    /// </summary>
    public TimeGuardStatus GetStatus(DateTime localNow)
    {
        var action = RefreshDay(localNow);
        var day = LogicalDay.ParseKey(_state.LogicalDay);
        var limitMs = GetEffectiveLimitMs(day);

        return BuildStatus(day, limitMs, action == DayCycleAction.DayChanged);
    }

    /// <summary>
    /// Выдаёт безлимит на текущий логический день: дневной лимит перестаёт ограничивать
    /// до часа сброса, запрещённые приложения по-прежнему запрещены. Заменяет активную паузу.
    /// </summary>
    public TimeGuardStatus GrantBonusDay(DateTime localNow)
    {
        RefreshDay(localNow);
        ControlOverrideRules.GrantBonusDay(_state, localNow, _settings.ResetHour);
        var day = LogicalDay.ParseKey(_state.LogicalDay);
        return BuildStatus(day, GetEffectiveLimitMs(day), dayChanged: false);
    }

    /// <summary>
    /// Приостанавливает контроль на указанное время: время не расходуется, ограничения
    /// и запреты приложений не применяются. Заменяет активный безлимит на сегодня.
    /// </summary>
    public TimeGuardStatus GrantControlPause(DateTime localNow, TimeSpan duration)
    {
        RefreshDay(localNow);
        ControlOverrideRules.GrantPause(_state, localNow, duration);
        var day = LogicalDay.ParseKey(_state.LogicalDay);
        return BuildStatus(day, GetEffectiveLimitMs(day), dayChanged: false);
    }

    /// <summary>Досрочно снимает активное временное послабление.</summary>
    public TimeGuardStatus CancelControlOverride(DateTime localNow)
    {
        RefreshDay(localNow);
        ControlOverrideRules.Cancel(_state);
        var day = LogicalDay.ParseKey(_state.LogicalDay);
        return BuildStatus(day, GetEffectiveLimitMs(day), dayChanged: false);
    }

    /// <summary>
    /// Учитывает время, прошедшее во время активной паузы контроля, в счётчике паузы
    /// текущего дня. Вне паузы и после истечения срока ничего не меняет.
    /// </summary>
    public TimeGuardStatus RecordPausedTime(DateTime localNow, TimeSpan elapsed)
    {
        if (elapsed < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(elapsed), elapsed, "Интервал не может быть отрицательным.");
        }

        RefreshDay(localNow);
        var day = LogicalDay.ParseKey(_state.LogicalDay);
        if (_state.ControlOverride == ControlOverrideKind.Pause && elapsed > TimeSpan.Zero)
        {
            var elapsedMs = UsageLedger.ToMilliseconds(elapsed);
            if (elapsedMs > 0)
            {
                _state.PausedMs = _state.PausedMs > long.MaxValue - elapsedMs
                    ? long.MaxValue
                    : _state.PausedMs + elapsedMs;
            }
        }

        return BuildStatus(day, GetEffectiveLimitMs(day), dayChanged: false);
    }

    /// <summary>
    /// Начисляет дополнительное время на текущий логический день (например, 15 минут)
    /// и возвращает обновлённый статус. Бонус прибавляется к лимиту дня и сбрасывается
    /// при смене логического дня.
    /// </summary>
    public TimeGuardStatus GrantExtraTime(DateTime localNow, TimeSpan extra)
    {
        if (extra <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(extra), extra, "Дополнительное время должно быть положительным.");
        }

        var extraMs = UsageLedger.ToMilliseconds(extra);
        if (extraMs <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(extra), extra, "Дополнительное время должно быть не меньше миллисекунды.");
        }

        RefreshDay(localNow);
        UsageLedger.GrantBonus(_state, extraMs);
        return GetStatus(localNow);
    }

    /// <summary>
    /// Статистика за указанное число логических дней, заканчивающееся текущим днём
    /// (по умолчанию последние 7 дней включая сегодня). Текущий день берётся из
    /// актуального состояния, предыдущие — из истории завершённых дней. Вызов также
    /// обновляет логический день и при смене дня переносит старый день в историю.
    /// </summary>
    public UsageStatistics GetUsageStatistics(DateTime localNow, int days = UsageStatistics.DefaultDays)
    {
        if (days is < 1 or > UsageStatistics.MaxDays)
        {
            throw new ArgumentOutOfRangeException(
                nameof(days), days, $"Число дней статистики должно быть от 1 до {UsageStatistics.MaxDays}.");
        }

        RefreshDay(localNow);

        var today = LogicalDay.ParseKey(_state.LogicalDay);
        var historyByDay = new Dictionary<DateOnly, UsageHistoryEntry>();
        foreach (var entry in _state.History)
        {
            historyByDay[LogicalDay.ParseKey(entry.LogicalDay)] = entry;
        }

        var todayLimitMs = GetEffectiveLimitMs(today);
        var todayByApp = UsageLedger.SnapshotByApp(_state);

        var summaries = new List<UsageDaySummary>(days);
        for (var offset = days - 1; offset >= 0; offset--)
        {
            var day = today.AddDays(-offset);
            long limitMs;
            long spentMs;
            IReadOnlyDictionary<string, long> spentByAppMs;
            bool hasData;
            bool bonusDay;
            long pausedMs;

            if (day == today)
            {
                limitMs = todayLimitMs;
                spentMs = _state.SpentMs;
                spentByAppMs = todayByApp;
                hasData = true;
                bonusDay = _state.BonusDayGranted;
                pausedMs = _state.PausedMs;
            }
            else if (historyByDay.TryGetValue(day, out var entry))
            {
                limitMs = entry.LimitMs;
                spentMs = entry.SpentMs;
                spentByAppMs = new Dictionary<string, long>(entry.SpentByAppMs, StringComparer.Ordinal);
                hasData = true;
                bonusDay = entry.BonusDay;
                pausedMs = entry.PausedMs;
            }
            else
            {
                limitMs = UsageLedger.GetLimitMs(_settings, day);
                spentMs = 0;
                spentByAppMs = new Dictionary<string, long>(StringComparer.Ordinal);
                hasData = false;
                bonusDay = false;
                pausedMs = 0;
            }

            var remainingMs = UsageLedger.GetRemainingMs(limitMs, spentMs);
            summaries.Add(new UsageDaySummary(
                LogicalDay: day,
                LimitMs: limitMs,
                SpentMs: spentMs,
                RemainingMs: remainingMs,
                IsExhausted: !(day == today && _state.ControlOverride == ControlOverrideKind.Pause)
                    && remainingMs <= 0,
                IsToday: day == today,
                SpentByAppMs: spentByAppMs,
                HasData: hasData,
                BonusDay: bonusDay,
                PausedMs: pausedMs));
        }

        return new UsageStatistics(summaries);
    }

    /// <summary>
    /// Учитывает <paramref name="elapsed"/> активности приложения в момент <paramref name="localNow"/>.
    /// Расходуют лимит только обычные приложения и только пока остаток положителен:
    /// списание ограничивается остатком, остаток не уходит в минус. Безлимитные и запрещённые
    /// приложения расход не увеличивают, но вызов всё равно обновляет день и защиту часов.
    /// </summary>
    public UsageResult RecordActiveTime(
        DateTime localNow,
        TimeSpan elapsed,
        string appPath,
        string? sha256 = null)
    {
        var outcome = ApplyRecordedActiveTime(localNow, elapsed, appPath, sha256);
        var remainingMs = UsageLedger.GetRemainingMs(outcome.LimitMs, _state.SpentMs);
        return new UsageResult(
            AppStatus: outcome.AppStatus,
            Consumed: TimeSpan.FromMilliseconds(outcome.ConsumedMs),
            Remaining: TimeSpan.FromMilliseconds(remainingMs),
            IsExhausted: remainingMs <= 0,
            DayChanged: outcome.DayChanged,
            ClockRollbackDetected: _state.ClockRollbackDetected,
            LogicalDay: outcome.LogicalDay);
    }

    /// <summary>
    /// Учитывает активное время и сразу возвращает полный статус после изменения,
    /// не выполняя повторное обновление логического дня. Вход проверяется до мутации
    /// состояния, чтобы ошибка не оставляла частично применённых изменений.
    /// </summary>
    public TimeGuardStatus RecordActiveTimeWithStatus(
        DateTime localNow,
        TimeSpan elapsed,
        string appPath,
        string? sha256 = null)
    {
        var outcome = ApplyRecordedActiveTime(localNow, elapsed, appPath, sha256);
        return BuildStatus(outcome.LogicalDay, outcome.LimitMs, outcome.DayChanged);
    }

    private RecordOutcome ApplyRecordedActiveTime(
        DateTime localNow,
        TimeSpan elapsed,
        string appPath,
        string? sha256)
    {
        if (elapsed < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(elapsed), elapsed, "Интервал не может быть отрицательным.");
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(appPath);

        // Сначала проверяем и нормализуем входные данные, чтобы ошибка не меняла состояние дня.
        var appStatus = _matcher.Classify(appPath, sha256);
        var normalizedPath = PathNormalizer.Normalize(appPath, _settings.SystemRoot);
        var action = RefreshDay(localNow);
        var day = LogicalDay.ParseKey(_state.LogicalDay);
        var limitMs = GetEffectiveLimitMs(day);

        long consumedMs = 0;
        if (appStatus == AppStatus.Normal && _state.ControlOverride != ControlOverrideKind.Pause)
        {
            consumedMs = UsageLedger.Consume(
                _state, limitMs, normalizedPath, UsageLedger.ToMilliseconds(elapsed));
        }

        return new RecordOutcome(
            AppStatus: appStatus,
            ConsumedMs: consumedMs,
            LogicalDay: day,
            LimitMs: limitMs,
            DayChanged: action == DayCycleAction.DayChanged);
    }

    private TimeGuardStatus BuildStatus(DateOnly logicalDay, long limitMs, bool dayChanged)
    {
        var remainingMs = UsageLedger.GetRemainingMs(limitMs, _state.SpentMs);
        var isPaused = _state.ControlOverride == ControlOverrideKind.Pause;
        return new TimeGuardStatus(
            LogicalDay: logicalDay,
            Limit: TimeSpan.FromMilliseconds(limitMs),
            Spent: TimeSpan.FromMilliseconds(_state.SpentMs),
            Remaining: TimeSpan.FromMilliseconds(remainingMs),
            IsExhausted: !isPaused && remainingMs <= 0,
            ClockRollbackDetected: _state.ClockRollbackDetected,
            SpentByAppMs: UsageLedger.SnapshotByApp(_state),
            DayChanged: dayChanged,
            Bonus: TimeSpan.FromMilliseconds(_state.BonusMs),
            ControlOverride: _state.ControlOverride,
            ControlOverrideExpiresLocal: _state.ControlOverrideExpiresLocal,
            Paused: TimeSpan.FromMilliseconds(_state.PausedMs));
    }

    private long GetEffectiveLimitMs(DateOnly logicalDay)
    {
        if (_state.ControlOverride == ControlOverrideKind.BonusDay)
        {
            return TimeGuardState.MaxBonusMs;
        }

        return UsageLedger.GetEffectiveLimitMs(
            UsageLedger.ToMilliseconds(_settings.GetLimit(logicalDay)),
            _state.BonusMs);
    }

    private DayCycleAction RefreshDay(DateTime localNow)
    {
        var previousLogicalDay = _state.LogicalDay;
        var previousSpentMs = _state.SpentMs;
        var previousBonusMs = _state.BonusMs;
        var previousBonusDay = _state.BonusDayGranted;
        var previousPausedMs = _state.PausedMs;
        var decision = DayCycleGuard.Evaluate(
            _state.LogicalDay,
            _state.LastObservedLocal,
            _state.ClockRollbackDetected,
            localNow,
            _settings.ResetHour);

        if (decision.ResetUsage
            && decision.Action == DayCycleAction.DayChanged
            && !string.IsNullOrEmpty(previousLogicalDay))
        {
            ArchiveCompletedDay(
                previousLogicalDay,
                previousSpentMs,
                previousBonusMs,
                previousBonusDay,
                previousPausedMs);
        }

        _state.LogicalDay = LogicalDay.FormatKey(decision.LogicalDay);
        _state.LastObservedLocal = DateTime.SpecifyKind(decision.LastObservedLocal, DateTimeKind.Unspecified);
        _state.ClockRollbackDetected = decision.ClockRollbackDetected;
        if (decision.ResetUsage)
        {
            UsageLedger.ResetUsage(_state);
            _state.PausedMs = 0;
            _state.BonusDayGranted = false;
            if (_state.ControlOverride == ControlOverrideKind.BonusDay)
            {
                ControlOverrideRules.Clear(_state);
            }
        }

        ControlOverrideRules.ExpireIfNeeded(_state, localNow);
        return decision.Action;
    }

    private readonly record struct RecordOutcome(
        AppStatus AppStatus,
        long ConsumedMs,
        DateOnly LogicalDay,
        long LimitMs,
        bool DayChanged);

    private void ArchiveCompletedDay(
        string logicalDayKey,
        long spentMs,
        long bonusMs,
        bool bonusDay,
        long pausedMs)
    {
        if (spentMs <= 0 && bonusMs <= 0 && !bonusDay && pausedMs <= 0)
        {
            return;
        }

        var day = LogicalDay.ParseKey(logicalDayKey);
        var baseLimitMs = UsageLedger.GetLimitMs(_settings, day);
        var effectiveLimitMs = bonusDay
            ? TimeGuardState.MaxBonusMs
            : UsageLedger.GetEffectiveLimitMs(baseLimitMs, bonusMs);
        UsageHistory.RecordCompletedDay(
            _state.History,
            day,
            effectiveLimitMs,
            spentMs,
            _state.SpentByAppMs,
            bonusDay,
            pausedMs);
    }
}
