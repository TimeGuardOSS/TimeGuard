using TimeGuard.Core;
using TimeGuard.Ipc.Contracts;
using TimeGuard.Service.Agents;
using TimeGuard.Service.Configuration;
using TimeGuard.Service.Monitoring;
using TimeGuard.Service.Runtime;

namespace TimeGuard.Service.Ipc;

/// <summary>
/// Собирает список недавних и наблюдаемых приложений: расход за сегодня и сохранённую
/// историю логических дней, свежие отчёты агента и наблюдения мониторинга. Собственный
/// статус определяется текущими правилами, эффективный — с учётом наследования
/// от родительского приложения по актуальным правилам.
/// </summary>
public sealed class IpcApplicationsProvider : IIpcApplicationsProvider
{
    private readonly ISettingsService _settingsService;
    private readonly IRuntimeState _runtimeState;
    private readonly IAgentTelemetryStore _agentTelemetryStore;
    private readonly IObservedApplicationStore _observedApplications;
    private readonly string[] _protectedApplicationPaths;

    public IpcApplicationsProvider(
        ISettingsService settingsService,
        IRuntimeState runtimeState,
        IAgentTelemetryStore agentTelemetryStore,
        IObservedApplicationStore observedApplications,
        AgentOptions? agentOptions = null)
    {
        _settingsService = settingsService ?? throw new ArgumentNullException(nameof(settingsService));
        _runtimeState = runtimeState ?? throw new ArgumentNullException(nameof(runtimeState));
        _agentTelemetryStore = agentTelemetryStore
                               ?? throw new ArgumentNullException(nameof(agentTelemetryStore));
        _observedApplications = observedApplications
                                ?? throw new ArgumentNullException(nameof(observedApplications));
        _protectedApplicationPaths = [];

        if (agentOptions is not null)
        {
            agentOptions.Validate();
            _protectedApplicationPaths = [agentOptions.ExecutablePath];
        }
    }

    public IpcApplicationsSnapshot Build()
    {
        var settings = _settingsService.GetSnapshot();
        var matcher = new AppRuleMatcher(
            settings.AppRules,
            settings.SystemRoot,
            _protectedApplicationPaths);
        var candidates = new Dictionary<string, Candidate>(StringComparer.Ordinal);

        string? Touch(string? rawPath, string? rawHash, bool? running, DateTimeOffset? lastSeen)
        {
            if (string.IsNullOrWhiteSpace(rawPath))
            {
                return null;
            }

            string path;
            try
            {
                path = PathNormalizer.Normalize(rawPath, settings.SystemRoot);
            }
            catch (Exception ex) when (ex is ArgumentException or FormatException)
            {
                return null;
            }

            string? hash = null;
            if (!string.IsNullOrWhiteSpace(rawHash) && Sha256Hash.TryNormalize(rawHash, out var normalized))
            {
                hash = normalized;
            }

            if (!candidates.TryGetValue(path, out var candidate))
            {
                candidate = new Candidate(path);
                candidates[path] = candidate;
            }

            candidate.Sha256 = hash ?? candidate.Sha256;
            if (running.HasValue)
            {
                candidate.IsRunning = running.Value;
            }

            if (lastSeen.HasValue && (candidate.LastSeenUtc is null || lastSeen.Value > candidate.LastSeenUtc.Value))
            {
                candidate.LastSeenUtc = lastSeen.Value;
            }

            return path;
        }

        // Текущий день и сохранённая история: приложение могло расходовать время,
        // даже если сейчас не запущено и уже не попадает в отчёты агента.
        var statistics = _runtimeState.GetUsageStatistics(UsageHistory.RetentionDays + 1);
        foreach (var day in statistics.Days)
        {
            foreach (var path in day.SpentByAppMs.Keys)
            {
                Touch(path, null, null, null);
            }
        }

        foreach (var observed in _observedApplications.GetSnapshot())
        {
            var observedPath = Touch(
                observed.Path,
                observed.Sha256,
                observed.IsRunning,
                observed.LastSeenUtc);
            if (observedPath is not null && candidates.TryGetValue(observedPath, out var observedCandidate))
            {
                observedCandidate.InheritedFromPath = observed.IsRunning
                    ? observed.InheritedFromPath
                    : null;
            }
        }

        foreach (var report in _agentTelemetryStore.GetFreshReports())
        {
            Touch(report.ForegroundPath, report.ForegroundSha256, running: true, report.ReceivedAt);
        }

        // Пользовательское правило по пути должно оставаться видимым и управляемым,
        // даже если приложение ещё не запускалось и не попало в статистику/наблюдения.
        // Системные правила по умолчанию показываются отдельным списком в настройках.
        var defaultRulePaths = new HashSet<string>(
            DefaultAppRules.Create(settings.SystemRoot)
                .Select(rule => rule.Path!)
                .Where(path => !string.IsNullOrWhiteSpace(path)),
            StringComparer.OrdinalIgnoreCase);
        foreach (var rule in settings.AppRules)
        {
            if (!string.IsNullOrWhiteSpace(rule.Path) && !defaultRulePaths.Contains(rule.Path))
            {
                Touch(rule.Path, null, null, null);
            }
        }

        var resolver = matcher.CreateResolver([]);
        var items = new List<IpcApplicationSnapshot>(candidates.Count);
        foreach (var candidate in candidates.Values
                     .OrderByDescending(item => item.LastSeenUtc.HasValue)
                     .ThenByDescending(item => item.LastSeenUtc)
                     .ThenBy(item => item.Path, StringComparer.Ordinal))
        {
            var own = resolver.DescribeOwnRule(candidate.Path, candidate.Sha256);
            var effective = new ResolvedProcessStatus(own.Status);
            if (candidate.IsRunning
                && candidate.InheritedFromPath is { } sourcePath
                && candidates.TryGetValue(sourcePath, out var source)
                && source.IsRunning)
            {
                effective = resolver.ResolveInheritedFrom(
                    candidate.Path,
                    candidate.Sha256,
                    sourcePath,
                    source.Sha256);
            }

            items.Add(new IpcApplicationSnapshot
            {
                Path = candidate.Path,
                Sha256 = candidate.Sha256,
                Status = own.Status,
                EffectiveStatus = effective.Status,
                HasOwnRule = own.HasExplicitRule,
                ChildInheritance = own.ChildInheritance,
                InheritedFromPath = effective.InheritedFromPath,
                IsRunning = candidate.IsRunning,
                LastSeenUtc = candidate.LastSeenUtc,
            });
        }

        return new IpcApplicationsSnapshot
        {
            Items = items,
        };
    }

    private sealed class Candidate
    {
        public Candidate(string path)
        {
            Path = path;
        }

        public string Path { get; }

        public string? Sha256 { get; set; }

        public bool IsRunning { get; set; }

        public DateTimeOffset? LastSeenUtc { get; set; }

        public string? InheritedFromPath { get; set; }
    }
}
