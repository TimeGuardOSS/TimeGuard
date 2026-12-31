using System.Globalization;
using Microsoft.Extensions.Logging;
using TimeGuard.Core;
using TimeGuard.Ipc.Contracts;
using TimeGuard.Service.Logging;
using TimeGuard.Service.Runtime;

namespace TimeGuard.Service.Telegram;

/// <summary>
/// Заявки ребёнка на дополнительное время: создание с отправкой карточки родителю,
/// обработка кнопок «Одобрить +N», быстрых «+15/+30/+60», «Другое» и «Отклонить»,
/// истечение срока, отмена при локальной выдаче и фоновая очистка. Одобрение начисляет
/// время через тот же <see cref="IRuntimeState.GrantExtraTime"/>, что и локальные способы.
/// </summary>
internal sealed class ExtraTimeRequestService : IExtraTimeRequestService
{
    private readonly TelegramBotService _telegramBotService;
    private readonly ExtraTimeRequestRegistry _registry;
    private readonly IRuntimeState _runtimeState;
    private readonly ITelegramBotClient _client;
    private readonly TelegramOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<ExtraTimeRequestService> _logger;
    private readonly LogThrottle _logThrottle;
    private readonly object _awaitingSync = new();
    private readonly Dictionary<long, string> _awaitingCustomMinutes = new();

