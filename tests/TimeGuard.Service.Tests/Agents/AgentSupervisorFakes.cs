using TimeGuard.Core;
using TimeGuard.Service.Agents;
using TimeGuard.Service.Monitoring;

namespace TimeGuard.Service.Tests.Agents;

internal sealed class SupervisorTimeProvider : TimeProvider
{
    public DateTimeOffset UtcNow { get; set; } = new(2026, 12, 26, 10, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() => UtcNow;

    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
}

internal sealed class FakeAgentProcessLauncher : IAgentProcessLauncher
{
    public Func<int, string, (bool Success, int ErrorCode)>? Handler { get; set; }

    public List<(int SessionId, string ExecutablePath)> Requests { get; } = [];

    public bool TryLaunch(int sessionId, string executablePath, out int errorCode)
    {
        Requests.Add((sessionId, executablePath));
        if (Handler is null)
        {
            errorCode = 0;
            return true;
        }

        var result = Handler(sessionId, executablePath);
        errorCode = result.ErrorCode;
        return result.Success;
    }
}

internal sealed class FakeAgentTelemetryStore : IAgentTelemetryStore
{
    public HashSet<int> FreshSessions { get; } = [];

    public Func<int, bool>? FreshHandler { get; set; }

    public List<int> Requests { get; } = [];

    public bool HasFreshReport(int sessionId)
    {
        Requests.Add(sessionId);
        return FreshHandler?.Invoke(sessionId) ?? FreshSessions.Contains(sessionId);
    }

    public AgentReport Record(
        int sessionId,
        string? foregroundPath,
        string? foregroundSha256,
        bool screenLocked,
        int? foregroundProcessId = null)
    {
        FreshSessions.Add(sessionId);
        return new AgentReport(
            sessionId,
            foregroundPath,
            foregroundSha256,
            screenLocked,
            DateTimeOffset.UtcNow,
            foregroundProcessId);
    }

    public IReadOnlyList<AgentReport> GetFreshReports() => [];
}
