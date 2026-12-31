using System.Globalization;
using System.Text;

namespace TimeGuard.App.Core.Services;

/// <summary>
/// Правила ввода дополнительного времени: целое число минут от 1 до 1440,
/// по умолчанию 15 минут. Совпадают с проверкой службы и ядра.
/// </summary>
public static class ExtraTimeRules
{
    public const int DefaultMinutes = 15;
    public const int MinMinutes = 1;
    public const int MaxMinutes = 1440;

    public const string InvalidMinutesMessage =
        "Дополнительное время должно быть от 1 до 1440 минут.";

    /// <summary>Оставляет в тексте только цифры, отбрасывая остальные символы.</summary>
    public static string Sanitize(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        var digits = new StringBuilder(value.Length);
        foreach (var symbol in value)
        {
            if (char.IsAsciiDigit(symbol))
            {
                digits.Append(symbol);
            }
        }

        return digits.ToString();
    }

    /// <summary>Проверяет, что количество минут находится в диапазоне 1–1440.</summary>
    public static bool IsValid(int minutes) =>
        minutes is >= MinMinutes and <= MaxMinutes;

    /// <summary>Разбирает текст с целым числом минут в диапазоне 1–1440.</summary>
    public static bool TryParse(string? text, out int minutes)
    {
        minutes = 0;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var trimmed = text.Trim();
        if (!trimmed.All(char.IsAsciiDigit))
        {
            return false;
        }

        if (!int.TryParse(trimmed, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed)
            || !IsValid(parsed))
        {
            return false;
        }

        minutes = parsed;
        return true;
    }

    /// <summary>Возвращает текст ошибки для неверного ввода минут или null для корректного.</summary>
    public static string? Validate(string? text) =>
        TryParse(text, out _) ? null : InvalidMinutesMessage;

    /// <summary>Форматирует количество минут с правильным русским склонением.</summary>
    public static string FormatMinutes(int minutes)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(minutes);

        var lastTwo = minutes % 100;
        var last = minutes % 10;
        var word = lastTwo is >= 11 and <= 14
            ? "минут"
            : last switch
            {
                1 => "минуту",
                >= 2 and <= 4 => "минуты",
                _ => "минут",
            };

        return $"{minutes} {word}";
    }
}
