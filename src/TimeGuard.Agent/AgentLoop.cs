namespace TimeGuard.Agent;

/// <summary>
/// Цикл агента: периодически отправляет телеметрию и опрашивает статус службы
/// с независимыми интервалами из <see cref="AgentOptions"/>. Не содержит WPF
/// и Windows API; таймер основан на <see cref="TimeProvider"/>, поэтому цикл
/// проверяется с fake-часами.
/// </summary>
public sealed class AgentLoop
{
    private readonly AgentTelemetryPublisher _telemetryPublisher;
    private readonly ServiceStatusPoller _statusPoller;
    private readonly TimeProvider _timeProvider;
    private readonly TimeSpan _tickInterval;

    public AgentLoop(
        IAgentServiceClient service,
        IForegroundApplicationSource foregroundApplications,
        IScreenLockSource screenLock,
        AgentOptions? options = null,
        TimeProvider? timeProvider = null,
        WarningTracker? warningTracker = null)
    {
        ArgumentNullException.ThrowIfNull(service);
        ArgumentNullException.ThrowIfNull(foregroundApplications);
        ArgumentNullException.ThrowIfNull(screenLock);

        var resolvedOptions = options ?? new AgentOptions();
        resolvedOptions.Validate();
        _timeProvider = timeProvider ?? TimeProvider.System;
        _telemetryPublisher = new AgentTelemetryPublisher(
            service,
            foregroundApplications,
            screenLock,
            resolvedOptions,
            _timeProvider);
        _statusPoller = new ServiceStatusPoller(
            service,
            warningTracker,
            resolvedOptions,
            _timeProvider);
        _tickInterval = resolvedOptions.TelemetryInterval <= resolvedOptions.StatusPollInterval
            ? resolvedOptions.TelemetryInterval
            : resolvedOptions.StatusPollInterval;
    }

    /// <summary>Один шаг цикла: телеметрия и опрос статуса, если подошёл их интервал.</summary>
    public async Task<AgentTickResult> TickAsync(CancellationToken cancellationToken = default)
    {
        var telemetry = await _telemetryPublisher.TickAsync(cancellationToken).ConfigureAwait(false);
        var status = await _statusPoller.TickAsync(cancellationToken).ConfigureAwait(false);
        return new AgentTickResult(telemetry, status);
    }

    /// <summary>
    /// Запускает цикл с шагом по наименьшему из интервалов до отмены токена.
    /// Результат каждого шага можно передать обработчику (будущий трей/окна WPF).
    /// </summary>
    public async Task RunAsync(
        Func<AgentTickResult, Task>? onTick = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var result = await TickAsync(cancellationToken).ConfigureAwait(false);
                if (onTick is not null)
                {
                    await onTick(result).ConfigureAwait(false);
                }

                await Task.Delay(_tickInterval, _timeProvider, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Штатная остановка цикла агента.
        }
    }
}
