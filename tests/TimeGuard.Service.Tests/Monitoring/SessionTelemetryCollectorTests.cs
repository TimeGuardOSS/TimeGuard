using TimeGuard.Service.Monitoring;

namespace TimeGuard.Service.Tests.Monitoring;

public sealed class SessionTelemetryCollectorTests
{
    private const string Game = @"C:\Games\game.exe";
    private const string Hash = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";

    [Fact]
    public void Capture_returns_foreground_app_hash_and_unlocked_state()
    {
        var time = new MonitoringFixedTimeProvider();
        var foreground = new FakeForegroundAppProvider();
        foreground.Apps[1] = new ForegroundAppInfo(1, 42, Game, Hash);
        var screenLock = new FakeScreenLockProvider();
        var collector = new SessionTelemetryCollector(foreground, screenLock, time);

        var report = collector.Capture(1);

        Assert.Equal(1, report.SessionId);
        Assert.Equal(Game, report.ForegroundPath);
        Assert.Equal(Hash, report.ForegroundSha256);
        Assert.Equal(42, report.ForegroundProcessId);
        Assert.False(report.ScreenLocked);
        Assert.Equal(time.UtcNow, report.ReceivedAt);
        Assert.Equal([1], foreground.Requests);
        Assert.Equal([1], screenLock.Requests);
    }

    [Fact]
    public void Capture_reports_locked_screen()
    {
        var foreground = new FakeForegroundAppProvider();
        foreground.Apps[1] = new ForegroundAppInfo(1, 42, Game);
        var screenLock = new FakeScreenLockProvider();
        screenLock.Locked[1] = true;
        var collector = new SessionTelemetryCollector(foreground, screenLock);

        var report = collector.Capture(1);

        Assert.True(report.ScreenLocked);
        Assert.Equal(Game, report.ForegroundPath);
    }

    [Fact]
    public void Capture_without_foreground_app_returns_null_path_and_hash()
    {
        var foreground = new FakeForegroundAppProvider();
        var screenLock = new FakeScreenLockProvider();
        var collector = new SessionTelemetryCollector(foreground, screenLock);

        var report = collector.Capture(2);

        Assert.Equal(2, report.SessionId);
        Assert.Null(report.ForegroundPath);
        Assert.Null(report.ForegroundSha256);
        Assert.Null(report.ForegroundProcessId);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Capture_normalizes_blank_foreground_path_and_hash_to_null(string? path)
    {
        var foreground = new FakeForegroundAppProvider();
        foreground.Apps[1] = new ForegroundAppInfo(1, 42, path, "   ");
        var collector = new SessionTelemetryCollector(foreground, new FakeScreenLockProvider());

        var report = collector.Capture(1);

        Assert.Null(report.ForegroundPath);
        Assert.Null(report.ForegroundSha256);
        Assert.Null(report.ForegroundProcessId);
    }

    [Fact]
    public void Capture_drops_hash_when_path_is_absent()
    {
        var foreground = new FakeForegroundAppProvider();
        foreground.Apps[1] = new ForegroundAppInfo(1, 42, null, Hash);
        var collector = new SessionTelemetryCollector(foreground, new FakeScreenLockProvider());

        var report = collector.Capture(1);

        Assert.Null(report.ForegroundPath);
        Assert.Null(report.ForegroundSha256);
        Assert.Null(report.ForegroundProcessId);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Capture_rejects_invalid_session_id(int sessionId)
    {
        var collector = new SessionTelemetryCollector(
            new FakeForegroundAppProvider(),
            new FakeScreenLockProvider());

        Assert.Throws<ArgumentOutOfRangeException>(() => collector.Capture(sessionId));
    }

    [Fact]
    public void Constructor_validates_arguments()
    {
        var foreground = new FakeForegroundAppProvider();
        var screenLock = new FakeScreenLockProvider();

        Assert.Throws<ArgumentNullException>(() => new SessionTelemetryCollector(null!, screenLock));
        Assert.Throws<ArgumentNullException>(() => new SessionTelemetryCollector(foreground, null!));
    }
}
