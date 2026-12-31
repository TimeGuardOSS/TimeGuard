using TimeGuard.Agent;
using TimeGuard.Ipc.Contracts;

namespace TimeGuard.Agent.Tests;

public sealed class AgentTelemetryPublisherTests
{
    private const string ValidHash = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";

    private static (
        AgentTelemetryPublisher Publisher,
        FakeAgentServiceClient Service,
        FakeForegroundApplicationSource Foreground,
        FakeScreenLockSource ScreenLock,
        FixedAgentTimeProvider Time) Create(
        TimeSpan? interval = null,
        ForegroundApplication? application = null,
        bool locked = false)
    {
        var service = new FakeAgentServiceClient();
        var foreground = new FakeForegroundApplicationSource { Application = application };
        var screenLock = new FakeScreenLockSource { Locked = locked };
        var time = new FixedAgentTimeProvider();
        var options = new AgentOptions
        {
            TelemetryInterval = interval ?? TimeSpan.FromSeconds(5),
        };
        var publisher = new AgentTelemetryPublisher(service, foreground, screenLock, options, time);
        return (publisher, service, foreground, screenLock, time);
    }

    [Fact]
    public async Task Tick_sends_foreground_application_hash_and_screen_lock_state()
    {
        var (publisher, service, _, _, _) = Create(
            application: new ForegroundApplication(@"C:\Games\game.exe", ValidHash.ToUpperInvariant(), 77),
            locked: true);

        var result = await publisher.TickAsync();

        Assert.True(result.Attempted);
        Assert.True(result.Succeeded);
        Assert.Null(result.Error);
        var request = Assert.Single(service.TelemetryRequests);
        Assert.Equal(@"C:\Games\game.exe", request.ForegroundPath);
        Assert.Equal(ValidHash, request.ForegroundSha256);
        Assert.Equal(77, request.ForegroundProcessId);
        Assert.True(request.ScreenLocked);
        var response = Assert.IsType<IpcResponse>(result.Response);
        Assert.True(response.Success);
    }

    [Fact]
    public async Task Tick_sends_request_even_without_foreground_application()
    {
        var (publisher, service, _, _, _) = Create(application: null, locked: true);

        var result = await publisher.TickAsync();

        Assert.True(result.Succeeded);
        var request = Assert.Single(service.TelemetryRequests);
        Assert.Null(request.ForegroundPath);
        Assert.Null(request.ForegroundSha256);
        Assert.Null(request.ForegroundProcessId);
        Assert.True(request.ScreenLocked);
    }

    [Fact]
    public async Task Tick_skips_sending_before_interval_and_sends_at_boundary()
    {
        var (publisher, service, _, _, time) = Create(interval: TimeSpan.FromSeconds(5));

        var first = await publisher.TickAsync();
        time.UtcNow += TimeSpan.FromMilliseconds(4_999);
        var skipped = await publisher.TickAsync();
        time.UtcNow += TimeSpan.FromMilliseconds(1);
        var second = await publisher.TickAsync();

        Assert.True(first.Attempted);
        Assert.True(second.Attempted);
        Assert.False(skipped.Attempted);
        Assert.Null(skipped.Response);
        Assert.Null(skipped.Error);
        Assert.Equal(2, service.TelemetryRequests.Count);
    }

    [Fact]
    public async Task Tick_returns_transport_error_and_retries_after_interval()
    {
        var (publisher, service, _, _, time) = Create(interval: TimeSpan.FromSeconds(5));
        var attempts = 0;
        service.TelemetryHandler = (_, _) =>
        {
            attempts++;
            if (attempts == 1)
            {
                return Task.FromException<IpcResponse>(new IOException("pipe unavailable"));
            }

            return Task.FromResult(IpcResponse.Accepted());
        };

        var failed = await publisher.TickAsync();
        time.UtcNow += TimeSpan.FromSeconds(5);
        var succeeded = await publisher.TickAsync();

        Assert.True(failed.Attempted);
        Assert.False(failed.Succeeded);
        Assert.Null(failed.Response);
        var error = Assert.IsType<IOException>(failed.Error);
        Assert.Equal("pipe unavailable", error.Message);
        Assert.True(succeeded.Succeeded);
        Assert.Equal(2, service.TelemetryRequests.Count);
    }

    [Fact]
    public async Task Tick_returns_error_when_service_returns_null_response()
    {
        var (publisher, service, _, _, _) = Create();
        service.TelemetryHandler = (_, _) => Task.FromResult<IpcResponse>(null!);

        var result = await publisher.TickAsync();

        Assert.True(result.Attempted);
        Assert.False(result.Succeeded);
        Assert.Null(result.Response);
        Assert.IsType<InvalidOperationException>(result.Error);
    }

    [Fact]
    public async Task Tick_returns_non_success_response_without_error()
    {
        var (publisher, service, _, _, _) = Create();
        service.TelemetryHandler = (_, _) =>
            Task.FromResult(IpcResponse.Error("access-denied", "Нет доступа"));

        var result = await publisher.TickAsync();

        Assert.True(result.Attempted);
        Assert.False(result.Succeeded);
        Assert.Null(result.Error);
        Assert.Equal("access-denied", result.Response?.ErrorCode);
    }

    [Fact]
    public async Task Tick_returns_capture_error_without_calling_service()
    {
        var (publisher, service, foreground, _, _) = Create();
        foreground.Error = new InvalidOperationException("foreground failed");

        var result = await publisher.TickAsync();

        Assert.True(result.Attempted);
        Assert.False(result.Succeeded);
        Assert.IsType<InvalidOperationException>(result.Error);
        Assert.Null(result.Response);
        Assert.Empty(service.TelemetryRequests);
    }

    [Fact]
    public async Task Tick_propagates_cancellation()
    {
        var (publisher, service, _, _, _) = Create();
        using var cts = new CancellationTokenSource();
        service.TelemetryHandler = (_, token) =>
        {
            cts.Cancel();
            return Task.FromException<IpcResponse>(new OperationCanceledException(token));
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => publisher.TickAsync(cts.Token));
    }
}
