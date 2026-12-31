using TimeGuard.Core;

namespace TimeGuard.Service.Telegram;

/// <summary>
/// Параметры Telegram-модуля: срок жизни заявки, частота запросов, таймаут long polling,
/// пауза backoff после ошибки и таймаут обычного HTTP-запроса. Значения по умолчанию
/// совпадают с правилами ядра; тесты могут уменьшать интервалы.
/// </summary>
public sealed class TelegramOptions
{
    public const int MinMaxRequestsPerHour = 1;
    public const int MaxMaxRequestsPerHour = 100;
    public static readonly TimeSpan DefaultLongPollTimeout = TimeSpan.FromSeconds(25);
    public static readonly TimeSpan MaxLongPollTimeout = TimeSpan.FromSeconds(60);
    public static readonly TimeSpan DefaultErrorBackoff = TimeSpan.FromSeconds(1);
    public static readonly TimeSpan DefaultMaxErrorBackoff = TimeSpan.FromSeconds(60);
    public static readonly TimeSpan DefaultRequestTimeout = TimeSpan.FromSeconds(15);
    public static readonly TimeSpan DefaultCleanupInterval = TimeSpan.FromSeconds(30);
    public static readonly TimeSpan DefaultNotificationPollInterval = TimeSpan.FromSeconds(5);

    public TimeSpan ApprovalTtl { get; init; } = ExtraTimeRequestRules.ApprovalTtl;

    public int MaxRequestsPerHour { get; init; } = ExtraTimeRequestRules.MaxRequestsPerHour;

    public TimeSpan LongPollTimeout { get; init; } = DefaultLongPollTimeout;

    public TimeSpan ErrorBackoff { get; init; } = DefaultErrorBackoff;

    /// <summary>Предельная пауза экспоненциального backoff при сетевых сбоях.</summary>
    public TimeSpan MaxErrorBackoff { get; init; } = DefaultMaxErrorBackoff;

    public TimeSpan RequestTimeout { get; init; } = DefaultRequestTimeout;

    /// <summary>Период фоновой проверки и очистки истёкших заявок.</summary>
    public TimeSpan CleanupInterval { get; init; } = DefaultCleanupInterval;

    /// <summary>Период проверки условий проактивных уведомлений Telegram.</summary>
    public TimeSpan NotificationPollInterval { get; init; } = DefaultNotificationPollInterval;

    public void Validate()
    {
        if (ApprovalTtl <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(ApprovalTtl),
                ApprovalTtl,
                "Срок жизни заявки должен быть положительным.");
        }

        if (MaxRequestsPerHour is < MinMaxRequestsPerHour or > MaxMaxRequestsPerHour)
        {
            throw new ArgumentOutOfRangeException(
                nameof(MaxRequestsPerHour),
                MaxRequestsPerHour,
                $"Лимит заявок в час должен быть в диапазоне {MinMaxRequestsPerHour}–{MaxMaxRequestsPerHour}.");
        }

        if (LongPollTimeout <= TimeSpan.Zero || LongPollTimeout > MaxLongPollTimeout)
        {
            throw new ArgumentOutOfRangeException(
                nameof(LongPollTimeout),
                LongPollTimeout,
                $"Таймаут long polling должен быть положительным и не превышать {MaxLongPollTimeout.TotalSeconds} секунд.");
        }

        if (ErrorBackoff <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(ErrorBackoff),
                ErrorBackoff,
                "Пауза backoff после ошибки должна быть положительной.");
        }

        if (MaxErrorBackoff <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(MaxErrorBackoff),
                MaxErrorBackoff,
                "Предельная пауза backoff должна быть положительной.");
        }

        if (ErrorBackoff > MaxErrorBackoff)
        {
            throw new ArgumentOutOfRangeException(
                nameof(ErrorBackoff),
                ErrorBackoff,
                "Начальная пауза backoff не может превышать предельную.");
        }

        if (RequestTimeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(RequestTimeout),
                RequestTimeout,
                "Таймаут HTTP-запроса к Telegram должен быть положительным.");
        }

        if (CleanupInterval <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(CleanupInterval),
                CleanupInterval,
                "Период фоновой очистки заявок должен быть положительным.");
        }

        if (NotificationPollInterval <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(NotificationPollInterval),
                NotificationPollInterval,
                "Период проверки уведомлений Telegram должен быть положительным.");
        }
    }
}
