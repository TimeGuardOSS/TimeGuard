using TimeGuard.Core;

namespace TimeGuard.Service.Telegram;

/// <summary>Итог попытки создать заявку на дополнительное время.</summary>
internal enum ExtraTimeRequestCreationOutcome
{
    Created = 0,
    ActiveRequestExists = 1,
    HourlyLimitExceeded = 2,
}

internal sealed record ExtraTimeRequestCreationResult(
    ExtraTimeRequestCreationOutcome Outcome,
    ExtraTimeRequestEntry? Entry);

/// <summary>Итог попытки решения по заявке из inline-кнопки.</summary>
internal enum ExtraTimeDecisionOutcome
{
    NotFound = 0,
    AlreadyDecided = 1,
    Expired = 2,
    Denied = 3,
    Approved = 4,
}

internal sealed record ExtraTimeDecisionResult(
    ExtraTimeDecisionOutcome Outcome,
    ExtraTimeRequestEntry? Entry);

internal sealed record ExtraTimeRequestReadResult(
    ExtraTimeRequestEntry Entry,
    bool ExpiredNow);

/// <summary>
/// Потокобезопасное хранилище заявок на дополнительное время в памяти с сохранением
/// в extra-time-requests.json. Общее для <see cref="TelegramBotService"/> и
/// <see cref="ExtraTimeRequestService"/>: все изменения выполняются под одним
/// замком по копии данных, чтобы ошибка записи не меняла состояние в памяти.
/// </summary>
internal sealed class ExtraTimeRequestRegistry
{
    private readonly object _sync = new();
    private readonly IExtraTimeRequestsStore _store;
    private ExtraTimeRequestsData _requests = new();
    private bool _initialized;

