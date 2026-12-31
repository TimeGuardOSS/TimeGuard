namespace TimeGuard.Core;

/// <summary>Решение о возможности создать новую заявку на дополнительное время.</summary>
public enum ExtraTimeRequestCreationDecision
{
    /// <summary>Создавать заявку можно.</summary>
    Allowed = 0,

    /// <summary>У пользователя уже есть активная заявка.</summary>
    ActiveRequestExists = 1,

    /// <summary>Превышен часовой лимит заявок пользователя.</summary>
    HourlyLimitExceeded = 2,
}
