using TimeGuard.Ipc.Contracts;

namespace TimeGuard.Agent;

/// <summary>
/// Отправляет телеметрию агента по заданному интервалу: передний план, SHA-256
/// и блокировка экрана. Отправка выполняется и без переднего приложения; ошибка
/// одного шага возвращается в результате и не останавливает цикл.
/// </summary>
public sealed class AgentTelemetryPublisher
{
    private readonly IAgentServiceClient _service;
    private readonly AgentTelemetryCollector _collector;
    private readonly TimeProvider _timeProvider;
    private readonly IntervalSchedule _schedule;

    public AgentTelemetryPublisher(
        IAgentServiceClient service,
        IForegroundApplicationSource foregroundApplications,
        IScreenLockSource screenLock,
        AgentOptions? options = null,
        TimeProvider? timeProvider = null)
    {
        _service = service ?? throw new ArgumentNullException(nameof(service));
        var resolvedOptions = options ?? new AgentOptions();
        resolvedOptions.Validate();
        _collector = new AgentTelemetryCollector(foregroundApplications, screenLock);
        _timeProvider = timeProvider ?? TimeProvider.System;
        _schedule = new IntervalSchedule(resolvedOptions.TelemetryInterval);
    }

    public async Task<AgentTelemetrySendResult> TickAsync(CancellationToken cancellationToken = default)
    {
        var now = _timeProvider.GetUtcNow();
        if (!_schedule.TryBegin(now))
        {
            return new AgentTelemetrySendResult(false, null, null);
        }

        AgentTelemetryRequest request;
        try
        {
            request = _collector.Capture();
        }
        catch (Exception ex)
        {
            return new AgentTelemetrySendResult(true, null, ex);
        }

        try
        {
            var response = await _service.SendTelemetryAsync(request, cancellationToken).ConfigureAwait(false);
            if (response is null)
            {
                return new AgentTelemetrySendResult(
                    true,
                    null,
                    new InvalidOperationException("Служба вернула пустой IPC-ответ на телеметрию."));
            }

            return new AgentTelemetrySendResult(true, response, null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new AgentTelemetrySendResult(true, null, ex);
        }
    }
}
