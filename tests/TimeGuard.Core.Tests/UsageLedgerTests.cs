namespace TimeGuard.Core.Tests;

public class UsageLedgerTests
{
    private const string AppA = @"C:\APPS\A.EXE";
    private const string AppB = @"C:\APPS\B.EXE";

    private static TimeGuardState NewState() => new() { LogicalDay = "2026-12-21" };

    [Fact]
    public void Limit_in_milliseconds_uses_per_weekday_settings()
    {
        var settings = TimeGuardSettings.CreateDefault();
        settings.SetLimit(DayOfWeek.Monday, 45);
        settings.SetLimit(DayOfWeek.Tuesday, 180);

        Assert.Equal(2_700_000, UsageLedger.GetLimitMs(settings, new DateOnly(2026, 12, 21)));
        Assert.Equal(10_800_000, UsageLedger.GetLimitMs(settings, new DateOnly(2026, 12, 22)));
    }

    [Fact]
    public void GetLimitMs_rejects_null_settings()
    {
        Assert.Throws<ArgumentNullException>(() =>
            UsageLedger.GetLimitMs(null!, new DateOnly(2026, 12, 21)));
    }

    [Theory]
    [InlineData(1000, 900, 100)]
    [InlineData(1000, 1000, 0)]
    [InlineData(1000, 1500, 0)]
    [InlineData(0, 0, 0)]
    public void Remaining_never_goes_negative(long limitMs, long spentMs, long expected)
    {
        Assert.Equal(expected, UsageLedger.GetRemainingMs(limitMs, spentMs));
    }

    [Fact]
    public void Consume_spends_within_limit_and_tracks_each_app()
    {
        var state = NewState();
        const long limitMs = 10_800_000;

        Assert.Equal(1000, UsageLedger.Consume(state, limitMs, AppA, 1000));
        Assert.Equal(2000, UsageLedger.Consume(state, limitMs, AppB, 2000));
        Assert.Equal(500, UsageLedger.Consume(state, limitMs, AppA, 500));

        Assert.Equal(3500, state.SpentMs);
        Assert.Equal(1500, state.SpentByAppMs[AppA]);
        Assert.Equal(2000, state.SpentByAppMs[AppB]);
    }

    [Fact]
    public void Consume_is_capped_at_remaining()
    {
        var state = NewState();
        UsageLedger.Consume(state, 1000, AppA, 900);

        Assert.Equal(100, UsageLedger.Consume(state, 1000, AppA, 500));
        Assert.Equal(1000, state.SpentMs);
        Assert.Equal(1000, state.SpentByAppMs[AppA]);

        Assert.Equal(0, UsageLedger.Consume(state, 1000, AppA, 1));
        Assert.Equal(1000, state.SpentMs);
    }

    [Fact]
    public void Consume_does_nothing_when_spent_already_exceeds_limit()
    {
        var state = NewState();
        state.SpentMs = 1500;
        state.SpentByAppMs[AppA] = 1500;

        Assert.Equal(0, UsageLedger.Consume(state, 1000, AppA, 500));
        Assert.Equal(1500, state.SpentMs);
        Assert.Equal(1500, state.SpentByAppMs[AppA]);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-100)]
    public void Consume_ignores_non_positive_request(long requestedMs)
    {
        var state = NewState();

        Assert.Equal(0, UsageLedger.Consume(state, 1000, AppA, requestedMs));
        Assert.Equal(0, state.SpentMs);
        Assert.Empty(state.SpentByAppMs);
    }

    [Fact]
    public void Consume_validates_arguments()
    {
        var state = NewState();

        Assert.Throws<ArgumentNullException>(() => UsageLedger.Consume(null!, 1000, AppA, 10));
        Assert.ThrowsAny<ArgumentException>(() => UsageLedger.Consume(state, 1000, " ", 10));
    }

    [Fact]
    public void ResetUsage_clears_spent_and_per_app_breakdown()
    {
        var state = NewState();
        state.SpentMs = 5000;
        state.BonusMs = 900_000;
        state.SpentByAppMs[AppA] = 3000;
        state.SpentByAppMs[AppB] = 2000;

        UsageLedger.ResetUsage(state);

        Assert.Equal(0, state.SpentMs);
        Assert.Equal(0, state.BonusMs);
        Assert.Empty(state.SpentByAppMs);
    }

    [Fact]
    public void ResetUsage_validates_arguments()
    {
        Assert.Throws<ArgumentNullException>(() => UsageLedger.ResetUsage(null!));
    }

    [Fact]
    public void Snapshot_is_a_copy()
    {
        var state = NewState();
        state.SpentMs = 1000;
        state.SpentByAppMs[AppA] = 1000;

        var snapshot = UsageLedger.SnapshotByApp(state);
        state.SpentByAppMs[AppA] = 2000;
        state.SpentByAppMs[AppB] = 500;

        Assert.Equal(1000, snapshot[AppA]);
        Assert.False(snapshot.ContainsKey(AppB));
        Assert.Throws<ArgumentNullException>(() => UsageLedger.SnapshotByApp(null!));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1000, 0)]
    [InlineData(15000, 2)]
    [InlineData(24900, 2)]
    [InlineData(25000, 3)]
    public void ToMilliseconds_rounds_to_nearest(long ticks, long expectedMs)
    {
        Assert.Equal(expectedMs, UsageLedger.ToMilliseconds(TimeSpan.FromTicks(ticks)));
    }

    [Theory]
    [InlineData(10_800_000, 0, 10_800_000)]
    [InlineData(10_800_000, 900_000, 11_700_000)]
    [InlineData(0, 900_000, 900_000)]
    [InlineData(long.MaxValue, 1, long.MaxValue)]
    public void Effective_limit_adds_bonus_without_overflow(long dailyLimitMs, long bonusMs, long expected)
    {
        Assert.Equal(expected, UsageLedger.GetEffectiveLimitMs(dailyLimitMs, bonusMs));
    }

    [Fact]
    public void Effective_limit_rejects_negative_values()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => UsageLedger.GetEffectiveLimitMs(-1, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => UsageLedger.GetEffectiveLimitMs(0, -1));
    }

    [Fact]
    public void GrantBonus_accumulates_and_respects_daily_cap()
    {
        var state = NewState();

        UsageLedger.GrantBonus(state, 900_000);
        UsageLedger.GrantBonus(state, 900_000);

        Assert.Equal(1_800_000, state.BonusMs);

        state.BonusMs = TimeGuardState.MaxBonusMs - 1000;
        Assert.Equal(TimeGuardState.MaxBonusMs, state.BonusMs + 1000);
        UsageLedger.GrantBonus(state, 1000);
        Assert.Equal(TimeGuardState.MaxBonusMs, state.BonusMs);
        Assert.Throws<ArgumentOutOfRangeException>(() => UsageLedger.GrantBonus(state, 1));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void GrantBonus_rejects_non_positive_amount(long bonusMs)
    {
        var state = NewState();

        Assert.Throws<ArgumentOutOfRangeException>(() => UsageLedger.GrantBonus(state, bonusMs));
        Assert.Equal(0, state.BonusMs);
    }

    [Fact]
    public void GrantBonus_rejects_null_state()
    {
        Assert.Throws<ArgumentNullException>(() => UsageLedger.GrantBonus(null!, 1000));
    }
}
