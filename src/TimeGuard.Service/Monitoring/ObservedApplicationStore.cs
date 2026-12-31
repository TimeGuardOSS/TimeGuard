using TimeGuard.Core;

namespace TimeGuard.Service.Monitoring;

/// <summary>
/// Потокобезопасное хранилище последних наблюдений приложений. Пути нормализуются
/// по текущему SystemRoot, чтобы один исполняемый файл не дублировался из-за
/// регистра и разделителей; срок хранения совпадает с историей расхода.
/// </summary>
public sealed class ObservedApplicationStore : IObservedApplicationStore
{
    private readonly object _sync = new();
    private readonly Dictionary<string, ObservedApplication> _items = new(StringComparer.Ordinal);

    public void Observe(
        MonitoringSnapshot snapshot,
        string systemRoot,
        DateTimeOffset observedAt,
        ProcessStatusResolver? resolver = null)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentException.ThrowIfNullOrWhiteSpace(systemRoot);

        var current = new Dictionary<string, CurrentObservation>(StringComparer.Ordinal);
        foreach (var process in snapshot.Processes)
        {
            if (process is null)
            {
                continue;
            }

            var path = NormalizePath(process.ExecutablePath, systemRoot);
            if (path is null)
            {
                continue;
            }

            var observation = GetOrCreate(current, path);
            observation.ApplyHash(NormalizeHash(process.Sha256));
            observation.ProcessInstances++;
            var inheritedFrom = resolver?.Resolve(process).InheritedFromPath;
            if (inheritedFrom is null)
            {
                observation.NonInheritedInstances++;
            }
            else
            {
                observation.InheritedSources.Add(inheritedFrom);
            }
        }

        foreach (var report in snapshot.AgentReports)
        {
            if (report is null)
            {
                continue;
            }

            var path = NormalizePath(report.ForegroundPath, systemRoot);
            if (path is null)
            {
                continue;
            }

            var hash = NormalizeHash(report.ForegroundSha256);
            if (current.TryGetValue(path, out var existing))
            {
                existing.ApplyHash(hash);
                continue;
            }

            // Передний план без записи в снимке процессов не доказывает наследование.
            var observation = GetOrCreate(current, path);
            observation.ApplyHash(hash);
            observation.NonInheritedInstances++;
        }

        lock (_sync)
        {
            foreach (var path in _items.Keys.ToArray())
            {
                _items[path] = _items[path] with { IsRunning = false, InheritedFromPath = null };
            }

            foreach (var observation in current.Values)
            {
                var inheritedFrom = observation.ProcessInstances > 0
                                    && observation.NonInheritedInstances == 0
                                    && observation.InheritedSources.Count == 1
                    ? observation.InheritedSources.First()
                    : null;
                if (_items.TryGetValue(observation.Path, out var item))
                {
                    var lastSeen = observedAt > item.LastSeenUtc ? observedAt : item.LastSeenUtc;
                    _items[observation.Path] = new ObservedApplication(
                        observation.Path,
                        observation.Hash ?? item.Sha256,
                        IsRunning: true,
                        lastSeen,
                        inheritedFrom);
                }
                else
                {
                    _items[observation.Path] = new ObservedApplication(
                        observation.Path,
                        observation.Hash,
                        IsRunning: true,
                        observedAt,
                        inheritedFrom);
                }
            }

            var cutoff = observedAt - TimeSpan.FromDays(UsageHistory.RetentionDays);
            foreach (var path in _items
                         .Where(pair => !pair.Value.IsRunning && pair.Value.LastSeenUtc < cutoff)
                         .Select(pair => pair.Key)
                         .ToArray())
            {
                _items.Remove(path);
            }
        }
    }

    public IReadOnlyList<ObservedApplication> GetSnapshot()
    {
        lock (_sync)
        {
            return _items.Values
                .OrderByDescending(item => item.LastSeenUtc)
                .ThenBy(item => item.Path, StringComparer.Ordinal)
                .ToList();
        }
    }

    private static CurrentObservation GetOrCreate(
        Dictionary<string, CurrentObservation> current,
        string path)
    {
        if (!current.TryGetValue(path, out var observation))
        {
            observation = new CurrentObservation(path);
            current[path] = observation;
        }

        return observation;
    }

    private static string? NormalizePath(string? rawPath, string systemRoot)
    {
        if (string.IsNullOrWhiteSpace(rawPath))
        {
            return null;
        }

        try
        {
            return PathNormalizer.Normalize(rawPath, systemRoot);
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException)
        {
            return null;
        }
    }

    private static string? NormalizeHash(string? rawHash) =>
        !string.IsNullOrWhiteSpace(rawHash) && Sha256Hash.TryNormalize(rawHash, out var normalized)
            ? normalized
            : null;

    private sealed class CurrentObservation
    {
        public CurrentObservation(string path)
        {
            Path = path;
        }

        public string Path { get; }

        public string? Hash { get; private set; }

        public int ProcessInstances { get; set; }

        public int NonInheritedInstances { get; set; }

        public HashSet<string> InheritedSources { get; } = new(StringComparer.Ordinal);

        public void ApplyHash(string? hash)
        {
            Hash = hash ?? Hash;
        }
    }
}
