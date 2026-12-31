namespace TimeGuard.Service.Telegram;

/// <summary>
/// Меню команд и описания Telegram-бота, которые публикуются в Bot API при проверке
/// токена. Тексты не содержат секретов и рассчитаны на ограничения Telegram.
/// </summary>
internal static class TelegramBotProfile
{
    public static IReadOnlyList<TelegramBotCommand> Commands { get; } =
    [
        new("status", "Остаток, прогноз и активная заявка"),
        new("today", "Сводка за сегодня, прогноз и топ приложений"),
        new("week", "История за 7 дней, лимит и топ приложений"),
        new("limits", "Лимиты по дням недели и время до сброса"),
        new("apps", "Расход по приложениям с долями и процентами"),
        new("bonus", "Безлимит на сегодня до часа сброса"),
        new("pause", "Пауза контроля на N часов (1–72) или off"),
        new("resume", "Снять безлимит или паузу контроля"),
        new("help", "Справка по командам и одобрению заявок"),
    ];

    /// <summary>
    /// Команды для отображения в приложении: меню бота и служебная /start
    /// для привязки чата по одноразовому коду.
    /// </summary>
    public static IReadOnlyList<TelegramBotCommand> AvailableCommands { get; } =
    [
        new("start", "Привязка чата по одноразовому коду"),
        .. Commands,
    ];

    public const string Description =
        "TimeGuard — родительский контроль времени за компьютером. Здесь можно посмотреть " +
        "остаток лимита, статистику и одобрить или отклонить запрос ребёнка на дополнительное время.";

    public const string ShortDescription =
        "Родительский контроль времени: статус, сводка и заявки на дополнительное время.";
}
