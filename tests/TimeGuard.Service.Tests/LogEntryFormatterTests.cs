using Microsoft.Extensions.Logging;
using TimeGuard.Service.Logging;

namespace TimeGuard.Service.Tests;

public sealed class LogEntryFormatterTests
{
    [Fact]
    public void Format_IncludesTimestampLevelCategoryEventAndMessage()
    {
        var timestamp = new DateTimeOffset(2026, 12, 25, 14, 5, 6, 789, TimeSpan.FromHours(3));

        var line = LogEntryFormatter.Format(
            timestamp,
            LogLevel.Warning,
            "TimeGuard.Service.Hosting.ServiceRuntime",
            new EventId(42),
            "Проверка записи",
            exception: null);

        Assert.Equal(
            "2026-12-25 14:05:06.789 +03:00 [Warning] TimeGuard.Service.Hosting.ServiceRuntime (event 42): Проверка записи",
            line);
    }

    [Fact]
    public void Format_OmitsZeroEventAndAppendsExceptionOnNewLine()
    {
        var timestamp = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);
        var exception = new InvalidOperationException("Сбой");

        var line = LogEntryFormatter.Format(
            timestamp,
            LogLevel.Error,
            category: null,
            default,
            "Сообщение",
            exception);

        Assert.StartsWith("2026-01-02 03:04:05.000 +00:00 [Error] ?: Сообщение", line);
        Assert.DoesNotContain("(event", line);
        Assert.Contains(Environment.NewLine + "System.InvalidOperationException: Сбой", line);
    }

    [Fact]
    public void Format_AllowsNullMessage()
    {
        var timestamp = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);

        var line = LogEntryFormatter.Format(
            timestamp,
            LogLevel.Information,
            "Категория",
            default,
            message: null,
            exception: null);

        Assert.Equal("2026-01-02 03:04:05.000 +00:00 [Information] Категория: ", line);
    }
}
