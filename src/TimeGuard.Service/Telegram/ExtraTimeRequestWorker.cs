using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using TimeGuard.Service.Logging;

namespace TimeGuard.Service.Telegram;

/// <summary>
/// Фоновая очистка заявок на дополнительное время: периодически помечает истёкшие
/// ожидающие заявки, редактирует их сообщения в Telegram и удаляет старые записи.
/// Ошибки не останавливают цикл и не засоряют журнал.
/// </summary>
internal sealed class ExtraTimeRequestWorker : BackgroundService
{
    private readonly IExtraTimeRequestService _requestService;
    private readonly TelegramOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<ExtraTimeRequestWorker> _logger;
    private readonly LogThrottle _logThrottle;

    public ExtraTimeRequestWorker(
        IExtraTimeRequestService requestService,
        TelegramOptions options,
        TimeProvider timeProvider,
        ILogger<ExtraTimeRequestWorker> logger)
    {
        _requestService = requestService ?? throw new ArgumentNullException(nameof(requestService));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));

        _options.Validate();
        _logThrottle = new LogThrottle(timeProvider: timeProvider);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("Фоновая очистка заявок на дополнительное время запущена.");
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await _requestService.RunMaintenanceAsync(stoppingToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    LogThrottled(
                        "maintenance-error",
                        "Ошибка фоновой очистки заявок на дополнительное время: {Reason}",
                        ex.Message);
                }

                try
                {
                    await Task.Delay(_options.CleanupInterval, _timeProvider, stoppingToken)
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
            _logger.LogInformation("Фоновая очистка заявок на дополнительное время остановлена.");
        }
    }

    private void LogThrottled(string key, string message, string reason)
    {
        if (!_logThrottle.ShouldLog(key))
        {
            return;
        }

        _logger.LogWarning(message, reason);
    }
}
