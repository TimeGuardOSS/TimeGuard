namespace TimeGuard.Core;

/// <summary>Статус заявки ребёнка на дополнительное время.</summary>
public enum ExtraTimeRequestStatus
{
    /// <summary>Заявка ожидает решения родителя.</summary>
    Pending = 0,

    /// <summary>Заявка одобрена, время начислено.</summary>
    Approved = 1,

    /// <summary>Заявка отклонена родителем.</summary>
    Denied = 2,

    /// <summary>Срок ожидания решения истёк.</summary>
    Expired = 3,

    /// <summary>Заявка отменена (например, время уже выдано другим способом или бот перенастроен).</summary>
    Cancelled = 4,
}
