using TimeGuard.Agent;

namespace TimeGuard.Agent.Tests;

public sealed class AgentLoopTests
{
    private static (
        AgentLoop Loop,
        FakeAgentServiceClient Service,
        FakeForegroundApplicationSource Foreground,
        FakeScreenLockSource ScreenLock,
        FixedAgentTimeProvider Time) Create(
        AgentOptions? options = null)
    {
        var service = new FakeAgentServiceClient();
        var foreground = new FakeForegroundApplicationSource
        {
            Application = new ForegroundApplication(@"C:\Games\game.exe", new string('a', 64)),
        };
        var screenLock = new FakeScreenLockSource();
        var time = new FixedAgentTimeProvider();
        var loop = new AgentLoop(service, foreground, screenLock, options, time);
        return (loop, service, foreground, screenLock, time);
    }

    [Fact]
    public async Task Tick_uses_independent_telemetry_and_status_intervals()
    {
        var options = new AgentOptions
        {
            TelemetryInterval = TimeSpan.FromSeconds(2),
            StatusPollInterval = TimeSpan.FromSeconds(1),
        };
        var (loop, service, _, _, time) = Create(options);

        var first = await loop.TickAsync();
        time.UtcNow += TimeSpan.FromSeconds(1);
        var second = await loop.TickAsync();
        time.UtcNow += TimeSpan.FromSeconds(1);
        var third = await loop.TickAsync();

        Assert.True(first.Telemetry.Attempted);
        Assert.True(first.Status.Attempted);

        Assert.False(second.Telemetry.Attempted);
        Assert.True(second.Status.Attempted);

        Assert.True(third.Telemetry.Attempted);
        Assert.True(third.Status.Attempted);

        Assert.Equal(2, service.TelemetryRequests.Count);
        Assert.Equal(3, service.SummaryCalls);
    }

    [Fact]
    public async Task Tick_reports_errors_without_throwing_and_recovers_next_tick()
    {
        var options = new AgentOptions
        {
            TelemetryInterval = TimeSpan.FromSeconds(1),
            StatusPollInterval = TimeSpan.FromSeconds(1),
        };
        var (loop, service, _, _, time) = Create(options);
        var fail = true;
        service.TelemetryHandler = (_, _) => fail
            ? Task.FromException<TimeGuard.Ipc.Contracts.IpcResponse>(new IOException("pipe down"))
            : Task.FromResult(TimeGuard.Ipc.Contracts.IpcResponse.Accepted());
        service.SummaryHandler = _ => fail
            ? Task.FromException<TimeGuard.Ipc.Contracts.IpcResponse>(new IOException("pipe down"))
            : Task.FromResult(AgentTestData.OkSummary(thresholds: []));

        var failed = await loop.TickAsync();
        fail = false;
        time.UtcNow += TimeSpan.FromSeconds(1);
        var recovered = await loop.TickAsync();

        Assert.IsType<IOException>(failed.Telemetry.Error);
        Assert.IsType<IOException>(failed.Status.Error);
        Assert.True(recovered.Telemetry.Succeeded);
        Assert.True(recovered.Status.Succeeded);
    }

    [Fact]
    public async Task RunAsync_runs_ticks_until_cancellation()
    {
        var service = new FakeAgentServiceClient();
        var foreground = new FakeForegroundApplicationSource();
        var screenLock = new FakeScreenLockSource();
        var time = new ManualTimeProvider();
        var options = new AgentOptions
        {
            TelemetryInterval = TimeSpan.FromSeconds(1),
            StatusPollInterval = TimeSpan.FromSeconds(1),
        };
        var loop = new AgentLoop(service, foreground, screenLock, options, time);
        using var cts = new CancellationTokenSource();
        var firstTick = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondTick = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thirdTick = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var tickCount = 0;

        var firstTimerSignal = time.NextTimerSignal();
        var runTask = loop.RunAsync(
            _ =>
            {
                var current = Interlocked.Increment(ref tickCount);
                if (current == 1)
                {
                    firstTick.TrySetResult();
                }
                else if (current == 2)
                {
                    secondTick.TrySetResult();
                }
                else if (current == 3)
                {
                    thirdTick.TrySetResult();
                    cts.Cancel();
                }

                return Task.CompletedTask;
            },
            cts.Token);

        await firstTick.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await firstTimerSignal.WaitAsync(TimeSpan.FromSeconds(5));

        var secondTimerSignal = time.NextTimerSignal();
        time.Advance(TimeSpan.FromSeconds(1));
        await secondTick.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await secondTimerSignal.WaitAsync(TimeSpan.FromSeconds(5));

        var thirdTimerSignal = time.NextTimerSignal();
        time.Advance(TimeSpan.FromSeconds(1));
        await thirdTick.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await runTask.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(3, tickCount);
        Assert.Equal(3, service.TelemetryRequests.Count);
        Assert.Equal(3, service.SummaryCalls);
    }

    [Fact]
    public async Task RunAsync_returns_immediately_when_token_already_cancelled()
    {
        var (loop, service, _, _, _) = Create();
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await loop.RunAsync(cancellationToken: cts.Token);

        Assert.Equal(0, service.SummaryCalls);
        Assert.Empty(service.TelemetryRequests);
    }
}
