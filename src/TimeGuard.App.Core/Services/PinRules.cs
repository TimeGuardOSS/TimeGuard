namespace TimeGuard.App.Core.Services;

/// <summary>
/// Правила ввода PIN в интерфейсе: только цифры 0–9, длина 4–8 символов.
/// Совпадают с политикой службы; окончательная проверка остаётся на службе.
/// </summary>
public static class PinRules
{
    public const int MinLength = 4;
    public const int MaxLength = 8;

    /// <summary>Оставляет только цифры и обрезает значение до максимальной длины PIN.</summary>
    public static string Sanitize(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        var length = Math.Min(value.Length, MaxLength);
        var result = new char[length];
        var count = 0;
        for (var index = 0; index < value.Length && count < length; index++)
        {
            var symbol = value[index];
            if (char.IsAsciiDigit(symbol))
            {
                result[count++] = symbol;
            }
        }

        return count == 0 ? string.Empty : new string(result, 0, count);
    }

    /// <summary>Проверяет, что PIN состоит из 4–8 цифр.</summary>
    public static bool IsValid(string? value) =>
        value is { Length: >= MinLength and <= MaxLength } && value.All(char.IsAsciiDigit);
}
