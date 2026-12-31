using Microsoft.Extensions.Logging;
using TimeGuard.Core;
using TimeGuard.Ipc.Contracts;

namespace TimeGuard.Service.Telegram;

/// <summary>
/// Потокобезопасное состояние Telegram-бота: настройки, статус проверки токена,
/// одноразовый код привязки чата и заявки. Смена/удаление токена и отвязка чата
/// сбрасывают привязку и отменяют ожидающие заявки. Сетевых вызовов здесь нет:
/// проверкой токена и long polling занимается <see cref="TelegramBotWorker"/>.
/// </summary>
public sealed class TelegramBotService : ITelegramBotService
{
    private readonly object _sync = new();
    private readonly ITelegramSettingsStore _settingsStore;
    private readonly ExtraTimeRequestRegistry _requestRegistry;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<TelegramBotService> _logger;
    private readonly TelegramPairingState _pairing = new();
    private TelegramSettings _settings = new();
    private TelegramBotStatus _status = TelegramBotStatus.NotConfigured;
    private string? _lastError;
    private TelegramPollingState _pollingState = TelegramPollingState.Stopped;
    private DateTimeOffset? _lastPollingSuccessAtUtc;
    private string? _lastPollingError;
    private DateTimeOffset? _lastPollingErrorAtUtc;
    private long _tokenRevision;
    private CancellationTokenSource _tokenChangedCts = new();
    private TaskCompletionSource _revisionChanged = NewSignal();
    private bool _initialized;

    public TelegramBotService(
        ITelegramSettingsStore settingsStore,
        IExtraTimeRequestsStore requestsStore,
        TimeProvider timeProvider,
        ILogger<TelegramBotService> logger)
        : this(
            settingsStore,
            new ExtraTimeRequestRegistry(requestsStore),
            timeProvider,
            logger)
    {
    }

    internal TelegramBotService(
        ITelegramSettingsStore settingsStore,
        ExtraTimeRequestRegistry requestRegistry,
        TimeProvider timeProvider,
        ILogger<TelegramBotService> logger)
    {
        ArgumentNullException.ThrowIfNull(settingsStore);
        ArgumentNullException.ThrowIfNull(requestRegistry);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        _settingsStore = settingsStore;
        _requestRegistry = requestRegistry;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public void Initialize(TelegramSettings settings, ExtraTimeRequestsData requests)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(requests);
        settings.Validate();
        requests.Validate();

        lock (_sync)
        {
            if (_initialized)
            {
                throw new InvalidOperationException("Состояние Telegram-бота уже инициализировано.");
            }

            _settings = settings.Clone();
            _requestRegistry.Initialize(requests);
            _status = _settings.Token is null
                ? TelegramBotStatus.NotConfigured
                : TelegramBotStatus.Checking;
            _lastError = null;
            _pollingState = _settings.Token is null
                ? TelegramPollingState.Stopped
                : TelegramPollingState.Starting;
            _lastPollingSuccessAtUtc = null;
            _lastPollingError = null;
            _lastPollingErrorAtUtc = null;
            _pairing.Clear();
            _initialized = true;
        }
    }

    public bool IsApprovalAvailable
    {
        get
        {
            lock (_sync)
            {
                EnsureInitialized();
                return _settings.Token is not null
                    && _status == TelegramBotStatus.Ready
                    && _settings.HasParentChat;
            }
        }
    }

    public IpcTelegramSettingsSnapshot GetSnapshot()
    {
        lock (_sync)
        {
            EnsureInitialized();
            return BuildSnapshotLocked(_timeProvider.GetUtcNow());
        }
    }

    /// <summary>
    /// Текущий токен и первый родительский чат для совместимости; null, пока бот не
    /// готов или нет ни одного родительского чата. Значения не покидают службу.
    /// </summary>
    internal TelegramApprovalTarget? GetApprovalTarget() => GetApprovalTargets().FirstOrDefault();

    /// <summary>Все родительские чаты, готовые принимать заявки и управлять контролем.</summary>
    internal IReadOnlyList<TelegramApprovalTarget> GetApprovalTargets()
    {
        lock (_sync)
        {
            EnsureInitialized();
            if (_settings.Token is null || _status != TelegramBotStatus.Ready)
            {
                return [];
            }

            return BuildTargetsLocked(TelegramChatRole.Parent);
        }
    }

