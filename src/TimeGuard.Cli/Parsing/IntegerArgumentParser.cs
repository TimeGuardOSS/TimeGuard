using System.Globalization;

namespace TimeGuard.Cli.Parsing;

/// <summary>Разбор и проверка диапазона целочисленного аргумента команды.</summary>
internal static class IntegerArgumentParser
{
    public static int Parse(string text, string displayName, int min, int max)
    {
        ArgumentNullException.ThrowIfNull(text);

        if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value))
        {
            throw new CliUsageException(
                $"Некорректное значение «{displayName}»: «{text}». Ожидается целое число от {min} до {max}.");
        }

        if (value < min || value > max)
        {
            throw new CliUsageException(
                $"Значение «{displayName}» должно быть от {min} до {max}: {value}.");
        }

        return value;
    }
}
