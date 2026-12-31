using TimeGuard.Agent;

namespace TimeGuard.Agent.Tests;

public sealed class AgentTelemetryCollectorTests
{
    private const string ValidHash = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";

    [Fact]
    public void Capture_returns_foreground_path_normalized_hash_and_lock_state()
    {
        var foreground = new FakeForegroundApplicationSource
        {
            Application = new ForegroundApplication(
                @"  C:\Games\game.exe  ",
                "  " + ValidHash.ToUpperInvariant() + "  ",
                4242),
        };
        var screenLock = new FakeScreenLockSource { Locked = true };
        var collector = new AgentTelemetryCollector(foreground, screenLock);

        var request = collector.Capture();

        Assert.Equal(@"C:\Games\game.exe", request.ForegroundPath);
        Assert.Equal(ValidHash, request.ForegroundSha256);
        Assert.Equal(4242, request.ForegroundProcessId);
        Assert.True(request.ScreenLocked);
        Assert.Equal(1, foreground.Calls);
        Assert.Equal(1, screenLock.Calls);
    }

    [Fact]
    public void Capture_returns_null_path_and_hash_when_no_foreground_application()
    {
        var foreground = new FakeForegroundApplicationSource { Application = null };
        var screenLock = new FakeScreenLockSource();
        var collector = new AgentTelemetryCollector(foreground, screenLock);

        var request = collector.Capture();

        Assert.Null(request.ForegroundPath);
        Assert.Null(request.ForegroundSha256);
        Assert.Null(request.ForegroundProcessId);
        Assert.False(request.ScreenLocked);
    }

    [Fact]
    public void Capture_treats_blank_path_as_no_foreground_application()
    {
        var foreground = new FakeForegroundApplicationSource
        {
            Application = new ForegroundApplication("   ", ValidHash, 42),
        };
        var collector = new AgentTelemetryCollector(foreground, new FakeScreenLockSource());

        var request = collector.Capture();

        Assert.Null(request.ForegroundPath);
        Assert.Null(request.ForegroundSha256);
        Assert.Null(request.ForegroundProcessId);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    [InlineData(-5)]
    public void Capture_drops_missing_or_invalid_process_id_but_keeps_path(int? processId)
    {
        var foreground = new FakeForegroundApplicationSource
        {
            Application = new ForegroundApplication(@"C:\Games\game.exe", null, processId),
        };
        var collector = new AgentTelemetryCollector(foreground, new FakeScreenLockSource());

        var request = collector.Capture();

        Assert.Equal(@"C:\Games\game.exe", request.ForegroundPath);
        Assert.Null(request.ForegroundProcessId);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("abc")]
    [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    [InlineData("zzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzz")]
    public void Capture_drops_missing_or_invalid_hash_but_keeps_path(string? hash)
    {
        var foreground = new FakeForegroundApplicationSource
        {
            Application = new ForegroundApplication(@"C:\Games\game.exe", hash),
        };
        var collector = new AgentTelemetryCollector(foreground, new FakeScreenLockSource());

        var request = collector.Capture();

        Assert.Equal(@"C:\Games\game.exe", request.ForegroundPath);
        Assert.Null(request.ForegroundSha256);
    }

    [Fact]
    public void Capture_propagates_source_errors()
    {
        var foreground = new FakeForegroundApplicationSource
        {
            Error = new InvalidOperationException("source failed"),
        };
        var collector = new AgentTelemetryCollector(foreground, new FakeScreenLockSource());

        Assert.Throws<InvalidOperationException>(() => collector.Capture());
    }

    [Fact]
    public void Capture_reports_locked_screen_when_no_application()
    {
        var foreground = new FakeForegroundApplicationSource { Application = null };
        var screenLock = new FakeScreenLockSource { Locked = true };
        var collector = new AgentTelemetryCollector(foreground, screenLock);

        var request = collector.Capture();

        Assert.Null(request.ForegroundPath);
        Assert.True(request.ScreenLocked);
    }
}
