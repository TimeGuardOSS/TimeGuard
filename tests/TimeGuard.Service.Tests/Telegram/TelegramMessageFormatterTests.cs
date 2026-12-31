using TimeGuard.Core;
using TimeGuard.Service.Telegram;

namespace TimeGuard.Service.Tests.Telegram;

public sealed class TelegramMessageFormatterTests
{
    private static TimeGuardStatus Status(TimeSpan limit, TimeSpan remaining) => new(
        LogicalDay: new DateOnly(2026, 12, 28),
        Limit: limit,
        Spent: limit - remaining,
        Remaining: remaining,
        IsExhausted: remaining <= TimeSpan.Zero,
        ClockRollbackDetected: false,
        SpentByAppMs: new Dictionary<string, long>(),
        DayChanged: false);

    [Fact]
    public void Escape_replaces_html_special_characters()
    {
        Assert.Equal("Иван &lt;b&gt;&amp; \"ok\"", TelegramMessageFormatter.Escape("Иван <b>& \"ok\""));
        Assert.Equal(string.Empty, TelegramMessageFormatter.Escape(null));
        Assert.Equal(string.Empty, TelegramMessageFormatter.Escape(string.Empty));
    }

    [Theory]
    [InlineData(0, "░░░░░░")]
    [InlineData(0.1, "▓░░░░░")]
    [InlineData(0.5, "▓▓▓░░░")]
    [InlineData(0.9, "▓▓▓▓▓░")]
    [InlineData(1, "▓▓▓▓▓▓")]
    [InlineData(1.5, "▓▓▓▓▓▓")]
    [InlineData(-0.2, "░░░░░░")]
    public void Progress_bar_reflects_clamped_ratio(double ratio, string expected)
    {
        Assert.Equal(expected, TelegramMessageFormatter.FormatProgressBar(ratio));
    }

    [Theory]
    [InlineData(double.NaN, "░░░░░░")]
    [InlineData(double.PositiveInfinity, "▓▓▓▓▓▓")]
    [InlineData(double.NegativeInfinity, "░░░░░░")]
    public void Progress_bar_handles_non_finite_ratios(double ratio, string expected)
    {
        Assert.Equal(expected, TelegramMessageFormatter.FormatProgressBar(ratio));
    }

    [Fact]
    public void Remaining_percent_and_ratio_are_clamped_to_limit()
    {
        var half = Status(TimeSpan.FromHours(3), TimeSpan.FromMinutes(90));
        Assert.Equal(50, TelegramMessageFormatter.GetRemainingPercent(half));
        Assert.Equal(0.5, TelegramMessageFormatter.GetRemainingRatio(half), precision: 3);

        var exhausted = Status(TimeSpan.FromHours(3), TimeSpan.Zero);
        Assert.Equal(0, TelegramMessageFormatter.GetRemainingPercent(exhausted));
        Assert.Equal(0, TelegramMessageFormatter.GetRemainingRatio(exhausted));

        var noLimit = Status(TimeSpan.Zero, TimeSpan.FromMinutes(30));
        Assert.Equal(0, TelegramMessageFormatter.GetRemainingPercent(noLimit));
        Assert.Equal(0, TelegramMessageFormatter.GetRemainingRatio(noLimit));
    }

    [Fact]
    public void Time_until_reset_uses_local_hour_and_rolls_to_next_day()
    {
        var utc = TimeZoneInfo.Utc;

        Assert.Equal(
            TimeSpan.FromHours(18),
            TelegramMessageFormatter.GetTimeUntilReset(
                4,
                new DateTimeOffset(2026, 12, 28, 10, 0, 0, TimeSpan.Zero),
                utc));
        Assert.Equal(
            TimeSpan.FromHours(16),
            TelegramMessageFormatter.GetTimeUntilReset(
                4,
                new DateTimeOffset(2026, 12, 28, 12, 0, 0, TimeSpan.Zero),
                utc));
        Assert.Equal(
            TimeSpan.FromHours(1),
            TelegramMessageFormatter.GetTimeUntilReset(
                4,
                new DateTimeOffset(2026, 12, 28, 3, 0, 0, TimeSpan.Zero),
                utc));
        Assert.Equal(
            "6 ч 20 мин",
            TelegramMessageFormatter.FormatUntilReset(
                4,
                new DateTimeOffset(2026, 12, 28, 21, 40, 0, TimeSpan.Zero),
                utc));
        Assert.Equal(
            "24 ч",
            TelegramMessageFormatter.FormatUntilReset(
                4,
                new DateTimeOffset(2026, 12, 29, 4, 0, 0, TimeSpan.Zero),
                utc));
    }

    [Fact]
    public void Relative_time_formats_future_target_and_now()
    {
        var now = new DateTimeOffset(2026, 12, 28, 10, 0, 0, TimeSpan.Zero);

        Assert.Equal("через 9 мин", TelegramMessageFormatter.FormatRelativeTime(now.AddMinutes(9), now));
        Assert.Equal("через 1 ч 20 мин", TelegramMessageFormatter.FormatRelativeTime(now.AddMinutes(80), now));
        Assert.Equal("сейчас", TelegramMessageFormatter.FormatRelativeTime(now, now));
        Assert.Equal("сейчас", TelegramMessageFormatter.FormatRelativeTime(now.AddSeconds(-1), now));
    }

    [Fact]
    public void Truncate_html_respects_limit_closes_tags_and_keeps_entities()
    {
        var shortText = "<b>Короткий текст</b>";
        Assert.Equal(shortText, TelegramMessageFormatter.TruncateHtml(shortText, 100));
        Assert.Equal(string.Empty, TelegramMessageFormatter.TruncateHtml(null, 10));
        Assert.Throws<ArgumentOutOfRangeException>(() => TelegramMessageFormatter.TruncateHtml("x", 0));

        var longHtml = "<b>Иван &amp; Мария</b> " + new string('я', 5000);
        var truncated = TelegramMessageFormatter.TruncateHtml(longHtml, 4096);
        Assert.True(truncated.Length <= 4096);
        Assert.EndsWith("…", truncated);
        Assert.Contains("Иван &amp; Мария</b>", truncated);
        Assert.DoesNotContain("&am…", truncated);

        var nested = "<b>Привет <code>" + new string('а', 200) + "</code></b>";
        var nestedTruncated = TelegramMessageFormatter.TruncateHtml(nested, 80);
        Assert.True(nestedTruncated.Length <= 80);
        Assert.StartsWith("<b>Привет <code>", nestedTruncated);
        Assert.EndsWith("…</code></b>", nestedTruncated);
    }

    [Fact]
    public void Remaining_summary_contains_percent_bar_and_reset_time()
    {
        var builder = new System.Text.StringBuilder();
        TelegramMessageFormatter.AppendRemainingSummary(
            builder,
            Status(TimeSpan.FromHours(3), TimeSpan.FromMinutes(90)),
            4,
            new DateTimeOffset(2026, 12, 28, 10, 0, 0, TimeSpan.Zero),
            TimeZoneInfo.Utc);

        var text = builder.ToString();
        Assert.Contains("Остаток: 1 ч 30 мин — это 50% лимита", text);
        Assert.Contains("▓▓▓░░░", text);
        Assert.Contains("До сброса: 18 ч (в 04:00)", text);
    }
}
