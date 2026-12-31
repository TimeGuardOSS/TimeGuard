namespace TimeGuard.Ipc.Contracts;

/// <summary>
/// Безопасный снимок настроек Telegram для UI: без токена и chat id.
/// Токен хранится только в службе и никогда не возвращается по IPC.
/// </summary>
public sealed record IpcTelegramSettingsSnapshot
{
    /// <summary>Задан ли токен бота (сам токен не передаётся).</summary>
    public bool TokenConfigured { get; init; }

    /// <summary>Состояние проверки токена и работы бота.</summary>
    public TelegramBotStatus Status { get; init; }

    /// <summary>Имя бота без @, если токен проверен.</summary>
    public string? BotUsername { get; init; }

    /// <summary>Понятное описание последней ошибки токена/сети без секретов.</summary>
    public string? LastError { get; init; }

    /// <summary>Привязан ли родительский чат.</summary>
    public bool IsChatLinked { get; init; }

    /// <summary>Отображаемое имя привязанного чата, если известно.</summary>
    public string? LinkedChatTitle { get; init; }

    /// <summary>Все привязанные чаты без идентификаторов чатов.</summary>
    public List<IpcTelegramChatSnapshot> LinkedChats { get; init; } = [];

    /// <summary>Действующий одноразовый код привязки, если он создан и не истёк.</summary>
    public string? PairingCode { get; init; }

    /// <summary>Роль, которая будет назначена чату при использовании кода привязки.</summary>
    public TelegramChatRole PairingCodeRole { get; init; }

    /// <summary>Срок действия кода привязки в UTC.</summary>
    public DateTimeOffset? PairingCodeExpiresAtUtc { get; init; }

    /// <summary>Уведомлять о приближении остатка к порогам.</summary>
    public bool NotifyThresholds { get; init; } = true;

    /// <summary>Пороги остатка в минутах для уведомлений (по убыванию).</summary>
    public List<int> NotificationThresholdMinutes { get; init; } = [10, 5, 1];

    /// <summary>Уведомлять об исчерпании дневного лимита.</summary>
    public bool NotifyLimitExhausted { get; init; } = true;

    /// <summary>Отправлять вечернюю сводку за день.</summary>
    public bool NotifyDailySummary { get; init; } = true;

    /// <summary>Час локального времени для вечерней сводки.</summary>
    public int DailySummaryHour { get; init; } = 21;

    /// <summary>Минута локального времени для вечерней сводки.</summary>
    public int DailySummaryMinute { get; init; }

    /// <summary>Уведомлять о попытке запуска запрещённого приложения.</summary>
    public bool NotifyForbiddenLaunch { get; init; }

    /// <summary>Состояние фонового long polling.</summary>
    public TelegramPollingState PollingState { get; init; }

    /// <summary>Время последнего успешного getUpdates в UTC.</summary>
    public DateTimeOffset? LastPollingSuccessAtUtc { get; init; }

    /// <summary>Последняя ошибка long polling без секретов; сохраняется до смены токена.</summary>
    public string? LastPollingError { get; init; }

    /// <summary>Время последней ошибки long polling в UTC.</summary>
    public DateTimeOffset? LastPollingErrorAtUtc { get; init; }

    /// <summary>Команды, доступные в Telegram-боте, с описанием.</summary>
    public List<IpcTelegramBotCommand> Commands { get; init; } = [];
}