    public ExtraTimeRequestService(
        TelegramBotService telegramBotService,
        ExtraTimeRequestRegistry registry,
        IRuntimeState runtimeState,
        ITelegramBotClient client,
        TelegramOptions options,
        TimeProvider timeProvider,
        ILogger<ExtraTimeRequestService> logger)
    {
        _telegramBotService = telegramBotService ?? throw new ArgumentNullException(nameof(telegramBotService));
        _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        _runtimeState = runtimeState ?? throw new ArgumentNullException(nameof(runtimeState));
        _client = client ?? throw new ArgumentNullException(nameof(client));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));

        _options.Validate();
        _logThrottle = new LogThrottle(timeProvider: timeProvider);
    }

    public IpcExtraTimeRequestSnapshot CreateRequest(
        string requesterSid,
        string? requesterName,
        int minutes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(requesterSid);
        ExtraTimeRequestRules.ValidateMinutes(minutes);

        var now = _timeProvider.GetUtcNow();
        var active = _registry.FindActiveForRequester(requesterSid, now);
        if (active is not null)
        {
            return ToSnapshot(active, now);
        }

        var parentTargets = _telegramBotService.GetApprovalTargets();
        if (parentTargets.Count == 0)
        {
            throw new InvalidOperationException(
                "Удалённое одобрение через Telegram недоступно: бот не настроен или родительский чат не привязан.");
        }

        var targets = _telegramBotService.GetNotificationTargets();

        var creation = _registry.CreateOrGetActive(
            requesterSid,
            requesterName,
            minutes,
            now,
            _options.ApprovalTtl,
            _options.MaxRequestsPerHour);
        switch (creation.Outcome)
        {
            case ExtraTimeRequestCreationOutcome.ActiveRequestExists:
                return ToSnapshot(creation.Entry!, now);
            case ExtraTimeRequestCreationOutcome.HourlyLimitExceeded:
                throw new InvalidOperationException(
                    $"Превышен лимит заявок на дополнительное время: не более {_options.MaxRequestsPerHour} в час.");
        }

        var created = creation.Entry!;
        var status = _runtimeState.GetStatus();
        var text = ExtraTimeRequestText.BuildRequest(
            created.RequesterName,
            created.Request.Minutes,
            status,
            _runtimeState.ResetHour,
            now,
            _timeProvider.LocalTimeZone,
            created.Request.ExpiresAtUtc);
        var parentKeyboard = BuildKeyboard(created.Request.Id, created.Request.Minutes);
        var messages = new List<ExtraTimeRequestMessage>();
        Exception? sendFailure = null;
        foreach (var target in targets)
        {
            try
            {
                var message = _client
                    .SendMessageAsync(
                        target.Token,
                        target.ChatId,
                        text,
                        target.Role == TelegramChatRole.Parent ? parentKeyboard : null,
                        parseMode: TelegramParseMode.Html,
                        cancellationToken: CancellationToken.None)
                    .ConfigureAwait(false)
                    .GetAwaiter()
                    .GetResult();
                if (message.MessageId > 0)
                {
                    messages.Add(new ExtraTimeRequestMessage
                    {
                        ChatId = target.ChatId,
                        MessageId = message.MessageId,
                    });
                }
            }
            catch (Exception ex)
            {
                sendFailure ??= ex;
                if (_logThrottle.ShouldLog("request-send-error"))
                {
                    _logger.LogWarning(
                        "Не удалось отправить заявку {RequestId} в один из чатов Telegram: {Reason}",
                        created.Request.Id,
                        TelegramSecretRedactor.Redact(ex.Message, target.Token));
                }
            }
        }

        if (messages.Count == 0)
        {
            CancelFailedCreation(created.Request.Id, parentTargets[0].Token, now);
            _logger.LogError(
                "Не удалось отправить заявку на дополнительное время {RequestId} в Telegram: {Reason}",
                created.Request.Id,
                TelegramSecretRedactor.Redact(sendFailure?.Message ?? "нет доступных чатов", parentTargets[0].Token));
            throw sendFailure ?? new InvalidOperationException("Не удалось отправить заявку в Telegram.");
        }

        var attached = _registry.AttachMessages(created.Request.Id, messages) ?? created;
        _logger.LogInformation(
            "Заявка на дополнительное время создана: {RequestId}, {Minutes} мин, чатов: {ChatCount}.",
            created.Request.Id,
            created.Request.Minutes,
            messages.Count);
        return ToSnapshot(attached, _timeProvider.GetUtcNow());
    }

    public ExtraTimeRequestStatusView? GetRequestStatus(string requestId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(requestId);

        var now = _timeProvider.GetUtcNow();
        var read = _registry.GetAndExpire(requestId, now);
        if (read is null)
        {
            return null;
        }

        if (read.ExpiredNow)
        {
            NotifyExpired(read.Entry, now, CancellationToken.None);
        }

        return new ExtraTimeRequestStatusView(
            read.Entry.Request.RequesterSid,
            ToSnapshot(read.Entry, now));
    }

    public async Task HandleCallbackAsync(
        string token,
        TelegramCallbackQuery callbackQuery,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(token);
        ArgumentNullException.ThrowIfNull(callbackQuery);

        var queryId = callbackQuery.Id;
        if (string.IsNullOrWhiteSpace(queryId))
        {
            _logger.LogWarning("Получено нажатие кнопки заявки без идентификатора callback-запроса.");
            return;
        }

        var chatId = callbackQuery.Message?.Chat?.Id;
        if (chatId is null or 0
            || !_telegramBotService.IsParentChatForToken(token, chatId.Value))
        {
            _logger.LogWarning(
                "Нажатие кнопки заявки из чата без права одобрения или от устаревшего токена проигнорировано.");
            await TryAnswerCallbackAsync(
                    token,
                    queryId,
                    "Действие недоступно.",
                    cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        if (!ExtraTimeCallbackData.TryParse(callbackQuery.Data, out var callbackData))
        {
            _logger.LogDebug("Нажатие кнопки с неизвестными данными проигнорировано.");
            await TryAnswerCallbackAsync(
                    token,
                    queryId,
                    "Действие недоступно.",
                    cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        var messageId = callbackQuery.Message?.MessageId ?? 0;
        var now = _timeProvider.GetUtcNow();
        var requestId = callbackData.RequestId;
        if (callbackData.Action == ExtraTimeCallbackAction.Other)
        {
            await HandleOtherCallbackAsync(
                    token,
                    chatId.Value,
                    queryId,
                    messageId,
                    requestId,
                    now,
                    cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        ClearAwaitingCustomMinutes(chatId.Value);
        var decision = callbackData.Action == ExtraTimeCallbackAction.Approve
            ? ExtraTimeDecision.Approve
            : ExtraTimeDecision.Deny;
        var result = _registry.Decide(requestId, decision, now, callbackData.Minutes);
        switch (result.Outcome)
        {
            case ExtraTimeDecisionOutcome.NotFound:
                _logger.LogWarning(
                    "Заявка на дополнительное время {RequestId} не найдена при нажатии кнопки.",
                    requestId);
                await TryAnswerCallbackAsync(
                        token,
                        queryId,
                        "Заявка не найдена.",
                        cancellationToken)
                    .ConfigureAwait(false);
                return;

            case ExtraTimeDecisionOutcome.AlreadyDecided:
                await TryAnswerCallbackAsync(
                        token,
                        queryId,
                        DescribeStatus(result.Entry!.Request.Status),
                        cancellationToken)
                    .ConfigureAwait(false);
                return;

            case ExtraTimeDecisionOutcome.Expired:
                await EditExpiredAsync(
                        token,
                        chatId.Value,
                        messageId,
                        result.Entry!,
                        now,
                        cancellationToken)
                    .ConfigureAwait(false);
                await TryAnswerCallbackAsync(
                        token,
                        queryId,
                        "Срок заявки истёк.",
                        cancellationToken)
                    .ConfigureAwait(false);
                return;

            case ExtraTimeDecisionOutcome.Denied:
                await EditDeniedAsync(
                        token,
                        chatId.Value,
                        messageId,
                        result.Entry!,
                        ResolveDeciderName(callbackQuery.From),
                        now,
                        cancellationToken)
                    .ConfigureAwait(false);
                _logger.LogInformation(
                    "Заявка на дополнительное время отклонена: {RequestId}.",
                    requestId);
                await TryAnswerCallbackAsync(
                        token,
                        queryId,
                        "Заявка отклонена.",
                        cancellationToken)
                    .ConfigureAwait(false);
                return;

            case ExtraTimeDecisionOutcome.Approved:
                await CompleteApprovalAsync(
                        token,
                        chatId.Value,
                        queryId,
                        messageId,
                        result.Entry!,
                        ResolveDeciderName(callbackQuery.From),
                        now,
                        cancellationToken)
                    .ConfigureAwait(false);
                return;
        }
    }

    public IpcExtraTimeRequestSnapshot CancelRequest(string requestId, string requesterSid)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(requestId);
        ArgumentException.ThrowIfNullOrWhiteSpace(requesterSid);
        requestId = requestId.Trim();

        var now = _timeProvider.GetUtcNow();
        var read = _registry.GetAndExpire(requestId, now);
        if (read is null)
        {
            throw new InvalidOperationException("Заявка не найдена.");
        }

        if (!string.Equals(read.Entry.Request.RequesterSid, requesterSid, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Отменить можно только свою заявку.");
        }

        var entry = read.Entry;
        if (read.ExpiredNow)
        {
            EditExpiredOnRequest(entry, now);
            return ToSnapshot(entry, now);
        }

        if (entry.Request.Status is ExtraTimeRequestStatus.Cancelled or ExtraTimeRequestStatus.Expired)
        {
            return ToSnapshot(entry, now);
        }

        if (entry.Request.Status != ExtraTimeRequestStatus.Pending)
        {
            throw new InvalidOperationException("Заявка уже обработана.");
        }

        if (!_registry.CancelRequest(requestId, now))
        {
            throw new InvalidOperationException("Не удалось отменить заявку.");
        }

        ClearAwaitingCustomMinutesForRequest(requestId);
        var cancelled = _registry.Get(requestId) ?? entry;
        EditCancelledOnRequest(cancelled, now);
        _logger.LogInformation(
            "Заявка на дополнительное время отменена ребёнком: {RequestId}.",
            requestId);
        return ToSnapshot(cancelled, now);
    }

    public async Task<bool> HandleCustomMinutesMessageAsync(
        string token,
        TelegramMessage message,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(token);
        ArgumentNullException.ThrowIfNull(message);

        var chatId = message.Chat?.Id ?? 0;
        if (chatId == 0 || !_telegramBotService.IsParentChatForToken(token, chatId))
        {
            return false;
        }

        string? requestId;
        lock (_awaitingSync)
        {
            _awaitingCustomMinutes.TryGetValue(chatId, out requestId);
        }

        if (requestId is null)
        {
            return false;
        }

        var text = message.Text?.Trim();
        if (string.IsNullOrWhiteSpace(text) || text.StartsWith('/'))
        {
            return false;
        }

        if (!int.TryParse(
                text,
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var minutes)
            || !ExtraTimeRequestRules.IsValidMinutes(minutes))
        {
            return false;
        }

        ClearAwaitingCustomMinutes(chatId);
        var now = _timeProvider.GetUtcNow();
        var result = _registry.Decide(requestId, ExtraTimeDecision.Approve, now, minutes);
        switch (result.Outcome)
        {
            case ExtraTimeDecisionOutcome.Approved:
                await CompleteApprovalAsync(
                        token,
                        chatId,
                        queryId: null,
                        callbackMessageId: 0,
                        result.Entry!,
                        ResolveDeciderName(message.From),
                        now,
                        cancellationToken)
                    .ConfigureAwait(false);
                break;
            case ExtraTimeDecisionOutcome.Expired:
                await EditExpiredAsync(
                        token,
                        chatId,
                        callbackMessageId: 0,
                        result.Entry!,
                        now,
                        cancellationToken)
                    .ConfigureAwait(false);
                break;
        }

        return true;
    }

    public async Task<int> ExpirePendingRequestsAsync(CancellationToken cancellationToken = default)
    {
        var now = _timeProvider.GetUtcNow();
        var expired = _registry.ExpirePending(now);
        if (expired.Count == 0)
        {
            return 0;
        }

        _logger.LogInformation(
            "Истёк срок заявок на дополнительное время: {Count}.",
            expired.Count);
        var target = _telegramBotService.GetApprovalTarget();
        if (target is null)
        {
            return expired.Count;
        }

        foreach (var entry in expired)
        {
            if (entry.TelegramMessageId is not { } messageId || messageId <= 0)
            {
                continue;
            }

            await EditExpiredAsync(
                    target.Token,
                    target.ChatId,
                    callbackMessageId: 0,
                    entry,
                    now,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        return expired.Count;
    }

    public int PruneOldRequests()
    {
        var removed = _registry.Prune(_timeProvider.GetUtcNow());
        if (removed > 0)
        {
            _logger.LogInformation(
                "Удалены старые заявки на дополнительное время: {Count}.",
                removed);
        }

        return removed;
    }

    public async Task RunMaintenanceAsync(CancellationToken cancellationToken = default)
    {
        await ExpirePendingRequestsAsync(cancellationToken).ConfigureAwait(false);
        PruneOldRequests();
    }

    public int CancelActiveRequestsForLocalGrant()
    {
        var cancelled = _registry.CancelPending(_timeProvider.GetUtcNow());
        if (cancelled.Count > 0)
        {
            lock (_awaitingSync)
            {
                _awaitingCustomMinutes.Clear();
            }

            _logger.LogInformation(
                "Активные заявки на дополнительное время отменены перед локальной выдачей времени: {Count}.",
                cancelled.Count);
        }

        return cancelled.Count;
    }

    private async Task HandleOtherCallbackAsync(
        string token,
        long chatId,
        string queryId,
        long callbackMessageId,
        string requestId,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var read = _registry.GetAndExpire(requestId, now);
        if (read is null)
        {
            await TryAnswerCallbackAsync(
                    token,
                    queryId,
                    "Заявка не найдена.",
                    cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        if (read.ExpiredNow)
        {
            await EditExpiredAsync(
                    token,
                    chatId,
                    callbackMessageId,
                    read.Entry,
                    now,
                    cancellationToken)
                .ConfigureAwait(false);
            await TryAnswerCallbackAsync(
                    token,
                    queryId,
                    "Срок заявки истёк.",
                    cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        if (read.Entry.Request.Status != ExtraTimeRequestStatus.Pending)
        {
            await TryAnswerCallbackAsync(
                    token,
                    queryId,
                    DescribeStatus(read.Entry.Request.Status),
                    cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        SetAwaitingCustomMinutes(chatId, requestId);
        var status = _runtimeState.GetStatus();
        var promptText = ExtraTimeRequestText.BuildRequest(
            read.Entry.RequesterName,
            read.Entry.Request.Minutes,
            status,
            _runtimeState.ResetHour,
            now,
            _timeProvider.LocalTimeZone,
            read.Entry.Request.ExpiresAtUtc,
            "✏️ Напишите количество минут сообщением в чат (от 1 до 1440).");
        await TryEditEntryMessageAsync(
                token,
                read.Entry,
                chatId,
                callbackMessageId,
                promptText,
                cancellationToken,
                BuildKeyboard(read.Entry.Request.Id, read.Entry.Request.Minutes))
            .ConfigureAwait(false);
        await TryAnswerCallbackAsync(
                token,
                queryId,
                "Напишите число минут в чат (1–1440).",
                cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task CompleteApprovalAsync(
        string token,
        long chatId,
        string? queryId,
        long callbackMessageId,
        ExtraTimeRequestEntry entry,
        string deciderName,
        DateTimeOffset decidedAtUtc,
        CancellationToken cancellationToken)
    {
        var requestId = entry.Request.Id;
        var grantedMinutes = entry.Request.ApprovedMinutes ?? entry.Request.Minutes;
        var decisionTime = entry.Request.DecidedAtUtc ?? decidedAtUtc;
        TimeGuardStatus statusAfter;
        try
        {
            statusAfter = _runtimeState.GrantExtraTime(TimeSpan.FromMinutes(grantedMinutes));
        }
        catch (Exception ex)
        {
            _logger.LogError(
                "Не удалось начислить время по заявке {RequestId}: {Reason}",
                requestId,
                TelegramSecretRedactor.Redact(ex.Message, token));
            try
            {
                _registry.RevertApprovedClaim(requestId, decisionTime, _timeProvider.GetUtcNow());
            }
            catch (Exception revertEx)
            {
                _logger.LogError(
                    "Не удалось вернуть заявку {RequestId} в ожидание после ошибки начисления: {Reason}",
                    requestId,
                    TelegramSecretRedactor.Redact(revertEx.Message, token));
            }

            if (!string.IsNullOrWhiteSpace(queryId))
            {
                await TryAnswerCallbackAsync(
                        token,
                        queryId,
                        "Не удалось начислить время.",
                        cancellationToken)
                    .ConfigureAwait(false);
            }

            return;
        }

        var text = ExtraTimeRequestText.BuildApproved(
            entry.RequesterName,
            entry.Request.Minutes,
            grantedMinutes,
            deciderName,
            statusAfter,
            decisionTime,
            _timeProvider.LocalTimeZone);
        await TryEditEntryMessageAsync(
                token,
                entry,
                chatId,
                callbackMessageId,
                text,
                cancellationToken)
            .ConfigureAwait(false);
        _logger.LogInformation(
            "Заявка на дополнительное время одобрена: {RequestId}, {Minutes} мин.",
            requestId,
            grantedMinutes);
        if (!string.IsNullOrWhiteSpace(queryId))
        {
            await TryAnswerCallbackAsync(
                    token,
                    queryId,
                    "Одобрено.",
                    cancellationToken)
                .ConfigureAwait(false);
        }
    }

    private async Task EditDeniedAsync(
        string token,
        long chatId,
        long callbackMessageId,
        ExtraTimeRequestEntry entry,
        string deciderName,
        DateTimeOffset decidedAtUtc,
        CancellationToken cancellationToken)
    {
        var status = _runtimeState.GetStatus();
        var text = ExtraTimeRequestText.BuildDenied(
            entry.RequesterName,
            entry.Request.Minutes,
            deciderName,
            status,
            entry.Request.DecidedAtUtc ?? decidedAtUtc,
            _timeProvider.LocalTimeZone);
        await TryEditEntryMessageAsync(
                token,
                entry,
                chatId,
                callbackMessageId,
                text,
                cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task EditExpiredAsync(
        string token,
        long chatId,
        long callbackMessageId,
        ExtraTimeRequestEntry entry,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var status = _runtimeState.GetStatus();
        var text = ExtraTimeRequestText.BuildExpired(
            entry.RequesterName,
            entry.Request.Minutes,
            status,
            entry.Request.DecidedAtUtc ?? now,
            _timeProvider.LocalTimeZone);
        await TryEditEntryMessageAsync(
                token,
                entry,
                chatId,
                callbackMessageId,
                text,
                cancellationToken)
            .ConfigureAwait(false);
    }

    private void NotifyExpired(
        ExtraTimeRequestEntry entry,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        if (entry.TelegramMessageId is not { } messageId || messageId <= 0)
        {
            return;
        }

        var target = _telegramBotService.GetApprovalTarget();
        if (target is null)
        {
            return;
        }

        try
        {
            EditExpiredAsync(
                    target.Token,
                    target.ChatId,
                    callbackMessageId: 0,
                    entry,
                    now,
                    cancellationToken)
                .ConfigureAwait(false)
                .GetAwaiter()
                .GetResult();
        }
        catch (OperationCanceledException)
        {
            // Отмена остановки службы не должна ломать чтение статуса.
        }
    }

    private void CancelFailedCreation(string requestId, string token, DateTimeOffset now)
    {
        try
        {
            _registry.CancelRequest(requestId, now);
        }
        catch (Exception ex)
        {
            _logger.LogError(
                "Не удалось отменить созданную, но не отправленную заявку {RequestId}: {Reason}",
                requestId,
                TelegramSecretRedactor.Redact(ex.Message, token));
        }
    }

    private async Task TryEditEntryMessageAsync(
        string token,
        ExtraTimeRequestEntry entry,
        long fallbackChatId,
        long fallbackMessageId,
        string text,
        CancellationToken cancellationToken,
        IReadOnlyList<IReadOnlyList<TelegramInlineButton>>? inlineKeyboard = null)
    {
        foreach (var (chatId, messageId) in ResolveMessageTargets(entry, fallbackChatId, fallbackMessageId))
        {
            if (inlineKeyboard is not null
                && !_telegramBotService.IsParentChatForToken(token, chatId))
            {
                continue;
            }

            await TryEditMessageAsync(
                    token,
                    chatId,
                    messageId,
                    text,
                    cancellationToken,
                    inlineKeyboard)
                .ConfigureAwait(false);
        }
    }

    private IReadOnlyList<(long ChatId, long MessageId)> ResolveMessageTargets(
        ExtraTimeRequestEntry entry,
        long fallbackChatId,
        long fallbackMessageId)
    {
        var targets = new List<(long ChatId, long MessageId)>();
        if (entry.TelegramMessages is { Count: > 0 })
        {
            foreach (var message in entry.TelegramMessages)
            {
                if (message is not null && message.ChatId != 0 && message.MessageId > 0)
                {
                    targets.Add((message.ChatId, message.MessageId));
                }
            }
        }

        var legacyMessageId = entry.TelegramMessageId ?? 0;
        if (targets.Count == 0 && legacyMessageId > 0)
        {
            var legacyChatId = fallbackChatId != 0
                ? fallbackChatId
                : _telegramBotService.GetApprovalTarget()?.ChatId ?? 0;
            if (legacyChatId != 0)
            {
                targets.Add((legacyChatId, legacyMessageId));
            }
        }

        if (fallbackChatId != 0 && fallbackMessageId > 0
            && !targets.Contains((fallbackChatId, fallbackMessageId)))
        {
            targets.Add((fallbackChatId, fallbackMessageId));
        }

        return targets;
    }

    private async Task TryEditMessageAsync(
        string token,
        long chatId,
        long messageId,
        string text,
        CancellationToken cancellationToken,
        IReadOnlyList<IReadOnlyList<TelegramInlineButton>>? inlineKeyboard = null)
    {
        if (messageId <= 0)
        {
            return;
        }

        try
        {
            await _client.EditMessageTextAsync(
                    token,
                    chatId,
                    messageId,
                    text,
                    inlineKeyboard,
                    parseMode: TelegramParseMode.Html,
                    cancellationToken: cancellationToken)
                .ConfigureAwait(false);
        }
        catch (TelegramBotApiException ex) when (ex.IsMessageNotModified)
        {
            // Повторное обновление с тем же содержимым не является ошибкой.
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            if (_logThrottle.ShouldLog("request-edit-error"))
            {
                _logger.LogWarning(
                    "Не удалось обновить сообщение заявки в Telegram: {Reason}",
                    TelegramSecretRedactor.Redact(ex.Message, token));
            }
        }
    }

    private async Task TryAnswerCallbackAsync(
        string token,
        string queryId,
        string? text,
        CancellationToken cancellationToken)
    {
        try
        {
            await _client.AnswerCallbackQueryAsync(token, queryId, text, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            if (_logThrottle.ShouldLog("callback-answer-error"))
            {
                _logger.LogWarning(
                    "Не удалось подтвердить нажатие кнопки заявки в Telegram: {Reason}",
                    TelegramSecretRedactor.Redact(ex.Message, token));
            }
        }
    }

    private static IReadOnlyList<IReadOnlyList<TelegramInlineButton>> BuildKeyboard(
        string requestId,
        int requestedMinutes)
    {
        return
        [
            [
                new TelegramInlineButton(
                    $"Одобрить +{requestedMinutes.ToString(CultureInfo.InvariantCulture)}",
                    ExtraTimeCallbackData.ForApprove(requestId, requestedMinutes)),
            ],
            [
                new TelegramInlineButton("+15", ExtraTimeCallbackData.ForApprove(requestId, 15)),
                new TelegramInlineButton("+30", ExtraTimeCallbackData.ForApprove(requestId, 30)),
                new TelegramInlineButton("+60", ExtraTimeCallbackData.ForApprove(requestId, 60)),
            ],
            [
                new TelegramInlineButton("Другое", ExtraTimeCallbackData.ForOther(requestId)),
                new TelegramInlineButton("Отклонить", ExtraTimeCallbackData.ForDeny(requestId)),
            ],
        ];
    }

    private void SetAwaitingCustomMinutes(long chatId, string requestId)
    {
        lock (_awaitingSync)
        {
            _awaitingCustomMinutes[chatId] = requestId;
        }
    }

    private void ClearAwaitingCustomMinutes(long chatId)
    {
        lock (_awaitingSync)
        {
            _awaitingCustomMinutes.Remove(chatId);
        }
    }

    private void ClearAwaitingCustomMinutesForRequest(string requestId)
    {
        lock (_awaitingSync)
        {
            foreach (var chatId in _awaitingCustomMinutes
                         .Where(pair => string.Equals(pair.Value, requestId, StringComparison.OrdinalIgnoreCase))
                         .Select(pair => pair.Key)
                         .ToList())
            {
                _awaitingCustomMinutes.Remove(chatId);
            }
        }
    }

    private void EditCancelledOnRequest(ExtraTimeRequestEntry entry, DateTimeOffset now)
    {
        var target = _telegramBotService.GetApprovalTarget();
        if (target is null || entry.TelegramMessageId is not { } messageId || messageId <= 0)
        {
            return;
        }

        var status = _runtimeState.GetStatus();
        var text = ExtraTimeRequestText.BuildCancelled(
            entry.RequesterName,
            entry.Request.Minutes,
            status,
            entry.Request.DecidedAtUtc ?? now,
            _timeProvider.LocalTimeZone);
        try
        {
            TryEditEntryMessageAsync(
                    target.Token,
                    entry,
                    target.ChatId,
                    0,
                    text,
                    CancellationToken.None)
                .ConfigureAwait(false)
                .GetAwaiter()
                .GetResult();
        }
        catch (OperationCanceledException)
        {
            // Отмена остановки службы не должна ломать IPC-ответ.
        }
    }

    private void EditExpiredOnRequest(ExtraTimeRequestEntry entry, DateTimeOffset now)
    {
        var target = _telegramBotService.GetApprovalTarget();
        if (target is null || entry.TelegramMessageId is not { } messageId || messageId <= 0)
        {
            return;
        }

        try
        {
            EditExpiredAsync(
                    target.Token,
                    target.ChatId,
                    callbackMessageId: 0,
                    entry,
                    now,
                    CancellationToken.None)
                .ConfigureAwait(false)
                .GetAwaiter()
                .GetResult();
        }
        catch (OperationCanceledException)
        {
            // Отмена остановки службы не должна ломать IPC-ответ.
        }
    }

    private static string ResolveDeciderName(TelegramUser? user)
    {
        if (!string.IsNullOrWhiteSpace(user?.FirstName))
        {
            return user.FirstName.Trim();
        }

        if (!string.IsNullOrWhiteSpace(user?.Username))
        {
            return "@" + user.Username.Trim().TrimStart('@');
        }

        return "Родитель";
    }

    private static long ResolveMessageId(long callbackMessageId, ExtraTimeRequestEntry entry) =>
        callbackMessageId > 0
            ? callbackMessageId
            : entry.TelegramMessageId ?? 0;

    private static IpcExtraTimeRequestSnapshot ToSnapshot(
        ExtraTimeRequestEntry entry,
        DateTimeOffset now) =>
        new()
        {
            Id = entry.Request.Id,
            Minutes = entry.Request.ApprovedMinutes ?? entry.Request.Minutes,
            Status = ExtraTimeRequestRules.GetEffectiveStatus(entry.Request, now),
            CreatedAtUtc = entry.Request.CreatedAtUtc,
            ExpiresAtUtc = entry.Request.ExpiresAtUtc,
            DecidedAtUtc = entry.Request.DecidedAtUtc,
        };

    private static string DescribeStatus(ExtraTimeRequestStatus status) => status switch
    {
        ExtraTimeRequestStatus.Approved => "Заявка уже одобрена.",
        ExtraTimeRequestStatus.Denied => "Заявка уже отклонена.",
        ExtraTimeRequestStatus.Expired => "Срок заявки истёк.",
        ExtraTimeRequestStatus.Cancelled => "Заявка отменена.",
        _ => "Заявка уже обработана.",
    };
}
