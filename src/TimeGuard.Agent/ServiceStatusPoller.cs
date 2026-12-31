using TimeGuard.Core;
using TimeGuard.Ipc.Contracts;

namespace TimeGuard.Agent;

/// <summary>
/// Опрашивает статус службы по заданному интервалу и передаёт снимок учёта
/// в <see cref="WarningTracker"/>. Ошибка транспорта или некорректный снимок
/// возвращаются в результате и не останавливают цикл.
/// </summary>
public sealed class ServiceStatusPoller
{
    private readonly IAgentServiceClient _service;
    private readonly WarningTracker _warningTracker;
    private readonly TimeProvider _timeProvider;
    private readonly IntervalSchedule _schedule;

    public ServiceStatusPoller(
        IAgentServiceClient service,
        WarningTracker? warningTracker = null,
        AgentOptions? options = null,
        TimeProvider? timeProvider = null)
    {
        _service = service ?? throw new ArgumentNullException(nameof(service));
        var resolvedOptions = options ?? new AgentOptions();
        resolvedOptions.Validate();
        _warningTracker = warningTracker ?? new WarningTracker();
        _timeProvider = timeProvider ?? TimeProvider.System;
        _schedule = new IntervalSchedule(resolvedOptions.StatusPollInterval);
    }

    public async Task<AgentStatusPollResult> TickAsync(CancellationToken cancellationToken = default)
    {
        var now = _timeProvider.GetUtcNow();
        if (!_schedule.TryBegin(now))
        {
            return new AgentStatusPollResult(false, null, null, [], null);
        }

        IpcResponse? response;
        try
        {
            response = await _service.GetStatusSummaryAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new AgentStatusPollResult(true, null, null, [], ex);
        }

        if (response is null)
        {
            return new AgentStatusPollResult(
                true,
                null,
                null,
                [],
                new InvalidOperationException("Служба вернула пустой IPC-ответ на запрос статуса."));
        }

        if (!response.Success)
        {
            return new AgentStatusPollResult(true, response, null, [], null);
        }

        var status = response.StatusSummary;
        if (status is null)
        {
            return new AgentStatusPollResult(
                true,
                response,
                null,
                [],
                new InvalidDataException("Успешный ответ службы не содержит снимка статуса."));
        }

        if (!LogicalDay.TryParseKey(status.Accounting.LogicalDay, out var logicalDay))
        {
            return new AgentStatusPollResult(
                true,
                response,
                status,
                [],
                new InvalidDataException(
                    $"Служба вернула некорректный логический день «{status.Accounting.LogicalDay}»."));
        }

        IReadOnlyList<UsageWarning> warnings;
        try
        {
            warnings = _warningTracker.Update(
                logicalDay,
                status.Accounting.LimitMs,
                status.Accounting.RemainingMs,
                status.Accounting.IsExhausted,
                status.WarningThresholdMinutes ?? []);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidDataException)
        {
            return new AgentStatusPollResult(true, response, status, [], ex);
        }

        return new AgentStatusPollResult(true, response, status, warnings, null);
    }
}
