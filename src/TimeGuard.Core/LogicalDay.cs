using System.Globalization;

namespace TimeGuard.Core;

/// <summary>
/// Логический день с учётом часа сброса (по умолчанию 04:00).
/// Время до часа сброса относится к предыдущему календарному дню:
/// например, вторник 03:59 — это ещё понедельник.
/// </summary>
public static class LogicalDay
{
    public const string KeyFormat = "yyyy-MM-dd";

    public static void ValidateResetHour(int resetHour)
    {
        if (resetHour is < 0 or > 23)
        {
            throw new ArgumentOutOfRangeException(
                nameof(resetHour), resetHour, "Час сброса должен быть в диапазоне 0–23.");
        }
    }

    /// <summary>Логический день для локального времени <paramref name="localNow"/>.</summary>
    public static DateOnly GetLogicalDay(DateTime localNow, int resetHour)
    {
        ValidateResetHour(resetHour);
        // DateTime.AddHours корректно обрабатывает переход через полночь и границы суток.
        return DateOnly.FromDateTime(localNow.AddHours(-resetHour));
    }

    public static string FormatKey(DateOnly day) =>
        day.ToString(KeyFormat, CultureInfo.InvariantCulture);

    public static string GetKey(DateTime localNow, int resetHour) =>
        FormatKey(GetLogicalDay(localNow, resetHour));

    public static DateOnly ParseKey(string key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            throw new FormatException("Ключ логического дня пуст.");
        }

        if (!DateOnly.TryParseExact(
                key,
                KeyFormat,
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var day))
        {
            throw new FormatException(
                $"Ключ логического дня \"{key}\" должен иметь формат {KeyFormat}.");
        }

        return day;
    }

    public static bool TryParseKey(string? key, out DateOnly day)
    {
        day = default;
        return !string.IsNullOrWhiteSpace(key)
               && DateOnly.TryParseExact(
                   key,
                   KeyFormat,
                   CultureInfo.InvariantCulture,
                   DateTimeStyles.None,
                   out day);
    }
}
