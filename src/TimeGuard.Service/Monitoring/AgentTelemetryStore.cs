using TimeGuard.Core;

namespace TimeGuard.Service.Monitoring;

/// <summary>
/// Потокобезопасное хранилище последнего отчёта агента по сессии. Время получения
/// берётся из часов службы (<see cref="TimeProvider"/>), а не из запроса клиента.
/// </summary>
public sealed class AgentTelemetryStore : IAgentTelemetryStore
{
    private readonly object _sync = new();
    private readonly Dictionary<int, AgentReport> _reports = new();
    private readonly TimeProvider _timeProvider;
    private readonly TimeSpan _reportTimeout;

    public AgentTelemetryStore(AgentTelemetryOptions options, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(timeProvider);
        options.Validate();

        _timeProvider = timeProvider;
        _reportTimeout = options.ReportTimeout;
    }

    public AgentReport Record(
        int sessionId,
        string? foregroundPath,
        string? foregroundSha256,
        bool screenLocked,
        int? foregroundProcessId = null)
    {
        if (sessionId <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(sessionId), sessionId, "Идентификатор сессии должен быть положительным.");
        }

        var path = string.IsNullOrWhiteSpace(foregroundPath) ? null : foregroundPath.Trim();

        string? hash = null;
        if (!string.IsNullOrWhiteSpace(foregroundSha256))
        {
            if (!Sha256Hash.TryNormalize(foregroundSha256, out hash))
            {
                throw new FormatException(
                    $"Некорректный SHA-256: должен состоять из {Sha256Hash.HexLength} шестнадцатеричных символов.");
            }
        }

        var processId = foregroundProcessId is > 0 ? foregroundProcessId : null;
        if (path is null)
        {
            hash = null;
            processId = null;
        }

        var report = new AgentReport(
            sessionId,
            path,
            hash,
            screenLocked,
            _timeProvider.GetUtcNow(),
            processId);

        lock (_sync)
        {
            _reports[sessionId] = report;
        }

        return report;
    }

    public bool HasFreshReport(int sessionId)
    {
        if (sessionId <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(sessionId), sessionId, "Идентификатор сессии должен быть положительным.");
        }

        var now = _timeProvider.GetUtcNow();

        lock (_sync)
        {
            if (!_reports.TryGetValue(sessionId, out var report))
            {
                return false;
            }

            if (IsFresh(report, now))
            {
                return true;
            }

            _reports.Remove(sessionId);
            return false;
        }
    }

    public IReadOnlyList<AgentReport> GetFreshReports()
    {
        var now = _timeProvider.GetUtcNow();
        var fresh = new List<AgentReport>();
        List<int>? expired = null;

        lock (_sync)
        {
            foreach (var (sessionId, report) in _reports)
            {
                if (!IsFresh(report, now))
                {
                    (expired ??= []).Add(sessionId);
                    continue;
                }

                fresh.Add(report);
            }

            if (expired is not null)
            {
                foreach (var sessionId in expired)
                {
                    _reports.Remove(sessionId);
                }
            }
        }

        fresh.Sort((left, right) => left.SessionId.CompareTo(right.SessionId));
        return fresh;
    }

    private bool IsFresh(AgentReport report, DateTimeOffset now)
    {
        var age = now - report.ReceivedAt;
        return age >= TimeSpan.Zero && age <= _reportTimeout;
    }
}
