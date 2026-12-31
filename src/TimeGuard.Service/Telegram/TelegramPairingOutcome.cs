namespace TimeGuard.Service.Telegram;

/// <summary>Итог попытки привязать чат по одноразовому коду.</summary>
public enum TelegramPairingOutcome
{
    /// <summary>Чат успешно привязан, код погашен.</summary>
    Linked,

    /// <summary>Код не совпал с действующим или уже был использован.</summary>
    InvalidCode,

    /// <summary>Срок действия кода истёк.</summary>
    ExpiredCode,

    /// <summary>Чат уже привязан, повторная привязка не выполняется.</summary>
    AlreadyLinked,

    /// <summary>Токен бота не задан.</summary>
    NotConfigured,

    /// <summary>Достигнуто максимальное число привязанных чатов.</summary>
    LimitReached,
}
