namespace TimeGuard.Ipc.Client;

/// <summary>
/// Параметры постоянного IPC-клиента: таймаут подключения и экспоненциальная
/// задержка повторных попыток при недоступной службе.
/// </summary>
public sealed class IpcPersistentClientOptions
{
    public int ConnectTimeoutMs { get; init; } = 5000;

    public TimeSpan ReconnectInitialDelay { get; init; } = TimeSpan.FromSeconds(1);

    public TimeSpan ReconnectMaxDelay { get; init; } = TimeSpan.FromSeconds(30);

    public TimeProvider TimeProvider { get; init; } = TimeProvider.System;

    internal void Validate()
    {
        if (ConnectTimeoutMs <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(ConnectTimeoutMs),
                ConnectTimeoutMs,
                "Таймаут подключения должен быть положительным.");
        }

        if (ReconnectInitialDelay <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(ReconnectInitialDelay),
                ReconnectInitialDelay,
                "Начальная задержка переподключения должна быть положительной.");
        }

        if (ReconnectMaxDelay < ReconnectInitialDelay)
        {
            throw new ArgumentOutOfRangeException(
                nameof(ReconnectMaxDelay),
                ReconnectMaxDelay,
                "Максимальная задержка переподключения не может быть меньше начальной.");
        }

        if (TimeProvider is null)
        {
            throw new ArgumentException("Провайдер времени не задан.", nameof(TimeProvider));
        }
    }
}
