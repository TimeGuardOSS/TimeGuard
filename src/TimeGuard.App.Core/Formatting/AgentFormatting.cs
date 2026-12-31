using TimeGuard.Agent;
using TimeGuard.Core;

namespace TimeGuard.App.Core.Formatting;

/// <summary>Чистое форматирование значений для интерфейса агента (без WPF и Windows API).</summary>
public static class AgentFormatting
{
    public static string GetDayName(DayOfWeek day) => day switch
    {
        DayOfWeek.Monday => "Понедельник",
        DayOfWeek.Tuesday => "Вторник",
        DayOfWeek.Wednesday => "Среда",
        DayOfWeek.Thursday => "Четверг",
        DayOfWeek.Friday => "Пятница",
        DayOfWeek.Saturday => "Суббота",
        DayOfWeek.Sunday => "Воскресенье",
        _ => day.ToString(),
    };

    public static string FormatDuration(TimeSpan duration)
    {
        if (duration <= TimeSpan.Zero)
        {
            return "0 с";
        }

        var totalHours = (long)duration.TotalHours;
        if (totalHours > 0)
        {
            return $"{totalHours} ч {duration.Minutes:00} мин";
        }

        if (duration.Minutes > 0)
        {
            return duration.Seconds > 0
                ? $"{duration.Minutes} мин {duration.Seconds:00} с"
                : $"{duration.Minutes} мин";
        }

        return $"{Math.Max(1, (int)Math.Ceiling(duration.TotalSeconds))} с";
    }

    public static string FormatCompactDuration(TimeSpan duration)
    {
        if (duration <= TimeSpan.Zero)
        {
            return "0 с";
        }

        var totalHours = (long)duration.TotalHours;
        if (totalHours > 0)
        {
            return duration.Minutes > 0
                ? $"{totalHours} ч {duration.Minutes:00} мин"
                : $"{totalHours} ч";
        }

        if (duration.Minutes > 0)
        {
            return duration.Seconds > 0
                ? $"{duration.Minutes} мин {duration.Seconds:00} с"
                : $"{duration.Minutes} мин";
        }

        return $"{Math.Max(1, (int)Math.Ceiling(duration.TotalSeconds))} с";
    }

    public static string FormatLogicalDay(string logicalDay)
    {
        if (TryParseLogicalDay(logicalDay, out var date))
        {
            return date.ToString("dd.MM.yyyy", System.Globalization.CultureInfo.InvariantCulture);
        }

        return logicalDay;
    }

    public static string FormatDayLabel(string logicalDay, bool isToday)
    {
        var formatted = FormatLogicalDay(logicalDay);
        return isToday ? $"Сегодня, {formatted}" : formatted;
    }

    public static string FormatDayCardTitle(string logicalDay, bool isToday)
    {
        if (isToday)
        {
            return $"Сегодня, {FormatLogicalDay(logicalDay)}";
        }

        return TryParseLogicalDay(logicalDay, out var date)
            ? $"{GetDayName(date.DayOfWeek)}, {FormatLogicalDay(logicalDay)}"
            : logicalDay;
    }

    private static bool TryParseLogicalDay(string logicalDay, out DateOnly date) =>
        DateOnly.TryParseExact(
            logicalDay,
            "yyyy-MM-dd",
            System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.None,
            out date);

    public static string FormatLocalDateTime(DateTimeOffset value) =>
        value.ToLocalTime().ToString(
            "dd.MM.yyyy HH:mm",
            System.Globalization.CultureInfo.InvariantCulture);

    public static string GetAppStatusText(AppStatus status) => status switch
    {
        AppStatus.Normal => "Обычное",
        AppStatus.Unlimited => "Безлимитное",
        AppStatus.Forbidden => "Запрещённое",
        _ => status.ToString(),
    };

    public static string GetChildInheritanceText(ChildInheritanceMode mode) => mode switch
    {
        ChildInheritanceMode.None => "Не наследовать",
        ChildInheritanceMode.SameFolder => "Только из папки приложения",
        ChildInheritanceMode.AllDescendants => "Все потомки",
        _ => mode.ToString(),
    };

    public static string GetFileName(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return string.Empty;
        }

        var index = path.LastIndexOfAny(['\\', '/']);
        return index >= 0 ? path[(index + 1)..] : path;
    }

    public static string FormatWarning(UsageWarning warning)
    {
        ArgumentNullException.ThrowIfNull(warning);
        return $"До исчерпания лимита осталось {FormatDuration(warning.Remaining)} " +
               $"(порог {warning.ThresholdMinutes} мин).";
    }
}
