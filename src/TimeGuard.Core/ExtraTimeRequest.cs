namespace TimeGuard.Core;

/// <summary>
/// Заявка ребёнка на дополнительное время, ожидающая удалённого одобрения родителя.
/// Хранит только доменные данные; детали Telegram (сообщение, чат) остаются в службе.
/// </summary>
public sealed class ExtraTimeRequest
{
    /// <summary>Идентификатор заявки, уникальный среди активных и недавних заявок.</summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>SID пользователя, создавшего заявку (для проверки доступа к статусу).</summary>
    public string RequesterSid { get; set; } = string.Empty;

    /// <summary>Запрошенное количество минут.</summary>
    public int Minutes { get; set; }

    /// <summary>Текущий статус заявки.</summary>
    public ExtraTimeRequestStatus Status { get; set; }

    /// <summary>Время создания заявки в UTC.</summary>
    public DateTimeOffset CreatedAtUtc { get; set; }

    /// <summary>Время истечения срока ожидания решения в UTC.</summary>
    public DateTimeOffset ExpiresAtUtc { get; set; }

    /// <summary>Время окончательного решения в UTC; null, пока заявка ожидает решения.</summary>
    public DateTimeOffset? DecidedAtUtc { get; set; }

    /// <summary>
    /// Фактически одобренное количество минут, если родитель выдал больше или меньше
    /// запрошенного; null — используется запрошенное количество или решения ещё нет.
    /// </summary>
    public int? ApprovedMinutes { get; set; }

    /// <summary>Проверяет согласованность полей заявки перед сохранением или использованием.</summary>
    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(Id))
        {
            throw new InvalidDataException("Заявка на дополнительное время не содержит идентификатора.");
        }

        if (string.IsNullOrWhiteSpace(RequesterSid))
        {
            throw new InvalidDataException("Заявка на дополнительное время не содержит SID пользователя.");
        }

        if (!ExtraTimeRequestRules.IsValidMinutes(Minutes))
        {
            throw new InvalidDataException(
                $"Количество минут в заявке должно быть от {ExtraTimeRequestRules.MinMinutes} до {ExtraTimeRequestRules.MaxMinutes}.");
        }

        if (ApprovedMinutes is { } approvedMinutes
            && !ExtraTimeRequestRules.IsValidMinutes(approvedMinutes))
        {
            throw new InvalidDataException(
                $"Одобренное количество минут должно быть от {ExtraTimeRequestRules.MinMinutes} до {ExtraTimeRequestRules.MaxMinutes}.");
        }

        if (!Enum.IsDefined(Status))
        {
            throw new InvalidDataException($"Неизвестный статус заявки на дополнительное время: {Status}.");
        }

        if (CreatedAtUtc == default)
        {
            throw new InvalidDataException("Заявка на дополнительное время не содержит времени создания.");
        }

        if (ExpiresAtUtc <= CreatedAtUtc)
        {
            throw new InvalidDataException("Срок действия заявки должен быть позже времени её создания.");
        }

        if (Status == ExtraTimeRequestStatus.Pending)
        {
            if (DecidedAtUtc is not null)
            {
                throw new InvalidDataException("Ожидающая заявка не может содержать время решения.");
            }

            if (ApprovedMinutes is not null)
            {
                throw new InvalidDataException("Ожидающая заявка не может содержать одобренное количество минут.");
            }

            return;
        }

        if (DecidedAtUtc is null)
        {
            throw new InvalidDataException("Завершённая заявка должна содержать время решения.");
        }

        if (ApprovedMinutes is not null && Status != ExtraTimeRequestStatus.Approved)
        {
            throw new InvalidDataException("Одобренное количество минут допустимо только у одобренной заявки.");
        }
    }

    /// <summary>Глубокая копия заявки: изменения копии не затрагивают исходный объект.</summary>
    public ExtraTimeRequest Clone()
    {
        return new ExtraTimeRequest
        {
            Id = Id,
            RequesterSid = RequesterSid,
            Minutes = Minutes,
            Status = Status,
            CreatedAtUtc = CreatedAtUtc,
            ExpiresAtUtc = ExpiresAtUtc,
            DecidedAtUtc = DecidedAtUtc,
            ApprovedMinutes = ApprovedMinutes,
        };
    }
}
