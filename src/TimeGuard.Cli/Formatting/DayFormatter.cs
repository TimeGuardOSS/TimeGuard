namespace TimeGuard.Cli.Formatting;

/// <summary>Отображение дней недели в выводе CLI.</summary>
internal static class DayFormatter
{
    public static string Format(DayOfWeek day) => day switch
    {
        DayOfWeek.Monday => "Пн",
        DayOfWeek.Tuesday => "Вт",
        DayOfWeek.Wednesday => "Ср",
        DayOfWeek.Thursday => "Чт",
        DayOfWeek.Friday => "Пт",
        DayOfWeek.Saturday => "Сб",
        DayOfWeek.Sunday => "Вс",
        _ => day.ToString(),
    };
}
