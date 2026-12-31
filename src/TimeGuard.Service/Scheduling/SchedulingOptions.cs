namespace TimeGuard.Service.Scheduling;

/// <summary>
/// Параметры периодического тика службы: интервал опроса мониторинга (по умолчанию
/// 5 секунд), максимальный интервал, который списывается за один тик (по умолчанию
/// 6 секунд — защита от гигантского скачка после сна/простоя службы), и интервал
/// периодического сохранения изменённого state.json (по умолчанию 10 секунд).
/// Все значения настраиваемы для тестов.
/// </summary>
public sealed class SchedulingOptions
{
    public static readonly TimeSpan DefaultTickInterval = TimeSpan.FromSeconds(5);
    public static readonly TimeSpan DefaultMaxConsumeInterval = TimeSpan.FromSeconds(6);
    public static readonly TimeSpan DefaultStateSaveInterval = TimeSpan.FromSeconds(10);

    public TimeSpan TickInterval { get; init; } = DefaultTickInterval;

    public TimeSpan MaxConsumeInterval { get; init; } = DefaultMaxConsumeInterval;

    public TimeSpan StateSaveInterval { get; init; } = DefaultStateSaveInterval;

    public void Validate()
    {
        if (TickInterval <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(TickInterval),
                TickInterval,
                "Интервал тика должен быть положительным.");
        }

        if (MaxConsumeInterval <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(MaxConsumeInterval),
                MaxConsumeInterval,
                "Максимальный списываемый интервал должен быть положительным.");
        }

        if (StateSaveInterval <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(StateSaveInterval),
                StateSaveInterval,
                "Интервал сохранения состояния должен быть положительным.");
        }
    }
}
