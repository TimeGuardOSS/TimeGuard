namespace TimeGuard.Ipc.Contracts;

/// <summary>
/// Сохранить настройки проактивных уведомлений Telegram. Доступно администратору или по PIN.
/// </summary>
public sealed record SetTelegramNotificationSettingsRequest : PinProtectedRequest
{
    public bool NotifyThresholds { get; init; } = true;

    public List<int> NotificationThresholdMinutes { get; init; } = [10, 5, 1];

    public bool NotifyLimitExhausted { get; init; } = true;

    public bool NotifyDailySummary { get; init; } = true;

    public int DailySummaryHour { get; init; } = 21;

    public int DailySummaryMinute { get; init; }

    public bool NotifyForbiddenLaunch { get; init; }
}
