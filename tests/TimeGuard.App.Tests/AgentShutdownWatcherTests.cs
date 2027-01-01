using System.Threading;
using TimeGuard.App.Core.Services;

namespace TimeGuard.App.Tests;

public sealed class AgentShutdownWatcherTests
{
    [Fact]
    public void Invokes_callback_when_existing_event_is_signaled()
    {
        var (owner, opened) = CreateSignalPair();
        using var _ = owner;
        var source = new FakeShutdownEventSource(opened);
        using var called = new ManualResetEventSlim();
        using var watcher = new AgentShutdownWatcher(
            source,
            called.Set,
            TimeSpan.FromMilliseconds(10));

        owner.Set();

        Assert.True(called.Wait(TimeSpan.FromSeconds(5)));
        Assert.Equal(1, source.OpenCalls);
    }

    [Fact]
    public void Retries_until_shutdown_event_appears()
    {
        var (owner, opened) = CreateSignalPair();
        using var _ = owner;
        var source = new FakeShutdownEventSource(opened, missingAttempts: 3);
        using var called = new ManualResetEventSlim();
        using var watcher = new AgentShutdownWatcher(
            source,
            called.Set,
            TimeSpan.FromMilliseconds(10));

        owner.Set();

        Assert.True(called.Wait(TimeSpan.FromSeconds(5)));
        Assert.Equal(4, source.OpenCalls);
    }

    [Fact]
    public void Disposing_watcher_prevents_callback()
    {
        var (owner, opened) = CreateSignalPair();
        using var _ = owner;
        var source = new FakeShutdownEventSource(opened);
        var calls = 0;
        var watcher = new AgentShutdownWatcher(
            source,
            () => Interlocked.Increment(ref calls),
            TimeSpan.FromMilliseconds(10));
        Assert.True(SpinWait.SpinUntil(() => source.OpenCalls > 0, TimeSpan.FromSeconds(5)));

        watcher.Dispose();
        owner.Set();
        Thread.Sleep(100);

        Assert.Equal(0, Volatile.Read(ref calls));
    }

    private static (EventWaitHandle Owner, EventWaitHandle Opened) CreateSignalPair()
    {
        var name = $@"Local\TimeGuard.App.Tests.Shutdown.{Guid.NewGuid():N}";
        var owner = new EventWaitHandle(false, EventResetMode.ManualReset, name);
        var opened = EventWaitHandle.OpenExisting(name);
        return (owner, opened);
    }

    private sealed class FakeShutdownEventSource : IAgentShutdownEventSource
    {
        private readonly WaitHandle _signal;
        private int _remainingMissingAttempts;
        private int _openCalls;

        public FakeShutdownEventSource(WaitHandle signal, int missingAttempts = 0)
        {
            _signal = signal;
            _remainingMissingAttempts = missingAttempts;
        }

        public int OpenCalls => Volatile.Read(ref _openCalls);

        public WaitHandle? TryOpen()
        {
            Interlocked.Increment(ref _openCalls);
            if (Interlocked.Decrement(ref _remainingMissingAttempts) >= 0)
            {
                return null;
            }

            return _signal;
        }
    }
}
