using TimeGuard.Agent;
using TimeGuard.App.Core.Formatting;
using TimeGuard.Core;

namespace TimeGuard.App.Tests;

public sealed class AgentFormattingTests
{
    [Theory]
    [InlineData(0, "0 с")]
    [InlineData(1, "1 с")]
    [InlineData(59, "59 с")]
    [InlineData(60, "1 мин")]
    [InlineData(90, "1 мин 30 с")]
    [InlineData(600, "10 мин")]
    [InlineData(3600, "1 ч 00 мин")]
    [InlineData(3900, "1 ч 05 мин")]
    public void Duration_is_formatted_for_ui(int seconds, string expected)
    {
        Assert.Equal(expected, AgentFormatting.FormatDuration(TimeSpan.FromSeconds(seconds)));
    }

    [Fact]
    public void Negative_duration_is_zero()
    {
        Assert.Equal("0 с", AgentFormatting.FormatDuration(TimeSpan.FromSeconds(-5)));
    }

    [Theory]
    [InlineData(0, "0 с")]
    [InlineData(1, "1 с")]
    [InlineData(60, "1 мин")]
    [InlineData(90, "1 мин 30 с")]
    [InlineData(600, "10 мин")]
    [InlineData(3600, "1 ч")]
    [InlineData(3900, "1 ч 05 мин")]
    [InlineData(7200, "2 ч")]
    public void Compact_duration_is_formatted_for_day_cards(int seconds, string expected)
    {
        Assert.Equal(expected, AgentFormatting.FormatCompactDuration(TimeSpan.FromSeconds(seconds)));
    }

    [Fact]
    public void Names_and_statuses_are_in_russian()
    {
        Assert.Equal("Понедельник", AgentFormatting.GetDayName(DayOfWeek.Monday));
        Assert.Equal("Воскресенье", AgentFormatting.GetDayName(DayOfWeek.Sunday));
        Assert.Equal("Обычное", AgentFormatting.GetAppStatusText(AppStatus.Normal));
        Assert.Equal("Безлимитное", AgentFormatting.GetAppStatusText(AppStatus.Unlimited));
        Assert.Equal("Запрещённое", AgentFormatting.GetAppStatusText(AppStatus.Forbidden));
    }

    [Fact]
    public void Logical_day_and_day_label_are_formatted()
    {
        Assert.Equal("26.12.2026", AgentFormatting.FormatLogicalDay("2026-12-26"));
        Assert.Equal("invalid", AgentFormatting.FormatLogicalDay("invalid"));
        Assert.Equal("Сегодня, 26.12.2026", AgentFormatting.FormatDayLabel("2026-12-26", true));
        Assert.Equal("25.12.2026", AgentFormatting.FormatDayLabel("2026-12-25", false));
        Assert.Equal("Сегодня, 26.12.2026", AgentFormatting.FormatDayCardTitle("2026-12-26", true));
        Assert.Equal("Пятница, 25.12.2026", AgentFormatting.FormatDayCardTitle("2026-12-25", false));
        Assert.Equal("invalid", AgentFormatting.FormatDayCardTitle("invalid", false));
    }

    [Theory]
    [InlineData(@"C:\Games\game.exe", "game.exe")]
    [InlineData("c:/games/game.exe", "game.exe")]
    [InlineData("game.exe", "game.exe")]
    [InlineData("", "")]
    public void File_name_is_extracted_from_windows_path(string path, string expected)
    {
        Assert.Equal(expected, AgentFormatting.GetFileName(path));
    }

    [Fact]
    public void Warning_is_formatted()
    {
        var warning = new UsageWarning(10, new DateOnly(2026, 12, 26), TimeSpan.FromMinutes(9), TimeSpan.FromHours(3));

        var text = AgentFormatting.FormatWarning(warning);

        Assert.Contains("9 мин", text);
        Assert.Contains("10 мин", text);
    }
}