    /// <summary>Все привязанные чаты (родители и наблюдатели) для проактивных уведомлений.</summary>
    internal IReadOnlyList<TelegramApprovalTarget> GetNotificationTargets()
    {
        lock (_sync)
        {
            EnsureInitialized();
            if (_settings.Token is null || _status != TelegramBotStatus.Ready)
            {
                return [];
            }

            return BuildTargetsLocked(role: null);
        }
    }

    /// <summary>
    /// Проверяет, что событие пришло из привязанного чата (любой роли) и относится к
    /// актуальному токену бота (запоздалые обновления старого цикла игнорируются).
    /// </summary>
    internal bool IsLinkedChatForToken(string token, long chatId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(token);

        lock (_sync)
        {
            EnsureInitialized();
            return TokenMatchesLocked(token) && _settings.FindChatById(chatId) is not null;
        }
    }

    /// <summary>Проверяет, что событие пришло из родительского чата (с правом одобрения).</summary>
    internal bool IsParentChatForToken(string token, long chatId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(token);

        lock (_sync)
        {
            EnsureInitialized();
            return TokenMatchesLocked(token)
                && _settings.FindChatById(chatId)?.Role == TelegramChatRole.Parent;
        }
    }

    private List<TelegramApprovalTarget> BuildTargetsLocked(TelegramChatRole? role)
    {
        var token = _settings.Token!;
        return _settings.GetLinkedChats()
            .Where(chat => role is null || chat.Role == role.Value)
            .Select(chat => new TelegramApprovalTarget(token, chat.ChatId, chat.LinkId, chat.Role))
            .ToList();
    }

