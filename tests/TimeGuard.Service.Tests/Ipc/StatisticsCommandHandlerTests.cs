using TimeGuard.Core;
using TimeGuard.Ipc.Contracts;
using TimeGuard.Service.Ipc.Commands;

namespace TimeGuard.Service.Tests.Ipc;

public sealed class StatisticsCommandHandlerTests
{
    private static UsageStatistics SampleStatistics(int days = 3)
    {
        var list = new List<UsageDaySummary>();
        var start = new DateOnly(2026, 12, 19);
        for (var i = 0; i < days; i++)
        {
            var day = start.AddDays(i);
            list.Add(new UsageDaySummary(
                day,
                10_800_000,
                60_000 * (i + 1),
                10_800_000 - (60_000 * (i + 1)),
                IsExhausted: false,
                IsToday: i == days - 1,
                new Dictionary<string, long> { [@"C:\GAMES\GAME.EXE"] = 60_000 * (i + 1) }));
        }

        return new UsageStatistics(list);
    }

    [Fact]
    public void Handler_maps_days_and_today_snapshot()
    {
        var runtime = new FakeRuntimeState
        {
            StatisticsHandler = days => SampleStatistics(days),
        };
        var handler = new StatisticsCommandHandler(runtime);

        var response = handler.Handle(new StatisticsRequest { Days = 3 }, FakeClientIdentityProvider.Child);

        Assert.True(response.Success);
        Assert.Null(response.Status);
        Assert.NotNull(response.Statistics);
        Assert.Equal(3, runtime.LastRequestedDays);
        var statistics = response.Statistics;
        Assert.Equal(3, statistics.Days.Count);
        Assert.Equal("2026-12-19", statistics.Days[0].LogicalDay);
        Assert.Equal("2026-12-21", statistics.Days[^1].LogicalDay);
        Assert.Equal(60_000, statistics.Days[0].SpentMs);
        Assert.Equal(180_000, statistics.Days[^1].SpentMs);
        Assert.Equal(180_000, statistics.Days[^1].SpentByAppMs[@"C:\GAMES\GAME.EXE"]);
        Assert.True(statistics.Days[^1].IsToday);
        Assert.False(statistics.Days[0].IsToday);
        Assert.Same(statistics.Days[^1], statistics.Today);
        Assert.Equal(10_620_000, statistics.Today.RemainingMs);
    }

    [Fact]
    public void Handler_uses_seven_days_by_default()
    {
        var runtime = new FakeRuntimeState();
        var handler = new StatisticsCommandHandler(runtime);

        var response = handler.Handle(new StatisticsRequest(), FakeClientIdentityProvider.Child);

        Assert.True(response.Success);
        Assert.Equal(7, runtime.LastRequestedDays);
        Assert.Equal(7, response.Statistics!.Days.Count);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(UsageStatistics.MaxDays + 1)]
    public void Handler_rejects_out_of_range_days(int days)
    {
        var runtime = new FakeRuntimeState();
        var handler = new StatisticsCommandHandler(runtime);

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            handler.Handle(new StatisticsRequest { Days = days }, FakeClientIdentityProvider.Child));
        Assert.Equal(0, runtime.StatisticsCalls);
    }

    [Fact]
    public void Handler_returns_copied_application_dictionary()
    {
        var runtime = new FakeRuntimeState { StatisticsHandler = _ => SampleStatistics(1) };
        var handler = new StatisticsCommandHandler(runtime);

        var first = handler.Handle(new StatisticsRequest { Days = 1 }, FakeClientIdentityProvider.Child);
        first.Statistics!.Today.SpentByAppMs[@"C:\GAMES\GAME.EXE"] = 1;
        var second = handler.Handle(new StatisticsRequest { Days = 1 }, FakeClientIdentityProvider.Child);

        Assert.Equal(60_000, second.Statistics!.Today.SpentByAppMs[@"C:\GAMES\GAME.EXE"]);
    }
}
