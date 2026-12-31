namespace TimeGuard.Core.Tests;

public class UsageHistoryTests
{
    private static UsageHistoryEntry NewEntry(DateOnly day, long limitMs = 3_600_000, long spentMs = 60_000) => new()
    {
        LogicalDay = LogicalDay.FormatKey(day),
        LimitMs = limitMs,
        SpentMs = spentMs,
        SpentByAppMs = new Dictionary<string, long> { [@"C:\GAMES\GAME.EXE"] = spentMs },
    };

    [Fact]
    public void RecordCompletedDay_sorts_replaces_and_trims_to_retention()
    {
        var history = new List<UsageHistoryEntry>();
        var start = new DateOnly(2026, 12, 1);

        UsageHistory.RecordCompletedDay(history, start.AddDays(2), 10, 5, null);
        UsageHistory.RecordCompletedDay(history, start, 10, 1, null);
        UsageHistory.RecordCompletedDay(history, start.AddDays(1), 10, 2, null);

        Assert.Equal(
            ["2026-12-01", "2026-12-02", "2026-12-03"],
            history.Select(entry => entry.LogicalDay));

        UsageHistory.RecordCompletedDay(history, start.AddDays(1), 20, 7, new Dictionary<string, long>
        {
            [@"C:\GAMES\OTHER.EXE"] = 7,
        });

        Assert.Equal(3, history.Count);
        Assert.Equal(20, history[1].LimitMs);
        Assert.Equal(7, history[1].SpentMs);
        Assert.Equal(7, history[1].SpentByAppMs[@"C:\GAMES\OTHER.EXE"]);

        for (var offset = 3; offset < 12; offset++)
        {
            UsageHistory.RecordCompletedDay(history, start.AddDays(offset), 10, offset, null);
        }

        Assert.Equal(UsageHistory.RetentionDays, history.Count);
        Assert.Equal("2026-12-06", history[0].LogicalDay);
        Assert.Equal("2026-12-12", history[^1].LogicalDay);
        Assert.Equal(
            history.Select(entry => LogicalDay.ParseKey(entry.LogicalDay)).Order(),
            history.Select(entry => LogicalDay.ParseKey(entry.LogicalDay)));
    }

    [Fact]
    public void RecordCompletedDay_validates_arguments_and_breakdown_sum()
    {
        var history = new List<UsageHistoryEntry>();

        Assert.Throws<ArgumentNullException>(() =>
            UsageHistory.RecordCompletedDay(null!, new DateOnly(2026, 12, 1), 1, 1, null));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            UsageHistory.RecordCompletedDay(history, new DateOnly(2026, 12, 1), -1, 1, null));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            UsageHistory.RecordCompletedDay(history, new DateOnly(2026, 12, 1), 1, -1, null));
        Assert.Throws<InvalidDataException>(() =>
            UsageHistory.RecordCompletedDay(history, new DateOnly(2026, 12, 1), 100, 10,
                new Dictionary<string, long> { [@"C:\A.EXE"] = 11 }));
        Assert.Empty(history);
    }

    [Fact]
    public void Clone_of_history_entry_is_deep_copy()
    {
        var entry = NewEntry(new DateOnly(2026, 12, 1));

        var clone = entry.Clone();
        clone.LogicalDay = "2026-12-02";
        clone.LimitMs = 5;
        clone.SpentMs = 3;
        clone.SpentByAppMs[@"C:\GAMES\GAME.EXE"] = 3;

        Assert.Equal("2026-12-01", entry.LogicalDay);
        Assert.Equal(3_600_000, entry.LimitMs);
        Assert.Equal(60_000, entry.SpentMs);
        Assert.Equal(60_000, entry.SpentByAppMs[@"C:\GAMES\GAME.EXE"]);
        Assert.NotSame(entry.SpentByAppMs, clone.SpentByAppMs);
    }
}
