namespace TimeGuard.Service.Security;

/// <summary>
/// Параметры защиты PIN: стоимость PBKDF2, политика PIN и ограничение попыток.
/// Значения по умолчанию используются в рабочей среде; тесты могут их уменьшить.
/// </summary>
public sealed class PinOptions
{
    public const int DefaultIterations = 210_000;
    public const int MinSupportedIterations = 10_000;
    public const int MaxSupportedIterations = 10_000_000;

    public int Iterations { get; init; } = DefaultIterations;

    public int MinLength { get; init; } = 4;

    public int MaxLength { get; init; } = 8;

    public int MaxFailedAttempts { get; init; } = 5;

    public TimeSpan LockoutDuration { get; init; } = TimeSpan.FromMinutes(5);

    public void Validate()
    {
        if (Iterations is < MinSupportedIterations or > MaxSupportedIterations)
        {
            throw new ArgumentOutOfRangeException(
                nameof(Iterations),
                Iterations,
                $"Число итераций PBKDF2 должно быть в диапазоне {MinSupportedIterations}–{MaxSupportedIterations}.");
        }

        if (MinLength < 1 || MaxLength < MinLength || MaxLength > 32)
        {
            throw new ArgumentOutOfRangeException(
                nameof(MinLength),
                $"Длина PIN должна быть положительной, а диапазон {MinLength}–{MaxLength} — корректным.");
        }

        if (MaxFailedAttempts is < 1 or > 100)
        {
            throw new ArgumentOutOfRangeException(
                nameof(MaxFailedAttempts),
                MaxFailedAttempts,
                "Число допустимых попыток PIN должно быть в диапазоне 1–100.");
        }

        if (LockoutDuration <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(LockoutDuration),
                LockoutDuration,
                "Время блокировки после неудачных попыток должно быть положительным.");
        }
    }
}
