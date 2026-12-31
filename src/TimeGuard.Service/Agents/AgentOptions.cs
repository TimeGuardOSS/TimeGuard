using TimeGuard.Core;

namespace TimeGuard.Service.Agents;

/// <summary>
/// Параметры супервизора агента: абсолютный путь к исполняемому файлу TimeGuard.App.exe,
/// интервал проверки сессий ребёнка, задержка перед повторным запуском после
/// завершения или ошибки запуска и таймаут подтверждения живости агента. Значения
/// по умолчанию используются в службе; проверяются при сборке хоста и при создании
/// супервизора.
/// </summary>
public sealed class AgentOptions
{
    public static readonly TimeSpan DefaultCheckInterval = TimeSpan.FromSeconds(5);
    public static readonly TimeSpan DefaultRestartDelay = TimeSpan.FromSeconds(5);
    public static readonly TimeSpan DefaultHealthTimeout = TimeSpan.FromSeconds(30);
    public static readonly TimeSpan MaxCheckInterval = TimeSpan.FromHours(1);
    public static readonly TimeSpan MaxRestartDelay = TimeSpan.FromHours(1);
    public static readonly TimeSpan MaxHealthTimeout = TimeSpan.FromHours(1);

    public string ExecutablePath { get; init; } =
        Path.Combine(AppContext.BaseDirectory, "TimeGuard.App.exe");

    public TimeSpan CheckInterval { get; init; } = DefaultCheckInterval;

    public TimeSpan RestartDelay { get; init; } = DefaultRestartDelay;

    public TimeSpan HealthTimeout { get; init; } = DefaultHealthTimeout;

    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(ExecutablePath))
        {
            throw new ArgumentException(
                "Путь к исполняемому файлу агента не может быть пустым.",
                nameof(ExecutablePath));
        }

        if (ExecutablePath.IndexOfAny(['"', '\r', '\n']) >= 0)
        {
            throw new ArgumentException(
                "Путь к исполняемому файлу агента содержит недопустимые символы.",
                nameof(ExecutablePath));
        }

        try
        {
            PathNormalizer.Normalize(ExecutablePath);
        }
        catch (ArgumentException ex)
        {
            throw new ArgumentException(
                "Путь к исполняемому файлу агента должен быть абсолютным путём Windows.",
                nameof(ExecutablePath),
                ex);
        }

        if (CheckInterval <= TimeSpan.Zero || CheckInterval > MaxCheckInterval)
        {
            throw new ArgumentOutOfRangeException(
                nameof(CheckInterval),
                CheckInterval,
                $"Интервал проверки агента должен быть положительным и не превышать {MaxCheckInterval.TotalHours:0} ч.");
        }

        if (RestartDelay <= TimeSpan.Zero || RestartDelay > MaxRestartDelay)
        {
            throw new ArgumentOutOfRangeException(
                nameof(RestartDelay),
                RestartDelay,
                $"Задержка перезапуска агента должна быть положительной и не превышать {MaxRestartDelay.TotalHours:0} ч.");
        }

        if (HealthTimeout <= TimeSpan.Zero || HealthTimeout > MaxHealthTimeout)
        {
            throw new ArgumentOutOfRangeException(
                nameof(HealthTimeout),
                HealthTimeout,
                $"Таймаут подтверждения живости агента должен быть положительным и не превышать {MaxHealthTimeout.TotalHours:0} ч.");
        }
    }
}
