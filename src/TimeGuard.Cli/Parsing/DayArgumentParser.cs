namespace TimeGuard.Cli.Parsing;

/// <summary>Разбор дня недели из английских и русских названий/сокращений.</summary>
internal static class DayArgumentParser
{
    private static readonly Dictionary<string, DayOfWeek> Days = new(StringComparer.OrdinalIgnoreCase)
    {
        ["monday"] = DayOfWeek.Monday,
        ["mon"] = DayOfWeek.Monday,
        ["понедельник"] = DayOfWeek.Monday,
        ["пн"] = DayOfWeek.Monday,
        ["tuesday"] = DayOfWeek.Tuesday,
        ["tue"] = DayOfWeek.Tuesday,
        ["вторник"] = DayOfWeek.Tuesday,
        ["вт"] = DayOfWeek.Tuesday,
        ["wednesday"] = DayOfWeek.Wednesday,
        ["wed"] = DayOfWeek.Wednesday,
        ["среда"] = DayOfWeek.Wednesday,
        ["ср"] = DayOfWeek.Wednesday,
        ["thursday"] = DayOfWeek.Thursday,
        ["thu"] = DayOfWeek.Thursday,
        ["четверг"] = DayOfWeek.Thursday,
        ["чт"] = DayOfWeek.Thursday,
        ["friday"] = DayOfWeek.Friday,
        ["fri"] = DayOfWeek.Friday,
        ["пятница"] = DayOfWeek.Friday,
        ["пт"] = DayOfWeek.Friday,
        ["saturday"] = DayOfWeek.Saturday,
        ["sat"] = DayOfWeek.Saturday,
        ["суббота"] = DayOfWeek.Saturday,
        ["сб"] = DayOfWeek.Saturday,
        ["sunday"] = DayOfWeek.Sunday,
        ["sun"] = DayOfWeek.Sunday,
        ["воскресенье"] = DayOfWeek.Sunday,
        ["вс"] = DayOfWeek.Sunday,
    };

    public static DayOfWeek Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        var key = text.Trim();
        if (Days.TryGetValue(key, out var day))
        {
            return day;
        }

        throw new CliUsageException(
            $"Неизвестный день недели: «{text}». Используйте monday/mon (пн) … sunday/sun (вс).");
    }
}
