namespace TimeGuard.Service.Scheduling;

/// <summary>
/// Расчёт интервала между соседними тиками с ограничением максимально списываемым
/// интервалом. Потокобезопасно хранит время последнего тика и не даёт отрицательным
/// скачкам часов увеличить расход.
/// </summary>
internal sealed class TickTimingTracker
{
    private readonly SchedulingOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly object _sync = new();
    private DateTimeOffset? _lastTickUtc;

    public TickTimingTracker(SchedulingOptions options, TimeProvider timeProvider)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        _options.Validate();
    }

    public TickTiming ObserveNextTick()
    {
        lock (_sync)
        {
            var nowUtc = _timeProvider.GetUtcNow();
            var elapsed = _lastTickUtc.HasValue ? nowUtc - _lastTickUtc.Value : TimeSpan.Zero;
            _lastTickUtc = nowUtc;

            if (elapsed <= TimeSpan.Zero)
            {
                elapsed = TimeSpan.Zero;
            }
            else if (elapsed > _options.MaxConsumeInterval)
            {
                elapsed = _options.MaxConsumeInterval;
            }

            return new TickTiming(nowUtc, elapsed);
        }
    }
}

internal sealed record TickTiming(DateTimeOffset NowUtc, TimeSpan Elapsed);
