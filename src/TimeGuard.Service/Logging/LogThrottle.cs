namespace TimeGuard.Service.Logging;

/// <summary>
/// Ограничитель повторяющихся записей журнала по ключу: пропускает не более одной
/// записи за интервал. Потокобезопасен; при откате часов запись не подавляется.
/// </summary>
internal sealed class LogThrottle
{
    public static readonly TimeSpan DefaultInterval = TimeSpan.FromMinutes(1);

    private const int MaxKeys = 256;

    private readonly object _sync = new();
    private readonly Dictionary<string, DateTimeOffset> _lastLogged = new(StringComparer.Ordinal);
    private readonly TimeSpan _interval;
    private readonly TimeProvider _timeProvider;

    public LogThrottle(TimeSpan? interval = null, TimeProvider? timeProvider = null)
    {
        _interval = interval ?? DefaultInterval;
        if (_interval <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(interval),
                _interval,
                "Интервал подавления повторяющихся записей должен быть положительным.");
        }

        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public bool ShouldLog(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);

        var now = _timeProvider.GetUtcNow();
        lock (_sync)
        {
            if (_lastLogged.TryGetValue(key, out var last))
            {
                var elapsed = now - last;
                if (elapsed >= TimeSpan.Zero && elapsed < _interval)
                {
                    return false;
                }
            }

            if (_lastLogged.Count >= MaxKeys)
            {
                PruneExpired(now);
            }

            _lastLogged[key] = now;
            return true;
        }
    }

    private void PruneExpired(DateTimeOffset now)
    {
        var expired = new List<string>();
        foreach (var (key, last) in _lastLogged)
        {
            var elapsed = now - last;
            if (elapsed < TimeSpan.Zero || elapsed >= _interval)
            {
                expired.Add(key);
            }
        }

        foreach (var key in expired)
        {
            _lastLogged.Remove(key);
        }
    }
}
