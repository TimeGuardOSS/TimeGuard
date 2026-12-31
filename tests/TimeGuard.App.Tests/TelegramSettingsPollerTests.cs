using TimeGuard.App.Core.Services;

namespace TimeGuard.App.Tests;

public sealed class TelegramSettingsPollerTests
{
    [Fact]
    public async Task Unexpected_refresh_exception_completes_loop_without_unobserved_fault()
    {
        var time = new ManualAppTimeProvider();
        using var poller = new TelegramSettingsPoller(
            TimeSpan.FromSeconds(1),
            time,
            () => true,
            () => { },
            _ => Task.FromException(new InvalidOperationException("refresh failed")));

        poller.Update();
        time.Advance(TimeSpan.FromSeconds(1));
        var loop = poller.LoopTask;
        Assert.NotNull(loop);
        await loop.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(loop.IsCompletedSuccessfully);
    }

    [Fact]
    public async Task Stop_cancels_pending_poll_loop_and_dispose_is_idempotent()
    {
        var time = new ManualAppTimeProvider();
        var refreshes = 0;
        var poller = new TelegramSettingsPoller(
            TimeSpan.FromSeconds(1),
            time,
            () => true,
            () => { },
            _ =>
            {
                Interlocked.Increment(ref refreshes);
                return Task.CompletedTask;
            });

        poller.Update();
        var loop = poller.LoopTask;
        Assert.NotNull(loop);
        poller.Stop();
        await loop.WaitAsync(TimeSpan.FromSeconds(5));
        poller.Dispose();
        poller.Dispose();

        Assert.Equal(0, Volatile.Read(ref refreshes));
    }
}
