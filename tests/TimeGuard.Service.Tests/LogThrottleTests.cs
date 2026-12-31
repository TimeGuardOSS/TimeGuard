using TimeGuard.Service.Logging;

namespace TimeGuard.Service.Tests;

public sealed class LogThrottleTests
{
    private sealed class MutableTimeProvider : TimeProvider
    {
        public DateTimeOffset UtcNow { get; set; } = new(2026, 12, 25, 10, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => UtcNow;

        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }

    [Fact]
    public void Suppresses_repeats_within_interval_and_allows_them_after()
    {
        var time = new MutableTimeProvider();
        var throttle = new LogThrottle(TimeSpan.FromMinutes(1), time);

        Assert.True(throttle.ShouldLog("a"));
        Assert.False(throttle.ShouldLog("a"));
        Assert.True(throttle.ShouldLog("b"));
        Assert.False(throttle.ShouldLog("a"));

        time.UtcNow = time.UtcNow.AddSeconds(59);
        Assert.False(throttle.ShouldLog("a"));

        time.UtcNow = time.UtcNow.AddSeconds(1);
        Assert.True(throttle.ShouldLog("a"));
        Assert.False(throttle.ShouldLog("a"));
    }

    [Fact]
    public void Logs_when_clock_rolls_back()
    {
        var time = new MutableTimeProvider();
        var throttle = new LogThrottle(TimeSpan.FromMinutes(1), time);

        Assert.True(throttle.ShouldLog("a"));
        time.UtcNow = time.UtcNow.AddMinutes(-5);
        Assert.True(throttle.ShouldLog("a"));
    }

    [Fact]
    public void Rejects_non_positive_interval_and_blank_key()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new LogThrottle(TimeSpan.Zero));
        Assert.Throws<ArgumentOutOfRangeException>(() => new LogThrottle(TimeSpan.FromSeconds(-1)));

        var throttle = new LogThrottle();
        Assert.ThrowsAny<ArgumentException>(() => throttle.ShouldLog(" "));
    }
}
