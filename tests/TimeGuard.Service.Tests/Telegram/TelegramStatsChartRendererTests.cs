using System.Buffers.Binary;
using TimeGuard.Core;
using TimeGuard.Service.Telegram;

namespace TimeGuard.Service.Tests.Telegram;

public sealed class TelegramStatsChartRendererTests
{
    private const string ForecastLine = "Остаток закончится ~17:40";
    private const string ComparisonLine = "Сегодня на 25 мин больше среднего";

    private static TimeGuardStatus Status() => new(
        LogicalDay: new DateOnly(2026, 12, 28),
        Limit: TimeSpan.FromHours(3),
        Spent: TimeSpan.FromMinutes(90),
        Remaining: TimeSpan.FromMinutes(90),
        IsExhausted: false,
        ClockRollbackDetected: false,
        SpentByAppMs: new Dictionary<string, long>
        {
            [@"C:\Games\game.exe"] = 60 * 60_000L,
            [@"C:\Apps\browser.exe"] = 25 * 60_000L,
        },
        DayChanged: false,
        Bonus: TimeSpan.FromMinutes(15));

    private static UsageDaySummary Day(
        DateOnly day,
        int spentMinutes,
        bool isToday = false,
        bool hasData = true)
    {
        var limitMs = (long)TimeSpan.FromHours(3).TotalMilliseconds;
        var spentMs = (long)TimeSpan.FromMinutes(spentMinutes).TotalMilliseconds;
        return new UsageDaySummary(
            day,
            limitMs,
            spentMs,
            Math.Max(0, limitMs - spentMs),
            spentMs >= limitMs,
            isToday,
            new Dictionary<string, long>
            {
                [@"C:\Games\game.exe"] = spentMs * 2 / 3,
                [@"C:\Apps\browser.exe"] = spentMs / 3,
            },
            hasData);
    }

    [Fact]
    public void Status_chart_returns_valid_png_with_expected_size()
    {
        var png = TelegramStatsChartRenderer.RenderStatus(
            Status(),
            ["+15 мин до 10:10"],
            ForecastLine,
            ComparisonLine);

        AssertPng(png, width: 720, height: 768);
    }

    [Fact]
    public void Status_chart_renders_exhausted_state_without_active_requests()
    {
        var exhausted = Status() with
        {
            Spent = TimeSpan.FromHours(3).Add(TimeSpan.FromMinutes(15)),
            Remaining = TimeSpan.Zero,
            IsExhausted = true,
        };

        var png = TelegramStatsChartRenderer.RenderStatus(exhausted, []);

        AssertPng(png, width: 720, height: 768);
    }

    [Fact]
    public void Today_chart_returns_valid_png_for_apps_and_empty_state()
    {
        var apps = new (string Name, long SpentMs)[]
        {
            ("game.exe", 60 * 60_000L),
            ("browser.exe", 25 * 60_000L),
            ("chat.exe", 5 * 60_000L),
        };

        var filled = TelegramStatsChartRenderer.RenderToday(
            Status(),
            apps,
            ForecastLine,
            ComparisonLine);
        var empty = TelegramStatsChartRenderer.RenderToday(Status(), []);

        AssertPng(filled, width: 720, height: 944);
        AssertPng(empty, width: 720, height: 900);
        Assert.NotEqual(filled.Length, empty.Length);
    }

    [Fact]
    public void Week_chart_draws_seven_days_with_limit_line_and_top_apps()
    {
        var days = Enumerable.Range(0, 7)
            .Select(index => Day(
                new DateOnly(2026, 12, 22).AddDays(index),
                index * 20,
                isToday: index == 6,
                hasData: index != 0))
            .ToList();

        var png = TelegramStatsChartRenderer.RenderWeek(days, ForecastLine, ComparisonLine);
        var empty = TelegramStatsChartRenderer.RenderWeek([], ForecastLine, ComparisonLine);
        var noApps = TelegramStatsChartRenderer.RenderWeek(
            [Day(new DateOnly(2026, 12, 28), 0, isToday: true, hasData: true)]);

        AssertPng(png, width: 720, height: 1188);
        AssertPng(empty, width: 720, height: 502);
        AssertPng(noApps, width: 720, height: 1212);
    }

    [Fact]
    public void Applications_chart_limits_visible_rows_and_supports_empty_state()
    {
        var apps = Enumerable.Range(1, 10)
            .Select(index => ($"app{index}.exe", (long)index * 60_000L))
            .ToArray();

        var filled = TelegramStatsChartRenderer.RenderApplications(apps, ForecastLine, ComparisonLine);
        var empty = TelegramStatsChartRenderer.RenderApplications([]);

        AssertPng(filled, width: 720, height: 1018);
        AssertPng(empty, width: 720, height: 634);
    }

    private static void AssertPng(byte[] png, int width, int height)
    {
        Assert.True(png.Length > 2000);
        Assert.Equal(
            [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A],
            png[..8]);
        Assert.Equal(width, BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16, 4)));
        Assert.Equal(height, BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(20, 4)));
    }
}
