using Microsoft.Extensions.Logging;
using TimeGuard.Core;
using TimeGuard.Service.Enforcement;
using TimeGuard.Service.Logging;
using TimeGuard.Service.Runtime;

namespace TimeGuard.Service.Telegram;

/// <summary>
/// Проактивные уведомления в привязанный чат Telegram: пороги остатка, исчерпание
/// лимита, вечерняя сводка и попытки запуска запрещённых приложений. Дедупликация
/// хранится по логическому дню и сохраняется на диск между перезапусками службы.
/// </summary>
internal sealed class TelegramNotificationService
{
    private readonly TelegramBotService _botService;
    private readonly IRuntimeState _runtimeState;
    private readonly ITelegramBotClient _client;
    private readonly IForbiddenLaunchSource _forbiddenLaunchSource;
    private readonly ITelegramNotificationStateStore _stateStore;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<TelegramNotificationService> _logger;
    private readonly LogThrottle _logThrottle;
    private readonly object _sync = new();
    private TelegramNotificationState _state = new();
    private bool _initialized;

    public TelegramNotificationService(
        TelegramBotService botService,
        IRuntimeState runtimeState,
        ITelegramBotClient client,
        IForbiddenLaunchSource forbiddenLaunchSource,
        ITelegramNotificationStateStore stateStore,
        TimeProvider timeProvider,
        ILogger<TelegramNotificationService> logger)
    {
        _botService = botService ?? throw new ArgumentNullException(nameof(botService));
        _runtimeState = runtimeState ?? throw new ArgumentNullException(nameof(runtimeState));
        _client = client ?? throw new ArgumentNullException(nameof(client));
        _forbiddenLaunchSource = forbiddenLaunchSource
                                 ?? throw new ArgumentNullException(nameof(forbiddenLaunchSource));
        _stateStore = stateStore ?? throw new ArgumentNullException(nameof(stateStore));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _logThrottle = new LogThrottle(timeProvider: timeProvider);
    }

    public void Initialize(TelegramNotificationState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        state.Validate();

        lock (_sync)
        {
            if (_initialized)
            {
                throw new InvalidOperationException("Состояние уведомлений Telegram уже инициализировано.");
            }

            _state = state.Clone();
            _initialized = true;
        }
    }

