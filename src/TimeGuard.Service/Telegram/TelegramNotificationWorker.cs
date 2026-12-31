using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using TimeGuard.Service.Logging;

namespace TimeGuard.Service.Telegram;

/// <summary>
/// Фоновая отправка проактивных уведомлений Telegram. Периодичность задаётся
/// <see cref="TelegramOptions.NotificationPollInterval"/>; ошибки одного шага
/// логируются с ограничением частоты и не останавливают цикл.
/// </summary>
internal sealed class TelegramNotificationWorker : BackgroundService
{
    private readonly TelegramNotificationService _notificationService;
    private readonly TelegramOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<TelegramNotificationWorker> _logger;
    private readonly LogThrottle _logThrottle;

    public TelegramNotificationWorker(
        TelegramNotificationService notificationService,
        TelegramOptions options,
        TimeProvider timeProvider,
        ILogger<TelegramNotificationWorker> logger)
    {
        _notificationService = notificationService ?? throw new ArgumentNullException(nameof(notificationService));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));

        _options.Validate();
        _logThrottle = new LogThrottle(timeProvider: timeProvider);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("Фоновые уведомления Telegram запущены.");
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await _notificationService.ProcessAsync(stoppingToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    if (_logThrottle.ShouldLog("notification-loop-error"))
                    {
                        _logger.LogWarning(
                            "Ошибка цикла уведомлений Telegram: {Reason}",
                            ex.Message);
                    }
                }

                try
                {
                    await Task.Delay(_options.NotificationPollInterval, _timeProvider, stoppingToken)
                        .ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
            }
        }
        finally
        {
            _logger.LogInformation("Фоновые уведомления Telegram остановлены.");
        }
    }
}
