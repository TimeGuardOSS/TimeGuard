using TimeGuard.App.Core.Services;

namespace TimeGuard.App.Tests;

public sealed class ExtraTimeRulesTests
{
    [Fact]
    public void Defaults_and_bounds_match_service_rules()
    {
        Assert.Equal(15, ExtraTimeRules.DefaultMinutes);
        Assert.Equal(1, ExtraTimeRules.MinMinutes);
        Assert.Equal(1440, ExtraTimeRules.MaxMinutes);
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(15, true)]
    [InlineData(1440, true)]
    [InlineData(0, false)]
    [InlineData(-1, false)]
    [InlineData(1441, false)]
    public void Amount_is_valid_only_within_bounds(int minutes, bool expected)
    {
        Assert.Equal(expected, ExtraTimeRules.IsValid(minutes));
    }

    [Theory]
    [InlineData("1", 1)]
    [InlineData("15", 15)]
    [InlineData(" 30 ", 30)]
    [InlineData("015", 15)]
    [InlineData("1440", 1440)]
    public void Text_with_valid_minutes_is_parsed(string text, int expected)
    {
        Assert.True(ExtraTimeRules.TryParse(text, out var minutes));
        Assert.Equal(expected, minutes);
        Assert.Null(ExtraTimeRules.Validate(text));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("0")]
    [InlineData("-5")]
    [InlineData("+15")]
    [InlineData("1.5")]
    [InlineData("15a")]
    [InlineData("1 5")]
    [InlineData("1441")]
    [InlineData("14400")]
    [InlineData("99999999999999999999")]
    public void Text_outside_bounds_or_not_digits_is_rejected(string? text)
    {
        Assert.False(ExtraTimeRules.TryParse(text, out var minutes));
        Assert.Equal(0, minutes);
        Assert.Equal(ExtraTimeRules.InvalidMinutesMessage, ExtraTimeRules.Validate(text));
    }

    [Theory]
    [InlineData(null, "")]
    [InlineData("", "")]
    [InlineData("abc", "")]
    [InlineData("1a5", "15")]
    [InlineData(" 30 ", "30")]
    [InlineData("1-4-4-0", "1440")]
    public void Sanitize_keeps_only_ascii_digits(string? text, string expected)
    {
        Assert.Equal(expected, ExtraTimeRules.Sanitize(text));
    }

    [Theory]
    [InlineData(0, "0 минут")]
    [InlineData(1, "1 минуту")]
    [InlineData(2, "2 минуты")]
    [InlineData(3, "3 минуты")]
    [InlineData(4, "4 минуты")]
    [InlineData(5, "5 минут")]
    [InlineData(10, "10 минут")]
    [InlineData(11, "11 минут")]
    [InlineData(12, "12 минут")]
    [InlineData(14, "14 минут")]
    [InlineData(15, "15 минут")]
    [InlineData(20, "20 минут")]
    [InlineData(21, "21 минуту")]
    [InlineData(22, "22 минуты")]
    [InlineData(24, "24 минуты")]
    [InlineData(25, "25 минут")]
    [InlineData(101, "101 минуту")]
    [InlineData(111, "111 минут")]
    [InlineData(112, "112 минут")]
    [InlineData(121, "121 минуту")]
    [InlineData(1440, "1440 минут")]
    public void Minutes_are_formatted_with_russian_declension(int minutes, string expected)
    {
        Assert.Equal(expected, ExtraTimeRules.FormatMinutes(minutes));
    }

    [Fact]
    public void Negative_minutes_cannot_be_formatted()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => ExtraTimeRules.FormatMinutes(-1));
    }
}