    public ExtraTimeRequestRegistry(IExtraTimeRequestsStore store)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
    }

    public void Initialize(ExtraTimeRequestsData requests)
    {
        ArgumentNullException.ThrowIfNull(requests);
        requests.Validate();

        lock (_sync)
        {
            if (_initialized)
            {
                throw new InvalidOperationException("Заявки на дополнительное время уже инициализированы.");
            }

            _requests = requests.Clone();
            _initialized = true;
        }
    }

    public ExtraTimeRequestEntry? FindActiveForRequester(string requesterSid, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(requesterSid);

        lock (_sync)
        {
            EnsureInitialized();
            var entry = _requests.Requests.FirstOrDefault(candidate =>
                string.Equals(candidate.Request.RequesterSid, requesterSid, StringComparison.Ordinal)
                && ExtraTimeRequestRules.IsActive(candidate.Request, now));
            return entry?.Clone();
        }
    }

    /// <summary>
    /// Возвращает копии всех ожидающих и не истёкших заявок для команд статуса.
    /// </summary>
    public IReadOnlyList<ExtraTimeRequestEntry> GetActiveRequests(DateTimeOffset now)
    {
        lock (_sync)
        {
            EnsureInitialized();
            return _requests.Requests
                .Where(entry => entry.Request.Status == ExtraTimeRequestStatus.Pending
                    && ExtraTimeRequestRules.IsActive(entry.Request, now))
                .Select(entry => entry.Clone())
                .ToList();
        }
    }

    public ExtraTimeRequestCreationResult CreateOrGetActive(
        string requesterSid,
        string? requesterName,
        int minutes,
        DateTimeOffset now,
        TimeSpan approvalTtl,
        int maxRequestsPerHour)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(requesterSid);
        ExtraTimeRequestRules.ValidateMinutes(minutes);
        var normalizedRequesterName = string.IsNullOrWhiteSpace(requesterName)
            ? null
            : requesterName.Trim();

        lock (_sync)
        {
            EnsureInitialized();
            foreach (var entry in _requests.Requests)
            {
                if (string.Equals(entry.Request.RequesterSid, requesterSid, StringComparison.Ordinal)
                    && ExtraTimeRequestRules.IsActive(entry.Request, now))
                {
                    return new ExtraTimeRequestCreationResult(
                        ExtraTimeRequestCreationOutcome.ActiveRequestExists,
                        entry.Clone());
                }
            }

            var decision = ExtraTimeRequestRules.CheckCreation(
                _requests.Requests.Select(entry => entry.Request),
                requesterSid,
                now,
                maxRequestsPerHour);
            if (decision == ExtraTimeRequestCreationDecision.ActiveRequestExists)
            {
                var active = _requests.Requests.FirstOrDefault(entry =>
                    string.Equals(entry.Request.RequesterSid, requesterSid, StringComparison.Ordinal)
                    && ExtraTimeRequestRules.IsActive(entry.Request, now));
                return new ExtraTimeRequestCreationResult(
                    ExtraTimeRequestCreationOutcome.ActiveRequestExists,
                    active?.Clone());
            }

            if (decision == ExtraTimeRequestCreationDecision.HourlyLimitExceeded)
            {
                return new ExtraTimeRequestCreationResult(
                    ExtraTimeRequestCreationOutcome.HourlyLimitExceeded,
                    null);
            }

            var candidate = _requests.Clone();
            var requestId = CreateUniqueId(candidate.Requests);
            var request = ExtraTimeRequestRules.Create(
                requestId,
                requesterSid,
                minutes,
                now,
                approvalTtl);
            var newEntry = new ExtraTimeRequestEntry
            {
                Request = request,
                TelegramMessageId = null,
                RequesterName = normalizedRequesterName,
            };
            candidate.Requests.Add(newEntry);
            SaveAndSwap(candidate);

            return new ExtraTimeRequestCreationResult(
                ExtraTimeRequestCreationOutcome.Created,
                newEntry.Clone());
        }
    }

    public ExtraTimeRequestEntry? AttachMessageId(string requestId, long messageId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(requestId);
        if (messageId <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(messageId),
                messageId,
                "Идентификатор сообщения Telegram должен быть положительным.");
        }

        lock (_sync)
        {
            EnsureInitialized();
            var index = IndexOf(requestId);
            if (index < 0)
            {
                return null;
            }

            if (_requests.Requests[index].TelegramMessageId == messageId)
            {
                return _requests.Requests[index].Clone();
            }

            var candidate = _requests.Clone();
            candidate.Requests[index].TelegramMessageId = messageId;
            SaveAndSwap(candidate);
            return candidate.Requests[index].Clone();
        }
    }

    public ExtraTimeRequestEntry? AttachMessages(
        string requestId,
        IReadOnlyList<ExtraTimeRequestMessage> messages)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(requestId);
        ArgumentNullException.ThrowIfNull(messages);

        lock (_sync)
        {
            EnsureInitialized();
            var index = IndexOf(requestId);
            if (index < 0)
            {
                return null;
            }

            var candidate = _requests.Clone();
            candidate.Requests[index].TelegramMessages = messages
                .Select(message => message is null ? null! : message.Clone())
                .ToList();
            candidate.Requests[index].TelegramMessageId = messages.Count > 0
                ? messages[0].MessageId
                : null;
            SaveAndSwap(candidate);
            return candidate.Requests[index].Clone();
        }
    }

    public ExtraTimeRequestReadResult? GetAndExpire(string requestId, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(requestId);

        lock (_sync)
        {
            EnsureInitialized();
            var index = IndexOf(requestId);
            if (index < 0)
            {
                return null;
            }

            var entry = _requests.Requests[index];
            if (entry.Request.Status == ExtraTimeRequestStatus.Pending
                && now >= entry.Request.ExpiresAtUtc)
            {
                var candidate = _requests.Clone();
                ExtraTimeRequestRules.Transition(
                    candidate.Requests[index].Request,
                    ExtraTimeRequestStatus.Expired,
                    now);
                SaveAndSwap(candidate);
                return new ExtraTimeRequestReadResult(candidate.Requests[index].Clone(), ExpiredNow: true);
            }

            return new ExtraTimeRequestReadResult(entry.Clone(), ExpiredNow: false);
        }
    }

    public ExtraTimeRequestEntry? Get(string requestId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(requestId);

        lock (_sync)
        {
            EnsureInitialized();
            var index = IndexOf(requestId);
            return index < 0 ? null : _requests.Requests[index].Clone();
        }
    }

    public ExtraTimeDecisionResult Decide(
        string requestId,
        ExtraTimeDecision decision,
        DateTimeOffset now,
        int? approvedMinutes = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(requestId);
        if (decision == ExtraTimeDecision.Approve && approvedMinutes is not null)
        {
            ExtraTimeRequestRules.ValidateMinutes(approvedMinutes.Value);
        }

        lock (_sync)
        {
            EnsureInitialized();
            var index = IndexOf(requestId);
            if (index < 0)
            {
                return new ExtraTimeDecisionResult(ExtraTimeDecisionOutcome.NotFound, null);
            }

            var current = _requests.Requests[index];
            if (current.Request.Status != ExtraTimeRequestStatus.Pending)
            {
                return new ExtraTimeDecisionResult(
                    ExtraTimeDecisionOutcome.AlreadyDecided,
                    current.Clone());
            }

            if (now >= current.Request.ExpiresAtUtc)
            {
                var expiredCandidate = _requests.Clone();
                ExtraTimeRequestRules.Transition(
                    expiredCandidate.Requests[index].Request,
                    ExtraTimeRequestStatus.Expired,
                    now);
                SaveAndSwap(expiredCandidate);
                return new ExtraTimeDecisionResult(
                    ExtraTimeDecisionOutcome.Expired,
                    expiredCandidate.Requests[index].Clone());
            }

            var next = decision == ExtraTimeDecision.Approve
                ? ExtraTimeRequestStatus.Approved
                : ExtraTimeRequestStatus.Denied;
            var candidate = _requests.Clone();
            ExtraTimeRequestRules.Transition(candidate.Requests[index].Request, next, now);
            if (decision == ExtraTimeDecision.Approve)
            {
                candidate.Requests[index].Request.ApprovedMinutes =
                    approvedMinutes ?? candidate.Requests[index].Request.Minutes;
            }

            SaveAndSwap(candidate);
            return new ExtraTimeDecisionResult(
                decision == ExtraTimeDecision.Approve
                    ? ExtraTimeDecisionOutcome.Approved
                    : ExtraTimeDecisionOutcome.Denied,
                candidate.Requests[index].Clone());
        }
    }

    /// <summary>
    /// Возвращает одобренную заявку в ожидание, если начисление времени не удалось,
    /// чтобы родитель мог повторить нажатие, а статус не остался «Одобрено» без бонуса.
    /// </summary>
    public ExtraTimeRequestEntry? RevertApprovedClaim(
        string requestId,
        DateTimeOffset decidedAtUtc,
        DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(requestId);

        lock (_sync)
        {
            EnsureInitialized();
            var index = IndexOf(requestId);
            if (index < 0)
            {
                return null;
            }

            var entry = _requests.Requests[index];
            if (entry.Request.Status != ExtraTimeRequestStatus.Approved
                || entry.Request.DecidedAtUtc != decidedAtUtc)
            {
                return null;
            }

            var candidate = _requests.Clone();
            candidate.Requests[index].Request.Status = ExtraTimeRequestStatus.Pending;
            candidate.Requests[index].Request.DecidedAtUtc = null;
            candidate.Requests[index].Request.ApprovedMinutes = null;
            SaveAndSwap(candidate);
            return candidate.Requests[index].Clone();
        }
    }

    public IReadOnlyList<ExtraTimeRequestEntry> ExpirePending(DateTimeOffset now)
    {
        lock (_sync)
        {
            EnsureInitialized();
            var candidate = _requests.Clone();
            var expired = new List<ExtraTimeRequestEntry>();
            foreach (var entry in candidate.Requests)
            {
                if (!ExtraTimeRequestRules.ExpireIfNeeded(entry.Request, now))
                {
                    continue;
                }

                expired.Add(entry.Clone());
            }

            if (expired.Count == 0)
            {
                return [];
            }

            SaveAndSwap(candidate);
            return expired;
        }
    }

    public IReadOnlyList<ExtraTimeRequestEntry> CancelPending(DateTimeOffset now)
    {
        lock (_sync)
        {
            EnsureInitialized();
            var candidate = _requests.Clone();
            var cancelled = new List<ExtraTimeRequestEntry>();
            foreach (var entry in candidate.Requests)
            {
                if (entry.Request.Status != ExtraTimeRequestStatus.Pending)
                {
                    continue;
                }

                ExtraTimeRequestRules.Transition(
                    entry.Request,
                    ExtraTimeRequestStatus.Cancelled,
                    now);
                cancelled.Add(entry.Clone());
            }

            if (cancelled.Count == 0)
            {
                return [];
            }

            SaveAndSwap(candidate);
            return cancelled;
        }
    }

    public bool CancelRequest(string requestId, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(requestId);

        lock (_sync)
        {
            EnsureInitialized();
            var index = IndexOf(requestId);
            if (index < 0 || _requests.Requests[index].Request.Status != ExtraTimeRequestStatus.Pending)
            {
                return false;
            }

            var candidate = _requests.Clone();
            ExtraTimeRequestRules.Transition(
                candidate.Requests[index].Request,
                ExtraTimeRequestStatus.Cancelled,
                now);
            SaveAndSwap(candidate);
            return true;
        }
    }

    public int Prune(DateTimeOffset now)
    {
        lock (_sync)
        {
            EnsureInitialized();
            if (_requests.Requests.Count == 0)
            {
                return 0;
            }

            var candidate = _requests.Clone();
            var removed = candidate.Prune(now);
            if (removed == 0)
            {
                return 0;
            }

            SaveAndSwap(candidate);
            return removed;
        }
    }

    private void SaveAndSwap(ExtraTimeRequestsData candidate)
    {
        candidate.Validate();
        _store.Save(candidate);
        _requests = candidate;
    }

    private int IndexOf(string requestId)
    {
        for (var i = 0; i < _requests.Requests.Count; i++)
        {
            if (string.Equals(_requests.Requests[i].Request.Id, requestId, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return -1;
    }

    private static string CreateUniqueId(IEnumerable<ExtraTimeRequestEntry> entries)
    {
        var existing = new HashSet<string>(
            entries.Select(entry => entry.Request.Id),
            StringComparer.OrdinalIgnoreCase);
        string id;
        do
        {
            id = Guid.NewGuid().ToString("N");
        }
        while (!existing.Add(id));

        return id;
    }

    private void EnsureInitialized()
    {
        if (!_initialized)
        {
            throw new InvalidOperationException("Заявки на дополнительное время ещё не инициализированы.");
        }
    }
}
