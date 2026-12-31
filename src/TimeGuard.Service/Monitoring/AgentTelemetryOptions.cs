using TimeGuard.Core;

namespace TimeGuard.Service.Monitoring;

/// <summary>
/// Параметры телеметрии агента. Таймаут по умолчанию — 15 секунд
/// (<see cref="UsageTickPlanner.DefaultAgentTimeout"/>), может быть изменён в тестах.
/// </summary>
public sealed class AgentTelemetryOptions
{
    public TimeSpan ReportTimeout { get; init; } = UsageTickPlanner.DefaultAgentTimeout;

    public void Validate()
    {
        if (ReportTimeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(ReportTimeout),
                ReportTimeout,
                "Таймаут отчёта агента должен быть положительным.");
        }
    }
}
