namespace TimeGuard.Core;

/// <summary>
/// Чистые правила заявок на дополнительное время: допустимые минуты, срок ожидания,
/// ограничения на активные заявки и частоту запросов, переходы статусов.
/// </summary>
public static class ExtraTimeRequestRules
{
    public const int MinMinutes = 1;
    public const int MaxMinutes = 1440;
    public const int DefaultMinutes = 15;

    /// <summary>Сколько минут действует ожидающая заявка до автоматического истечения.</summary>
    public static readonly TimeSpan ApprovalTtl = TimeSpan.FromMinutes(10);

    /// <summary>Окно ограничения частоты заявок.</summary>
    public static readonly TimeSpan RateLimitWindow = TimeSpan.FromHours(1);

    /// <summary>Сколько заявок пользователь может создать за окно ограничения.</summary>
    public const int MaxRequestsPerHour = 3;

    public static bool IsValidMinutes(int minutes) =>
        minutes is >= MinMinutes and <= MaxMinutes;

    /// <summary>Проверяет количество минут и бросает исключение для некорректного значения.</summary>
    public static void ValidateMinutes(int minutes)
    {
        if (!IsValidMinutes(minutes))
        {
            throw new ArgumentOutOfRangeException(
                nameof(minutes),
                minutes,
                $"Дополнительное время должно быть от {MinMinutes} до {MaxMinutes} минут.");
        }
    }

    /// <summary>Создаёт новую ожидающую заявку с временем истечения по умолчанию.</summary>
    public static ExtraTimeRequest Create(
        string id,
        string requesterSid,
        int minutes,
        DateTimeOffset now,
        TimeSpan? approvalTtl = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentException.ThrowIfNullOrWhiteSpace(requesterSid);
        ValidateMinutes(minutes);
        var ttl = approvalTtl ?? ApprovalTtl;
        if (ttl <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(approvalTtl), ttl, "Срок действия заявки должен быть положительным.");
        }

        var createdUtc = now.ToUniversalTime();
        var request = new ExtraTimeRequest
        {
            Id = id,
            RequesterSid = requesterSid,
            Minutes = minutes,
            Status = ExtraTimeRequestStatus.Pending,
            CreatedAtUtc = createdUtc,
            ExpiresAtUtc = createdUtc + ttl,
        };
        request.Validate();
        return request;
    }

    /// <summary>
    /// Допустим ли переход статуса: из ожидающей заявки можно перейти только
    /// в один из завершённых статусов; завершённые заявки не меняются.
    /// </summary>
    public static bool CanTransition(ExtraTimeRequestStatus from, ExtraTimeRequestStatus to)
    {
        if (from != ExtraTimeRequestStatus.Pending)
        {
            return false;
        }

        return to is ExtraTimeRequestStatus.Approved
            or ExtraTimeRequestStatus.Denied
            or ExtraTimeRequestStatus.Expired
            or ExtraTimeRequestStatus.Cancelled;
    }

    /// <summary>Переводит ожидающую заявку в завершённый статус и фиксирует время решения.</summary>
    public static void Transition(
        ExtraTimeRequest request,
        ExtraTimeRequestStatus next,
        DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!Enum.IsDefined(next))
        {
            throw new ArgumentOutOfRangeException(nameof(next), next, "Неизвестный статус заявки.");
        }

        if (!CanTransition(request.Status, next))
        {
            throw new InvalidOperationException(
                $"Недопустимый переход статуса заявки из {request.Status} в {next}.");
        }

        request.Status = next;
        request.DecidedAtUtc = now.ToUniversalTime();
    }

    /// <summary>Активна ли заявка: она ожидает решения и срок ещё не истёк.</summary>
    public static bool IsActive(ExtraTimeRequest request, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(request);
        return request.Status == ExtraTimeRequestStatus.Pending && now < request.ExpiresAtUtc;
    }

    /// <summary>
    /// Статус заявки с учётом времени: ожидающая заявка с истёкшим сроком
    /// считается истёкшей, но исходный объект не изменяется.
    /// </summary>
    public static ExtraTimeRequestStatus GetEffectiveStatus(ExtraTimeRequest request, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Status == ExtraTimeRequestStatus.Pending && now >= request.ExpiresAtUtc)
        {
            return ExtraTimeRequestStatus.Expired;
        }

        return request.Status;
    }

    /// <summary>
    /// Переводит ожидающую заявку в статус «истекла», если срок уже наступил.
    /// Возвращает true, если статус был изменён.
    /// </summary>
    public static bool ExpireIfNeeded(ExtraTimeRequest request, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Status != ExtraTimeRequestStatus.Pending || now < request.ExpiresAtUtc)
        {
            return false;
        }

        Transition(request, ExtraTimeRequestStatus.Expired, now);
        return true;
    }

    /// <summary>
    /// Количество заявок пользователя, созданных в пределах окна ограничения частоты.
    /// Считаются все статусы, включая отклонённые и истёкшие, чтобы предотвратить спам.
    /// </summary>
    public static int CountRequestsInRateWindow(
        IEnumerable<ExtraTimeRequest> requests,
        string requesterSid,
        DateTimeOffset now,
        TimeSpan? rateLimitWindow = null)
    {
        ArgumentNullException.ThrowIfNull(requests);
        ArgumentException.ThrowIfNullOrWhiteSpace(requesterSid);
        var window = rateLimitWindow ?? RateLimitWindow;
        if (window <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(rateLimitWindow), window, "Окно ограничения частоты должно быть положительным.");
        }

        var windowStart = now - window;
        var count = 0;
        foreach (var request in requests)
        {
            if (request is null)
            {
                throw new ArgumentException("Список заявок содержит пустую запись.", nameof(requests));
            }

            if (!string.Equals(request.RequesterSid, requesterSid, StringComparison.Ordinal))
            {
                continue;
            }

            if (request.CreatedAtUtc > windowStart)
            {
                count++;
            }
        }

        return count;
    }

    /// <summary>
    /// Проверяет, можно ли пользователю создать новую заявку: не более одной активной
    /// и не более трёх созданных за окно ограничения.
    /// </summary>
    public static ExtraTimeRequestCreationDecision CheckCreation(
        IEnumerable<ExtraTimeRequest> requests,
        string requesterSid,
        DateTimeOffset now,
        int maxRequestsPerHour = MaxRequestsPerHour,
        TimeSpan? rateLimitWindow = null)
    {
        ArgumentNullException.ThrowIfNull(requests);
        ArgumentException.ThrowIfNullOrWhiteSpace(requesterSid);
        if (maxRequestsPerHour <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxRequestsPerHour), maxRequestsPerHour, "Лимит заявок в час должен быть положительным.");
        }

        var window = rateLimitWindow ?? RateLimitWindow;
        if (window <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(rateLimitWindow), window, "Окно ограничения частоты должно быть положительным.");
        }

        var windowStart = now - window;
        var recentCount = 0;
        foreach (var request in requests)
        {
            if (request is null)
            {
                throw new ArgumentException("Список заявок содержит пустую запись.", nameof(requests));
            }

            if (!string.Equals(request.RequesterSid, requesterSid, StringComparison.Ordinal))
            {
                continue;
            }

            if (IsActive(request, now))
            {
                return ExtraTimeRequestCreationDecision.ActiveRequestExists;
            }

            if (request.CreatedAtUtc > windowStart)
            {
                recentCount++;
            }
        }

        if (recentCount >= maxRequestsPerHour)
        {
            return ExtraTimeRequestCreationDecision.HourlyLimitExceeded;
        }

        return ExtraTimeRequestCreationDecision.Allowed;
    }
}
