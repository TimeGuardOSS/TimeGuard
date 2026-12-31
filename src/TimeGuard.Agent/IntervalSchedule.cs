namespace TimeGuard.Agent;

/// <summary>
/// Расписание периодического действия по монотонным отметкам TimeProvider.
/// Первое действие выполняется сразу; откат часов считается наступлением срока,
/// чтобы агент не замолчал на время до возврата времени вперёд.
/// </summary>
internal sealed class IntervalSchedule
{
    private readonly TimeSpan _interval;
    private DateTimeOffset? _lastAttempt;

    public IntervalSchedule(TimeSpan interval)
    {
        if (interval <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(interval), interval, "Интервал должен быть положительным.");
        }

        _interval = interval;
    }

    public bool TryBegin(DateTimeOffset now)
    {
        if (_lastAttempt is { } last)
        {
            var elapsed = now - last;
            if (elapsed >= TimeSpan.Zero && elapsed < _interval)
            {
                return false;
            }
        }

        _lastAttempt = now;
        return true;
    }
}
