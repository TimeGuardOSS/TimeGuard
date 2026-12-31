using TimeGuard.Core;

namespace TimeGuard.Service.Enforcement;

/// <summary>Вспомогательная проверка принадлежности процесса и времени его запуска.</summary>
internal static class ProcessIdentityGuard
{
    private static readonly TimeSpan StartTimeTolerance = TimeSpan.FromSeconds(1);

    /// <summary>
    /// Проверяет, что открытый процесс соответствует ожидаемому снимку: совпадает сессия,
    /// а время запуска (при наличии в снимке) или путь (как запасной признак) не изменились.
    /// Защищает от повторного использования PID после выхода предыдущего процесса.
    /// </summary>
    public static bool Matches(
        RunningProcess expected,
        int actualSessionId,
        DateTimeOffset? actualStartTime,
        string? actualPath)
    {
        ArgumentNullException.ThrowIfNull(expected);

        if (expected.ProcessId <= 0 || actualSessionId != expected.SessionId)
        {
            return false;
        }

        if (expected.StartTime.HasValue)
        {
            if (!actualStartTime.HasValue)
            {
                return false;
            }

            var difference = actualStartTime.Value - expected.StartTime.Value;
            if (difference < TimeSpan.Zero)
            {
                difference = -difference;
            }

            return difference <= StartTimeTolerance;
        }

        if (!string.IsNullOrWhiteSpace(expected.ExecutablePath)
            && !string.IsNullOrWhiteSpace(actualPath))
        {
            return string.Equals(expected.ExecutablePath, actualPath, StringComparison.OrdinalIgnoreCase);
        }

        return false;
    }
}
