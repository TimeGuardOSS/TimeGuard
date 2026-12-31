namespace TimeGuard.Core.Tests;

public class LogicalDayTests
{
    // 22 декабря 2026 года — вторник.
    private static readonly DateTime Tuesday = new(2026, 12, 22);

    [Fact]
    public void Before_reset_belongs_to_previous_day()
    {
        var time = Tuesday.AddHours(3).AddMinutes(59).AddSeconds(59);

        Assert.Equal(DayOfWeek.Tuesday, time.DayOfWeek);
        Assert.Equal(new DateOnly(2026, 12, 21), LogicalDay.GetLogicalDay(time, 4));
        Assert.Equal("2026-12-21", LogicalDay.GetKey(time, 4));
    }

    [Fact]
    public void At_reset_belongs_to_new_day()
    {
        Assert.Equal(new DateOnly(2026, 12, 22), LogicalDay.GetLogicalDay(Tuesday.AddHours(4), 4));
        Assert.Equal(
            new DateOnly(2026, 12, 22),
            LogicalDay.GetLogicalDay(Tuesday.AddHours(4).AddMilliseconds(1), 4));
    }

    [Fact]
    public void Midnight_keeps_previous_day()
    {
        Assert.Equal(new DateOnly(2026, 12, 21), LogicalDay.GetLogicalDay(Tuesday, 4));
        Assert.Equal(new DateOnly(2026, 12, 21), LogicalDay.GetLogicalDay(Tuesday.AddHours(1).AddMinutes(30), 4));
        Assert.Equal(
            new DateOnly(2026, 12, 21),
            LogicalDay.GetLogicalDay(Tuesday.AddHours(3).AddMinutes(59).AddMilliseconds(999), 4));
    }

    [Fact]
    public void Reset_hour_zero_matches_calendar_day()
    {
        Assert.Equal(new DateOnly(2026, 12, 22), LogicalDay.GetLogicalDay(Tuesday, 0));
        Assert.Equal(new DateOnly(2026, 12, 21), LogicalDay.GetLogicalDay(Tuesday.AddDays(-1).AddHours(23).AddMinutes(59), 0));
    }

    [Theory]
    [InlineData(23, 22, 59, 2026, 12, 21)]
    [InlineData(23, 23, 0, 2026, 12, 22)]
    [InlineData(12, 11, 59, 2026, 12, 21)]
    [InlineData(12, 12, 0, 2026, 12, 22)]
    public void Custom_reset_hour_shifts_day_boundary(
        int resetHour, int hour, int minute, int expectedYear, int expectedMonth, int expectedDay)
    {
        var time = Tuesday.AddHours(hour).AddMinutes(minute);

        Assert.Equal(
            new DateOnly(expectedYear, expectedMonth, expectedDay),
            LogicalDay.GetLogicalDay(time, resetHour));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(24)]
    [InlineData(100)]
    public void Invalid_reset_hour_throws(int resetHour)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => LogicalDay.GetLogicalDay(Tuesday, resetHour));
        Assert.Throws<ArgumentOutOfRangeException>(() => LogicalDay.GetKey(Tuesday, resetHour));
    }

    [Fact]
    public void Key_roundtrip()
    {
        var key = LogicalDay.FormatKey(new DateOnly(2026, 1, 5));

        Assert.Equal("2026-01-05", key);
        Assert.Equal(new DateOnly(2026, 1, 5), LogicalDay.ParseKey(key));
        Assert.True(LogicalDay.TryParseKey(key, out var parsed));
        Assert.Equal(new DateOnly(2026, 1, 5), parsed);
    }

    [Theory]
    [InlineData("")]
    [InlineData("2026-1-5")]
    [InlineData("2026-13-01")]
    [InlineData("05.01.2026")]
    public void Invalid_key_throws(string key)
    {
        Assert.Throws<FormatException>(() => LogicalDay.ParseKey(key));
        Assert.False(LogicalDay.TryParseKey(key, out _));
    }
}
