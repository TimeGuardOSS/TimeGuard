using TimeGuard.Core;

namespace TimeGuard.Agent;

/// <summary>
/// Трекер предупреждений об остатке лимита. Каждый порог срабатывает не более одного
/// раза в рамках логического дня; при смене дня или увеличении лимита (например,
/// после добавления времени) сработавшие пороги сбрасываются. Пороги передаются из настроек.
/// </summary>
public sealed class WarningTracker
{
    private readonly HashSet<int> _emittedThresholds = [];
    private DateOnly? _logicalDay;
    private long _limitMs;

    /// <summary>
    /// Обновляет состояние по текущему снимку учёта и возвращает пороги, сработавшие
    /// в этом обновлении. Исчерпанный лимит предупреждений не порождает.
    /// </summary>
    public IReadOnlyList<UsageWarning> Update(
        DateOnly logicalDay,
        long limitMs,
        long remainingMs,
        bool isExhausted,
        IReadOnlyList<int> thresholdMinutes)
    {
        ArgumentNullException.ThrowIfNull(thresholdMinutes);
        if (limitMs < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(limitMs), limitMs, "Лимит не может быть отрицательным.");
        }

        if (remainingMs < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(remainingMs), remainingMs, "Остаток не может быть отрицательным.");
        }

        foreach (var threshold in thresholdMinutes)
        {
            if (threshold is < 1 or > TimeGuardSettings.MaxDailyLimitMinutes)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(thresholdMinutes),
                    threshold,
                    $"Порог предупреждения должен быть в диапазоне 1–{TimeGuardSettings.MaxDailyLimitMinutes} минут.");
            }
        }

        var dayChanged = _logicalDay != logicalDay;
        var limitIncreased = _logicalDay is not null && limitMs > _limitMs;
        if (dayChanged || limitIncreased)
        {
            _emittedThresholds.Clear();
        }

        _logicalDay = logicalDay;
        _limitMs = limitMs;

        if (isExhausted || remainingMs <= 0)
        {
            return [];
        }

        var warnings = new List<UsageWarning>();
        foreach (var threshold in thresholdMinutes)
        {
            if (_emittedThresholds.Contains(threshold))
            {
                continue;
            }

            var thresholdMs = threshold * 60_000L;
            if (remainingMs > thresholdMs)
            {
                continue;
            }

            _emittedThresholds.Add(threshold);
            warnings.Add(new UsageWarning(
                threshold,
                logicalDay,
                TimeSpan.FromMilliseconds(remainingMs),
                TimeSpan.FromMilliseconds(limitMs)));
        }

        return warnings;
    }
}
