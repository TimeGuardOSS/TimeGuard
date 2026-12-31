namespace TimeGuard.Service.Telegram;

/// <summary>
/// Состояние дедупликации проактивных уведомлений Telegram за текущий логический день.
/// Сохраняется на диск, чтобы перезапуск службы не отправлял уже отправленные события.
/// </summary>
public sealed class TelegramNotificationState
{
    public const int CurrentVersion = 1;

    public int Version { get; set; } = CurrentVersion;

    /// <summary>Логический день, к которому относятся отметки отправки.</summary>
    public string LogicalDay { get; set; } = string.Empty;

    public List<int> SentThresholdMinutes { get; set; } = [];

    public bool LimitExhaustedSent { get; set; }

    public bool DailySummarySent { get; set; }

    public List<string> SentForbiddenPaths { get; set; } = [];

    public TelegramNotificationState Clone()
    {
        return new TelegramNotificationState
        {
            Version = Version,
            LogicalDay = LogicalDay,
            SentThresholdMinutes = SentThresholdMinutes is null ? [] : [.. SentThresholdMinutes],
            LimitExhaustedSent = LimitExhaustedSent,
            DailySummarySent = DailySummarySent,
            SentForbiddenPaths = SentForbiddenPaths is null ? [] : [.. SentForbiddenPaths],
        };
    }

    public void Validate()
    {
        if (Version != CurrentVersion)
        {
            throw new InvalidDataException(
                $"Неподдерживаемая версия состояния уведомлений Telegram: {Version} (ожидается {CurrentVersion}).");
        }

        if (LogicalDay is null)
        {
            throw new InvalidDataException("Логический день состояния уведомлений отсутствует.");
        }

        SentThresholdMinutes ??= [];
        foreach (var threshold in SentThresholdMinutes)
        {
            if (threshold is < 1 or > 1440)
            {
                throw new InvalidDataException(
                    $"Порог уведомления должен быть от 1 до 1440 минут, получено {threshold}.");
            }
        }

        SentForbiddenPaths ??= [];
        foreach (var path in SentForbiddenPaths)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                throw new InvalidDataException("Список уведомлений о запрещённых приложениях содержит пустой путь.");
            }
        }
    }

    /// <summary>Сбрасывает отметки при смене логического дня; возвращает true при сбросе.</summary>
    public bool ResetForDay(string logicalDay)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(logicalDay);
        if (string.Equals(LogicalDay, logicalDay, StringComparison.Ordinal))
        {
            return false;
        }

        LogicalDay = logicalDay;
        SentThresholdMinutes.Clear();
        LimitExhaustedSent = false;
        DailySummarySent = false;
        SentForbiddenPaths.Clear();
        return true;
    }
}
