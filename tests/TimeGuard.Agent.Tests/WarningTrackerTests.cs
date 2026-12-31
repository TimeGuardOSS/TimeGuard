using TimeGuard.Agent;

namespace TimeGuard.Agent.Tests;

public sealed class WarningTrackerTests
{
    private static readonly DateOnly Day = new(2026, 12, 26);
    private static readonly IReadOnlyList<int> Thresholds = [10, 5, 1];
    private const long LimitMs = 180 * 60_000L;

    private static TimeSpan Minutes(double minutes) => TimeSpan.FromMinutes(minutes);

    [Fact]
    public void Thresholds_fire_once_as_remaining_crosses_them()
    {
        var tracker = new WarningTracker();

        Assert.Empty(tracker.Update(Day, LimitMs, (long)Minutes(10.01).TotalMilliseconds, false, Thresholds));

        var atTen = tracker.Update(Day, LimitMs, (long)Minutes(10).TotalMilliseconds, false, Thresholds);
        Assert.Equal([10], atTen.Select(w => w.ThresholdMinutes));
        Assert.Equal(Minutes(10), atTen[0].Remaining);
        Assert.Equal(TimeSpan.FromMinutes(180), atTen[0].Limit);
        Assert.Equal(Day, atTen[0].LogicalDay);

        Assert.Empty(tracker.Update(Day, LimitMs, (long)Minutes(9).TotalMilliseconds, false, Thresholds));

        var atFive = tracker.Update(Day, LimitMs, (long)Minutes(5).TotalMilliseconds, false, Thresholds);
        Assert.Equal([5], atFive.Select(w => w.ThresholdMinutes));

        Assert.Empty(tracker.Update(Day, LimitMs, (long)Minutes(4).TotalMilliseconds, false, Thresholds));

        var atOne = tracker.Update(Day, LimitMs, (long)Minutes(1).TotalMilliseconds, false, Thresholds);
        Assert.Equal([1], atOne.Select(w => w.ThresholdMinutes));

        Assert.Empty(tracker.Update(Day, LimitMs, 30_000, false, Thresholds));
    }

    [Fact]
    public void Crossing_several_thresholds_at_once_emits_all_in_threshold_order()
    {
        var tracker = new WarningTracker();

        var warnings = tracker.Update(Day, LimitMs, 30_000, false, Thresholds);

        Assert.Equal([10, 5, 1], warnings.Select(w => w.ThresholdMinutes));
        Assert.All(warnings, w => Assert.Equal(TimeSpan.FromSeconds(30), w.Remaining));
        Assert.Empty(tracker.Update(Day, LimitMs, 30_000, false, Thresholds));
    }

    [Fact]
    public void Exact_boundary_triggers_and_strictly_more_does_not()
    {
        var tracker = new WarningTracker();

        Assert.Empty(tracker.Update(Day, LimitMs, 600_001, false, [10]));
        Assert.Equal([10], tracker.Update(Day, LimitMs, 600_000, false, [10]).Select(w => w.ThresholdMinutes));
        Assert.Empty(tracker.Update(Day, LimitMs, 600_000, false, [10]));
    }

    [Fact]
    public void Exhausted_or_zero_remaining_does_not_emit_warnings()
    {
        var tracker = new WarningTracker();

        Assert.Empty(tracker.Update(Day, LimitMs, 5 * 60_000L, isExhausted: true, Thresholds));
        Assert.Empty(tracker.Update(Day, LimitMs, 0, isExhausted: false, Thresholds));
        Assert.Empty(tracker.Update(Day, 0, 0, isExhausted: true, Thresholds));
    }

    [Fact]
    public void Day_change_resets_emitted_thresholds()
    {
        var tracker = new WarningTracker();
        var nextDay = Day.AddDays(1);

        Assert.Equal([10], tracker.Update(Day, LimitMs, 9 * 60_000L, false, Thresholds).Select(w => w.ThresholdMinutes));
        Assert.Empty(tracker.Update(Day, LimitMs, 9 * 60_000L, false, Thresholds));

        var nextDayWarnings = tracker.Update(nextDay, LimitMs, 9 * 60_000L, false, Thresholds);
        var warning = Assert.Single(nextDayWarnings);
        Assert.Equal(10, warning.ThresholdMinutes);
        Assert.Equal(nextDay, warning.LogicalDay);
    }

    [Fact]
    public void Limit_increase_resets_emitted_thresholds()
    {
        var tracker = new WarningTracker();

        Assert.Equal([10], tracker.Update(Day, 180 * 60_000L, 9 * 60_000L, false, Thresholds).Select(w => w.ThresholdMinutes));
        Assert.Empty(tracker.Update(Day, 195 * 60_000L, 24 * 60_000L, false, Thresholds));

        var repeated = tracker.Update(Day, 195 * 60_000L, 9 * 60_000L, false, Thresholds);
        var warning = Assert.Single(repeated);
        Assert.Equal(10, warning.ThresholdMinutes);
        Assert.Equal(TimeSpan.FromMinutes(195), warning.Limit);
    }

    [Fact]
    public void Limit_decrease_does_not_reset_emitted_thresholds()
    {
        var tracker = new WarningTracker();

        Assert.Equal([10], tracker.Update(Day, 180 * 60_000L, 9 * 60_000L, false, Thresholds).Select(w => w.ThresholdMinutes));
        Assert.Empty(tracker.Update(Day, 150 * 60_000L, 9 * 60_000L, false, Thresholds));
        Assert.Empty(tracker.Update(Day, 150 * 60_000L, 9 * 60_000L, false, Thresholds));
    }

    [Fact]
    public void Custom_thresholds_are_used_instead_of_defaults()
    {
        var tracker = new WarningTracker();
        var thresholds = new[] { 45, 15 };

        Assert.Empty(tracker.Update(Day, LimitMs, 50 * 60_000L, false, thresholds));
        Assert.Equal([45], tracker.Update(Day, LimitMs, 44 * 60_000L, false, thresholds).Select(w => w.ThresholdMinutes));
        Assert.Equal([15], tracker.Update(Day, LimitMs, 14 * 60_000L, false, thresholds).Select(w => w.ThresholdMinutes));
    }

    [Fact]
    public void Empty_thresholds_disable_warnings()
    {
        var tracker = new WarningTracker();

        Assert.Empty(tracker.Update(Day, LimitMs, 30_000, false, []));
    }

    [Fact]
    public void Invalid_arguments_are_rejected()
    {
        var tracker = new WarningTracker();

        Assert.Throws<ArgumentNullException>(
            () => tracker.Update(Day, LimitMs, 60_000, false, null!));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => tracker.Update(Day, -1, 60_000, false, Thresholds));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => tracker.Update(Day, LimitMs, -1, false, Thresholds));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => tracker.Update(Day, LimitMs, 60_000, false, [0, 5]));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => tracker.Update(Day, LimitMs, 60_000, false, [1441, 5]));
    }
}
