namespace TimeGuard.Service.Telegram;

/// <summary>
/// Настройки проактивных уведомлений Telegram: какие события включены, пороги
/// остатка в минутах и локальное время вечерней сводки.
/// </summary>
public sealed record TelegramNotificationSettings(
    bool NotifyThresholds,
    IReadOnlyList<int> ThresholdMinutes,
    bool NotifyLimitExhausted,
    bool NotifyDailySummary,
    int DailySummaryHour,
    int DailySummaryMinute,
    bool NotifyForbiddenLaunch);