    public async Task ProcessAsync(CancellationToken cancellationToken = default)
    {
        var nowUtc = _timeProvider.GetUtcNow();
        var attempts = _forbiddenLaunchSource.DrainForbiddenLaunchAttempts();
        var targets = _botService.GetNotificationTargets();
        if (targets.Count == 0)
        {
            return;
        }

        var settings = _botService.GetNotificationSettings();
        var status = _runtimeState.GetStatus();
        var logicalDay = LogicalDay.FormatKey(status.LogicalDay);

        bool dayChanged;
        lock (_sync)
        {
            EnsureInitialized();
            dayChanged = _state.ResetForDay(logicalDay);
        }

        if (dayChanged)
        {
            TrySaveState();
        }

        await TrySendThresholdNotificationAsync(
                targets,
                settings,
                status,
                nowUtc,
                cancellationToken)
            .ConfigureAwait(false);
        await TrySendLimitExhaustedNotificationAsync(
                targets,
                settings,
                status,
                nowUtc,
                cancellationToken)
            .ConfigureAwait(false);
        await TrySendDailySummaryAsync(
                targets,
                settings,
                status,
                nowUtc,
                cancellationToken)
            .ConfigureAwait(false);
        await TrySendForbiddenLaunchNotificationsAsync(
                targets,
                settings,
                attempts,
                cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task TrySendThresholdNotificationAsync(
        IReadOnlyList<TelegramApprovalTarget> targets,
        TelegramNotificationSettings settings,
        TimeGuardStatus status,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken)
    {
        if (!settings.NotifyThresholds
            || status.IsExhausted
            || status.Remaining <= TimeSpan.Zero)
        {
            return;
        }

        List<int> crossed;
        lock (_sync)
        {
            var sent = _state.SentThresholdMinutes;
            crossed = settings.ThresholdMinutes
                .Where(threshold => threshold > 0
                    && status.Remaining <= TimeSpan.FromMinutes(threshold)
                    && !sent.Contains(threshold))
                .Distinct()
                .OrderBy(threshold => threshold)
                .ToList();
        }

        if (crossed.Count == 0)
        {
            return;
        }

        var threshold = crossed[0];
        var text = TelegramNotificationText.BuildThreshold(
            status,
            threshold,
            _runtimeState.ResetHour,
            nowUtc,
            _timeProvider.LocalTimeZone);
        if (!await TrySendAsync(targets, text, cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        lock (_sync)
        {
            foreach (var value in crossed)
            {
                if (!_state.SentThresholdMinutes.Contains(value))
                {
                    _state.SentThresholdMinutes.Add(value);
                }
            }
        }

        TrySaveState();
    }

    private async Task TrySendLimitExhaustedNotificationAsync(
        IReadOnlyList<TelegramApprovalTarget> targets,
        TelegramNotificationSettings settings,
        TimeGuardStatus status,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken)
    {
        if (!settings.NotifyLimitExhausted || !status.IsExhausted)
        {
            return;
        }

        lock (_sync)
        {
            if (_state.LimitExhaustedSent)
            {
                return;
            }
        }

        var text = TelegramNotificationText.BuildLimitExhausted(
            status,
            _runtimeState.ResetHour,
            nowUtc,
            _timeProvider.LocalTimeZone);
        if (!await TrySendAsync(targets, text, cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        lock (_sync)
        {
            _state.LimitExhaustedSent = true;
        }

        TrySaveState();
    }

    private async Task TrySendDailySummaryAsync(
        IReadOnlyList<TelegramApprovalTarget> targets,
        TelegramNotificationSettings settings,
        TimeGuardStatus status,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken)
    {
        if (!settings.NotifyDailySummary || !IsDailySummaryDue(settings, nowUtc))
        {
            return;
        }

        lock (_sync)
        {
            if (_state.DailySummarySent)
            {
                return;
            }
        }

        var text = TelegramNotificationText.BuildDailySummary(
            status,
            _runtimeState.ResetHour,
            nowUtc,
            _timeProvider.LocalTimeZone);
        if (!await TrySendAsync(targets, text, cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        lock (_sync)
        {
            _state.DailySummarySent = true;
        }

        TrySaveState();
    }

    private async Task TrySendForbiddenLaunchNotificationsAsync(
        IReadOnlyList<TelegramApprovalTarget> targets,
        TelegramNotificationSettings settings,
        IReadOnlyList<ForbiddenLaunchAttempt> attempts,
        CancellationToken cancellationToken)
    {
        if (!settings.NotifyForbiddenLaunch || attempts.Count == 0)
        {
            return;
        }

        var saved = false;
        foreach (var attempt in attempts)
        {
            var path = attempt.ExecutablePath?.Trim();
            if (string.IsNullOrWhiteSpace(path))
            {
                continue;
            }

            lock (_sync)
            {
                if (_state.SentForbiddenPaths.Contains(path, StringComparer.OrdinalIgnoreCase))
                {
                    continue;
                }
            }

            var text = TelegramNotificationText.BuildForbiddenLaunch(path);
            if (!await TrySendAsync(targets, text, cancellationToken).ConfigureAwait(false))
            {
                continue;
            }

            lock (_sync)
            {
                if (!_state.SentForbiddenPaths.Contains(path, StringComparer.OrdinalIgnoreCase))
                {
                    _state.SentForbiddenPaths.Add(path);
                }
            }

            saved = true;
        }

        if (saved)
        {
            TrySaveState();
        }
    }

    private bool IsDailySummaryDue(TelegramNotificationSettings settings, DateTimeOffset nowUtc)
    {
        var local = TimeZoneInfo.ConvertTime(nowUtc, _timeProvider.LocalTimeZone);
        return local.Hour > settings.DailySummaryHour
               || (local.Hour == settings.DailySummaryHour
                   && local.Minute >= settings.DailySummaryMinute);
    }

    private async Task<bool> TrySendAsync(
        IReadOnlyList<TelegramApprovalTarget> targets,
        string text,
        CancellationToken cancellationToken)
    {
        var delivered = false;
        foreach (var target in targets)
        {
            try
            {
                await _client.SendMessageAsync(
                        target.Token,
                        target.ChatId,
                        text,
                        inlineKeyboard: null,
                        parseMode: TelegramParseMode.Html,
                        cancellationToken: cancellationToken)
                    .ConfigureAwait(false);
                delivered = true;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                if (_logThrottle.ShouldLog("notification-send-error"))
                {
                    _logger.LogWarning(
                        "Не удалось отправить уведомление Telegram: {Reason}",
                        TelegramSecretRedactor.Redact(ex.Message, target.Token));
                }
            }
        }

        return delivered;
    }

    private void TrySaveState()
    {
        try
        {
            TelegramNotificationState snapshot;
            lock (_sync)
            {
                snapshot = _state.Clone();
            }

            _stateStore.Save(snapshot);
        }
        catch (Exception ex)
        {
            if (_logThrottle.ShouldLog("notification-state-save-error"))
            {
                _logger.LogWarning(
                    "Не удалось сохранить состояние уведомлений Telegram: {Reason}",
                    ex.Message);
            }
        }
    }

    private void EnsureInitialized()
    {
        if (!_initialized)
        {
            throw new InvalidOperationException("Состояние уведомлений Telegram ещё не инициализировано.");
        }
    }
}
