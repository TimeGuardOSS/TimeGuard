namespace TimeGuard.Agent;

/// <summary>
/// Параметры тестируемой логики агента. Интервалы задаются данными и проверяются
/// при создании компонентов; по умолчанию телеметрия отправляется раз в 5 секунд,
/// статус опрашивается раз в 10 секунд.
/// </summary>
public sealed class AgentOptions
{
    public static readonly TimeSpan DefaultTelemetryInterval = TimeSpan.FromSeconds(5);
    public static readonly TimeSpan DefaultStatusPollInterval = TimeSpan.FromSeconds(10);

    public TimeSpan TelemetryInterval { get; init; } = DefaultTelemetryInterval;

    public TimeSpan StatusPollInterval { get; init; } = DefaultStatusPollInterval;

    public void Validate()
    {
        if (TelemetryInterval <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(TelemetryInterval),
                TelemetryInterval,
                "Интервал отправки телеметрии должен быть положительным.");
        }

        if (StatusPollInterval <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(StatusPollInterval),
                StatusPollInterval,
                "Интервал опроса статуса службы должен быть положительным.");
        }
    }
}