    public void SetToken(string token)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            throw new ArgumentException("Токен Telegram-бота не может быть пустым.", nameof(token));
        }

        var normalized = token.Trim();
        if (!TelegramToken.IsValid(normalized))
        {
            throw new ArgumentException("Токен Telegram-бота имеет неверный формат.", nameof(token));
        }

        CancellationTokenSource? oldTokenCts = null;
        lock (_sync)
        {
            EnsureInitialized();
            var tokenChanged = !string.Equals(_settings.Token, normalized, StringComparison.Ordinal);
            var now = _timeProvider.GetUtcNow();
            var candidate = _settings.Clone();
            candidate.Token = normalized;
            if (tokenChanged)
            {
                candidate.BotUsername = null;
                candidate.ChatId = null;
                candidate.ChatTitle = null;
                candidate.AdditionalChats = [];
            }

            candidate.Validate();

            if (tokenChanged)
            {
                CancelPendingRequestsLocked(now);
            }

            _settingsStore.Save(candidate);
            _settings = candidate;
            _status = TelegramBotStatus.Checking;
            _lastError = null;
            ResetPollingLocked(TelegramPollingState.Starting);
            if (tokenChanged)
            {
                _pairing.Clear();
            }

            oldTokenCts = BumpTokenRevisionLocked();
        }

        oldTokenCts.Cancel();
        _logger.LogInformation(
            "Токен Telegram-бота сохранён, запущена асинхронная проверка.");
    }

    public void RemoveToken()
    {
        CancellationTokenSource oldTokenCts;
        lock (_sync)
        {
            EnsureInitialized();
            var now = _timeProvider.GetUtcNow();
            CancelPendingRequestsLocked(now);

            var candidate = new TelegramSettings();
            candidate.Validate();
            _settingsStore.Save(candidate);
            _settings = candidate;
            _status = TelegramBotStatus.NotConfigured;
            _lastError = null;
            ResetPollingLocked(TelegramPollingState.Stopped);
            _pairing.Clear();
            oldTokenCts = BumpTokenRevisionLocked();
        }

        oldTokenCts.Cancel();
        _logger.LogInformation("Токен Telegram-бота удалён, привязка чата сброшена.");
    }

    public void UnlinkChat(string? linkId = null)
    {
        lock (_sync)
        {
            EnsureInitialized();
            var now = _timeProvider.GetUtcNow();
            CancelPendingRequestsLocked(now);

            var candidate = _settings.Clone();
            if (string.IsNullOrWhiteSpace(linkId))
            {
                candidate.ChatId = null;
                candidate.ChatTitle = null;
                candidate.AdditionalChats = [];
            }
            else if (string.Equals(linkId.Trim(), TelegramSettings.PrimaryLinkId, StringComparison.OrdinalIgnoreCase))
            {
                candidate.ChatId = null;
                candidate.ChatTitle = null;
            }
            else
            {
                candidate.AdditionalChats.RemoveAll(chat =>
                    chat is not null
                    && string.Equals(chat.LinkId, linkId.Trim(), StringComparison.OrdinalIgnoreCase));
            }

            candidate.Validate();
            _settingsStore.Save(candidate);
            _settings = candidate;
            _pairing.Clear();
        }

        _logger.LogInformation(
            string.IsNullOrWhiteSpace(linkId)
                ? "Все чаты Telegram отвязаны."
                : "Чат Telegram отвязан.");
    }

    public TelegramNotificationSettings GetNotificationSettings()
    {
        lock (_sync)
        {
            EnsureInitialized();
            return _settings.GetNotificationSettings();
        }
    }

    public void UpdateNotificationSettings(TelegramNotificationSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        lock (_sync)
        {
            EnsureInitialized();
            var candidate = _settings.Clone();
            candidate.NotifyThresholds = settings.NotifyThresholds;
            candidate.NotificationThresholdMinutes = settings.ThresholdMinutes is null
                ? [.. TelegramSettings.DefaultNotificationThresholds]
                : [.. settings.ThresholdMinutes];
            candidate.NotifyLimitExhausted = settings.NotifyLimitExhausted;
            candidate.NotifyDailySummary = settings.NotifyDailySummary;
            candidate.DailySummaryHour = settings.DailySummaryHour;
            candidate.DailySummaryMinute = settings.DailySummaryMinute;
            candidate.NotifyForbiddenLaunch = settings.NotifyForbiddenLaunch;
            candidate.Validate();
            _settingsStore.Save(candidate);
            _settings = candidate;
        }

        _logger.LogInformation("Настройки уведомлений Telegram сохранены.");
    }

    public IpcTelegramSettingsSnapshot CreatePairingCode(TelegramChatRole role = TelegramChatRole.Parent)
    {
        lock (_sync)
        {
            EnsureInitialized();
            if (_settings.Token is null)
            {
                throw new InvalidOperationException(
                    "Сначала задайте токен Telegram-бота.");
            }

            if (_settings.LinkedChatCount >= TelegramSettings.MaxLinkedChats)
            {
                throw new InvalidOperationException(
                    $"К боту уже привязано максимальное число чатов ({TelegramSettings.MaxLinkedChats}).");
            }

            if (!Enum.IsDefined(role))
            {
                throw new ArgumentOutOfRangeException(nameof(role), role, "Неизвестная роль чата Telegram.");
            }

            var now = _timeProvider.GetUtcNow();
            _pairing.CreateCode(now, role);
            return BuildSnapshotLocked(now);
        }
    }

    /// <summary>Привязывает чат по действующему одноразовому коду.</summary>
    internal TelegramPairingOutcome TryLinkChat(string? code, long chatId, string? chatTitle) =>
        TryLinkChatCore(expectedToken: null, code, chatId, chatTitle);

    /// <summary>
    /// Привязывает чат по коду только для актуального токена: обновление от старого
    /// цикла long polling не должно менять привязку после смены токена.
    /// </summary>
    internal TelegramPairingOutcome TryLinkChatForToken(
        string token,
        string? code,
        long chatId,
        string? chatTitle) =>
        TryLinkChatCore(token, code, chatId, chatTitle);

    private TelegramPairingOutcome TryLinkChatCore(
        string? expectedToken,
        string? code,
        long chatId,
        string? chatTitle)
    {
        if (chatId == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(chatId), chatId, "Идентификатор чата не может быть нулевым.");
        }

        lock (_sync)
        {
            EnsureInitialized();
            if (_settings.Token is null
                || (expectedToken is not null
                    && !string.Equals(_settings.Token, expectedToken, StringComparison.Ordinal)))
            {
                return TelegramPairingOutcome.NotConfigured;
            }

            if (_settings.FindChatById(chatId) is not null)
            {
                return TelegramPairingOutcome.AlreadyLinked;
            }

            if (_settings.LinkedChatCount >= TelegramSettings.MaxLinkedChats)
            {
                return TelegramPairingOutcome.LimitReached;
            }

            var now = _timeProvider.GetUtcNow();
            var outcome = _pairing.ValidateCode(code, now);
            if (outcome != TelegramPairingOutcome.Linked)
            {
                return outcome;
            }

            var role = _pairing.Role;
            var normalizedTitle = TelegramPairingState.NormalizeChatTitle(chatTitle);
            var candidate = _settings.Clone();
            if (candidate.ChatId is null && role == TelegramChatRole.Parent)
            {
                candidate.ChatId = chatId;
                candidate.ChatTitle = normalizedTitle;
            }
            else
            {
                candidate.AdditionalChats.Add(new TelegramLinkedChat
                {
                    LinkId = CreateLinkId(candidate),
                    ChatId = chatId,
                    ChatTitle = normalizedTitle,
                    Role = role,
                });
            }

            candidate.Validate();
            _settingsStore.Save(candidate);
            _settings = candidate;
            _pairing.Clear();

            _logger.LogInformation(
                "Чат Telegram привязан с ролью {Role}.",
                role == TelegramChatRole.Parent ? "родитель" : "наблюдатель");
            return TelegramPairingOutcome.Linked;
        }
    }

    /// <summary>Снимок токена и поколения для фонового worker.</summary>
    internal TelegramWorkState GetWorkState()
    {
        lock (_sync)
        {
            EnsureInitialized();
            return new TelegramWorkState(
                _settings.Token,
                _tokenRevision,
                _tokenChangedCts.Token);
        }
    }

    /// <summary>Ждёт смены токена (или отмены остановки службы).</summary>
    internal Task WaitForTokenChangeAsync(long revision, CancellationToken cancellationToken)
    {
        Task waitTask;
        lock (_sync)
        {
            EnsureInitialized();
            if (_tokenRevision != revision)
            {
                return Task.CompletedTask;
            }

            waitTask = _revisionChanged.Task;
        }

        return waitTask.WaitAsync(cancellationToken);
    }

    /// <summary>Фиксирует успешную проверку токена через getMe.</summary>
    internal bool ReportTokenValid(string token, string botUsername)
    {
        if (!TelegramToken.IsValidUsername(botUsername))
        {
            throw new ArgumentException("Имя Telegram-бота имеет неверный формат.", nameof(botUsername));
        }

        lock (_sync)
        {
            if (!TokenMatchesLocked(token))
            {
                return false;
            }

            var candidate = _settings.Clone();
            candidate.BotUsername = botUsername;
            candidate.Validate();
            _settingsStore.Save(candidate);
            _settings = candidate;
            _status = TelegramBotStatus.Ready;
            _lastError = null;
            if (_pollingState == TelegramPollingState.Stopped)
            {
                _pollingState = TelegramPollingState.Starting;
            }

            return true;
        }
    }

    /// <summary>
    /// Фиксирует ошибку проверки токена или цикла бота без секретов.
    /// Long polling после такой ошибки считается остановленным до нового запуска.
    /// </summary>
    internal void ReportError(string token, string error)
    {
        lock (_sync)
        {
            if (!TokenMatchesLocked(token))
            {
                return;
            }

            _status = TelegramBotStatus.Error;
            _lastError = TelegramSecretRedactor.Redact(error, token);
            _pollingState = TelegramPollingState.Stopped;
        }
    }

    /// <summary>
    /// Фиксирует ошибку long polling: бот временно недоступен, служба повторит запрос
    /// с backoff. Последняя ошибка и её время сохраняются для диагностики в UI.
    /// </summary>
    internal void ReportPollingError(string token, string error)
    {
        lock (_sync)
        {
            if (!TokenMatchesLocked(token))
            {
                return;
            }

            var safeError = TelegramSecretRedactor.Redact(error, token);
            _status = TelegramBotStatus.Error;
            _lastError = safeError;
            _pollingState = TelegramPollingState.Error;
            _lastPollingError = safeError;
            _lastPollingErrorAtUtc = _timeProvider.GetUtcNow();
        }
    }

    /// <summary>
    /// Возвращает статус «готов» и отметку активного polling после успешного
    /// запроса getUpdates. Время успеха обновляется на каждом ответе Telegram.
    /// </summary>
    internal void ReportPollingRecovered(string token)
    {
        lock (_sync)
        {
            if (!TokenMatchesLocked(token))
            {
                return;
            }

            if (_status != TelegramBotStatus.Ready)
            {
                _status = TelegramBotStatus.Ready;
                _lastError = null;
            }

            _pollingState = TelegramPollingState.Active;
            _lastPollingSuccessAtUtc = _timeProvider.GetUtcNow();
        }
    }

    private bool TokenMatchesLocked(string token) =>
        _settings.Token is not null
        && string.Equals(_settings.Token, token, StringComparison.Ordinal);

    private static string CreateLinkId(TelegramSettings settings)
    {
        var existing = new HashSet<string>(
            settings.GetLinkedChats().Select(chat => chat.LinkId),
            StringComparer.OrdinalIgnoreCase);
        string linkId;
        do
        {
            linkId = Guid.NewGuid().ToString("N")[..12];
        }
        while (!existing.Add(linkId));

        return linkId;
    }

    private IpcTelegramSettingsSnapshot BuildSnapshotLocked(DateTimeOffset now)
    {
        _pairing.ExpireIfNeeded(now);

        return new IpcTelegramSettingsSnapshot
        {
            TokenConfigured = _settings.Token is not null,
            Status = _status,
            BotUsername = _settings.BotUsername,
            LastError = _lastError,
            IsChatLinked = _settings.HasLinkedChat,
            LinkedChatTitle = _settings.ChatTitle
                ?? _settings.AdditionalChats?.FirstOrDefault()?.ChatTitle,
            LinkedChats = _settings.GetLinkedChats()
                .Select(chat => new IpcTelegramChatSnapshot
                {
                    LinkId = chat.LinkId,
                    Title = chat.ChatTitle ?? "Чат Telegram",
                    Role = chat.Role,
                })
                .ToList(),
            PairingCode = _pairing.Code,
            PairingCodeExpiresAtUtc = _pairing.ExpiresAtUtc,
            PairingCodeRole = _pairing.Role,
            NotifyThresholds = _settings.NotifyThresholds,
            NotificationThresholdMinutes = _settings.NotificationThresholdMinutes is null
                ? [.. TelegramSettings.DefaultNotificationThresholds]
                : [.. _settings.NotificationThresholdMinutes],
            NotifyLimitExhausted = _settings.NotifyLimitExhausted,
            NotifyDailySummary = _settings.NotifyDailySummary,
            DailySummaryHour = _settings.DailySummaryHour,
            DailySummaryMinute = _settings.DailySummaryMinute,
            NotifyForbiddenLaunch = _settings.NotifyForbiddenLaunch,
            PollingState = _pollingState,
            LastPollingSuccessAtUtc = _lastPollingSuccessAtUtc,
            LastPollingError = _lastPollingError,
            LastPollingErrorAtUtc = _lastPollingErrorAtUtc,
            Commands = [.. TelegramBotProfile.AvailableCommands.Select(command =>
                new IpcTelegramBotCommand("/" + command.Command, command.Description))],
        };
    }

    private void ResetPollingLocked(TelegramPollingState state)
    {
        _pollingState = state;
        _lastPollingSuccessAtUtc = null;
        _lastPollingError = null;
        _lastPollingErrorAtUtc = null;
    }

    private void CancelPendingRequestsLocked(DateTimeOffset now)
    {
        _requestRegistry.CancelPending(now);
    }

    private CancellationTokenSource BumpTokenRevisionLocked()
    {
        _tokenRevision++;
        var signal = _revisionChanged;
        _revisionChanged = NewSignal();
        signal.TrySetResult();

        var previous = _tokenChangedCts;
        _tokenChangedCts = new CancellationTokenSource();
        return previous;
    }

    private void EnsureInitialized()
    {
        if (!_initialized)
        {
            throw new InvalidOperationException("Состояние Telegram-бота ещё не инициализировано.");
        }
    }

    private static TaskCompletionSource NewSignal() =>
        new(TaskCreationOptions.RunContinuationsAsynchronously);
}
