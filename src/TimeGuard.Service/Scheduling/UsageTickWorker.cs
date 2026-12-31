using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace TimeGuard.Service.Scheduling;

/// <summary>
/// Фоновая служба периодического тика: раз в <see cref="SchedulingOptions.TickInterval"/>
/// вызывает <see cref="UsageTickProcessor.Tick"/>. Ошибка одного тика логируется и не
/// останавливает службу. Ожидание реализовано через <see cref="TimeProvider"/>.
/// </summary>
internal sealed class UsageTickWorker : BackgroundService
{
    private readonly UsageTickProcessor _processor;
    private readonly SchedulingOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<UsageTickWorker> _logger;

    public UsageTickWorker(
        UsageTickProcessor processor,
        SchedulingOptions options,
        TimeProvider timeProvider,
        ILogger<UsageTickWorker> logger)
    {
        _processor = processor ?? throw new ArgumentNullException(nameof(processor));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));

        _options.Validate();
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation(
            "Слежение запущено: интервал тика {TickInterval}, максимальный списываемый интервал " +
            "{MaxConsumeInterval}, интервал сохранения состояния {StateSaveInterval}.",
            _options.TickInterval,
            _options.MaxConsumeInterval,
            _options.StateSaveInterval);

        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await Task.Delay(_options.TickInterval, _timeProvider, stoppingToken)
                        .ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }

                try
                {
                    _processor.Tick();
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _logger.LogError(ex, "Ошибка на тике мониторинга и принуждения.");
                }
            }
        }
        finally
        {
            _logger.LogInformation("Слежение остановлено.");
        }
    }
}
