namespace TimeGuard.Service.Enforcement;

/// <summary>
/// Параметры принудительного закрытия приложений. <see cref="CloseTimeout"/> — время
/// ожидания после мягкого закрытия (<c>WM_CLOSE</c>), по истечении которого дерево
/// процессов завершается принудительно. По умолчанию 3 секунды.
/// </summary>
public sealed class EnforcementOptions
{
    public static readonly TimeSpan DefaultCloseTimeout = TimeSpan.FromSeconds(3);
    public static readonly TimeSpan MaxCloseTimeout = TimeSpan.FromMinutes(10);

    public TimeSpan CloseTimeout { get; init; } = DefaultCloseTimeout;

    public void Validate()
    {
        if (CloseTimeout <= TimeSpan.Zero || CloseTimeout > MaxCloseTimeout)
        {
            throw new ArgumentOutOfRangeException(
                nameof(CloseTimeout),
                CloseTimeout,
                $"Таймаут мягкого закрытия должен быть положительным и не превышать {MaxCloseTimeout.TotalMinutes} минут.");
        }
    }
}
