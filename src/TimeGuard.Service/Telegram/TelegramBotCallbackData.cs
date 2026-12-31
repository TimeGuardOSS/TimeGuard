namespace TimeGuard.Service.Telegram;

/// <summary>Экраны, переключаемые inline-кнопками под сообщениями Telegram-бота.</summary>
internal enum TelegramBotView
{
    Status = 0,
    Today = 1,
    Week = 2,
    Applications = 3,
}

/// <summary>
/// Формат callback_data навигационных кнопок Telegram-бота. Короткие значения
/// не содержат секретов, не зависят от состояния и укладываются в лимит 64 байта.
/// </summary>
internal static class TelegramBotCallbackData
{
    private const string Prefix = "tgnav:";
    private const string StatusValue = "status";
    private const string TodayValue = "today";
    private const string WeekValue = "week";
    private const string ApplicationsValue = "apps";

    public static string ForView(TelegramBotView view) => view switch
    {
        TelegramBotView.Status => Prefix + StatusValue,
        TelegramBotView.Today => Prefix + TodayValue,
        TelegramBotView.Week => Prefix + WeekValue,
        TelegramBotView.Applications => Prefix + ApplicationsValue,
        _ => throw new ArgumentOutOfRangeException(nameof(view), view, "Неизвестный экран Telegram-бота."),
    };

    public static bool IsNavigation(string? data) =>
        !string.IsNullOrWhiteSpace(data)
        && data.StartsWith(Prefix, StringComparison.Ordinal);

    public static bool TryParse(string? data, out TelegramBotView view)
    {
        view = TelegramBotView.Status;
        if (string.IsNullOrWhiteSpace(data) || !data.StartsWith(Prefix, StringComparison.Ordinal))
        {
            return false;
        }

        var value = data[Prefix.Length..];
        switch (value)
        {
            case StatusValue:
                view = TelegramBotView.Status;
                return true;
            case TodayValue:
                view = TelegramBotView.Today;
                return true;
            case WeekValue:
                view = TelegramBotView.Week;
                return true;
            case ApplicationsValue:
                view = TelegramBotView.Applications;
                return true;
            default:
                return false;
        }
    }

    public static string GetToast(TelegramBotView view) => view switch
    {
        TelegramBotView.Status => "Статус обновлён.",
        TelegramBotView.Today => "Сводка за сегодня.",
        TelegramBotView.Week => "Сводка за неделю.",
        TelegramBotView.Applications => "Приложения за 7 дней.",
        _ => "Готово.",
    };
}
