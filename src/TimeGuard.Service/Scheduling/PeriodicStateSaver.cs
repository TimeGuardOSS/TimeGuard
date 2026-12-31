using Microsoft.Extensions.Logging;
using TimeGuard.Service.Runtime;

namespace TimeGuard.Service.Scheduling;

/// <summary>
/// Периодическое сохранение изменённого состояния учёта: раз в
/// <see cref="SchedulingOptions.StateSaveInterval"/> вызывает
/// <see cref="RuntimeState.SaveIfDirty"/>, фиксирует время попытки и при ошибке
/// оставляет изменения в памяти для повторной попытки на следующем интервале.
/// </summary>
internal sealed class PeriodicStateSaver
{
    private readonly RuntimeState _runtimeState;
    private readonly SchedulingOptions _options;
    private readonly ILogger _logger;
    private readonly object _sync = new();
    private DateTimeOffset? _lastAttemptUtc;

    public PeriodicStateSaver(
        RuntimeState runtimeState,
        SchedulingOptions options,
        ILogger logger)
    {
        _runtimeState = runtimeState ?? throw new ArgumentNullException(nameof(runtimeState));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public void SaveIfDue(DateTimeOffset nowUtc)
    {
        bool saveDue;
        lock (_sync)
        {
            var sinceLastAttempt = _lastAttemptUtc.HasValue
                ? nowUtc - _lastAttemptUtc.Value
                : TimeSpan.MaxValue;
            saveDue = sinceLastAttempt < TimeSpan.Zero
                      || sinceLastAttempt >= _options.StateSaveInterval;
            if (!saveDue)
            {
                return;
            }

            _lastAttemptUtc = nowUtc;
        }

        try
        {
            if (_runtimeState.SaveIfDirty())
            {
                _logger.LogDebug("Изменённое состояние учёта сохранено в state.json.");
            }
        }
        catch (Exception ex)
        {
            // Изменения остаются в памяти и будут повторно записаны на следующем
            // интервале сохранения; сбой записи не должен ронять тик и принуждение.
            _logger.LogError(
                ex,
                "Не удалось сохранить состояние учёта в state.json; повторная попытка через {Interval}.",
                _options.StateSaveInterval);
        }
    }
}
