using System.Globalization;

namespace TimeGuard.Cli.Formatting;

/// <summary>Человекочитаемое форматирование длительностей (миллисекунды → часы/минуты/секунды).</summary>
internal static class DurationFormatter
{
    public static string Format(long milliseconds)
    {
        if (milliseconds == 0)
        {
            return "0 мин";
        }

        var negative = milliseconds < 0;
        var absolute = negative ? -milliseconds : milliseconds;
        var totalSeconds = absolute / 1000;

        string text;
        if (totalSeconds == 0)
        {
            text = "< 1 с";
        }
        else
        {
            var hours = totalSeconds / 3600;
            var minutes = totalSeconds % 3600 / 60;
            var seconds = totalSeconds % 60;

            if (hours > 0)
            {
                text = $"{FormatNumber(hours)} ч {FormatNumber(minutes)} мин";
                if (seconds > 0)
                {
                    text += $" {FormatNumber(seconds)} с";
                }
            }
            else if (minutes > 0)
            {
                text = $"{FormatNumber(minutes)} мин";
                if (seconds > 0)
                {
                    text += $" {FormatNumber(seconds)} с";
                }
            }
            else
            {
                text = $"{FormatNumber(seconds)} с";
            }
        }

        return negative ? "-" + text : text;
    }

    private static string FormatNumber(long value) =>
        value.ToString(CultureInfo.InvariantCulture);
}
