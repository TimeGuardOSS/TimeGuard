namespace TimeGuard.Service.Monitoring;

/// <summary>
/// Кеш сведений о процессах по PID. Запись переиспользуется, только пока время
/// запуска процесса совпадает с сохранённым: это защищает от повторного
/// использования PID другим процессом. Сведения без времени запуска не кешируются.
/// </summary>
internal sealed class WindowsProcessDetailsCache
{
    public const int DefaultMaxEntries = 512;

    private readonly IWindowsProcessDetailsSource _source;
    private readonly int _maxEntries;
    private readonly object _sync = new();
    private readonly Dictionary<int, WindowsProcessDetails> _cache = new();

    public WindowsProcessDetailsCache(
        IWindowsProcessDetailsSource source,
        int maxEntries = DefaultMaxEntries)
    {
        _source = source ?? throw new ArgumentNullException(nameof(source));
        if (maxEntries <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(maxEntries),
                maxEntries,
                "Размер кеша сведений о процессах должен быть положительным.");
        }

        _maxEntries = maxEntries;
    }

    public WindowsProcessDetails GetOrResolve(int processId)
    {
        if (processId <= 0)
        {
            return new WindowsProcessDetails(null, null, null);
        }

        WindowsProcessDetails cached;
        var hasCached = false;
        lock (_sync)
        {
            hasCached = _cache.TryGetValue(processId, out cached);
        }

        if (hasCached)
        {
            var currentStartTime = _source.TryGetStartTime(processId);
            if (currentStartTime is not null && currentStartTime == cached.StartTime)
            {
                return cached;
            }

            lock (_sync)
            {
                _cache.Remove(processId);
            }
        }

        var details = _source.ResolveProcessDetails(processId);
        lock (_sync)
        {
            if (details.StartTime is null)
            {
                _cache.Remove(processId);
            }
            else
            {
                if (_cache.Count >= _maxEntries && !_cache.ContainsKey(processId))
                {
                    _cache.Clear();
                }

                _cache[processId] = details;
            }
        }

        return details;
    }

    /// <summary>Удаляет из кеша PID, которых больше нет в системе.</summary>
    public void Prune(IReadOnlySet<int> activeProcessIds)
    {
        ArgumentNullException.ThrowIfNull(activeProcessIds);

        lock (_sync)
        {
            if (_cache.Count == 0)
            {
                return;
            }

            var stale = new List<int>();
            foreach (var processId in _cache.Keys)
            {
                if (!activeProcessIds.Contains(processId))
                {
                    stale.Add(processId);
                }
            }

            foreach (var processId in stale)
            {
                _cache.Remove(processId);
            }
        }
    }
}
