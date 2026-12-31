using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace TimeGuard.Service.Updates;

/// <summary>
/// Background loop for daily and manual update checks. Checks are triggered by the
/// service wake signal or by the delay until the next due time; unexpected errors are
/// logged and never stop the host.
/// </summary>
internal sealed class UpdateCheckWorker : BackgroundService
{
    private readonly UpdateCheckService _updateCheckService;
    private readonly ILogger<UpdateCheckWorker> _logger;

    public UpdateCheckWorker(
        UpdateCheckService updateCheckService,
        ILogger<UpdateCheckWorker> logger)
    {
        _updateCheckService = updateCheckService
                              ?? throw new ArgumentNullException(nameof(updateCheckService));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("Update check worker started.");
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    if (await _updateCheckService
                            .RunPendingCheckAsync(stoppingToken)
                            .ConfigureAwait(false))
                    {
                        continue;
                    }

                    var delay = _updateCheckService.GetNextAutomaticDelay();
                    if (delay is { } due && due <= TimeSpan.Zero)
                    {
                        continue;
                    }

                    await _updateCheckService
                        .WaitForWorkAsync(delay, stoppingToken)
                        .ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(
                        ex,
                        "Update check worker iteration failed: {Reason}",
                        ex.Message);
                    try
                    {
                        await Task.Delay(TimeSpan.FromSeconds(1), stoppingToken).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                    {
                        break;
                    }
                }
            }
        }
        finally
        {
            _logger.LogInformation("Update check worker stopped.");
        }
    }
}
