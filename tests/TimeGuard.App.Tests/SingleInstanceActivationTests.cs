using TimeGuard.App.Core.Services;

namespace TimeGuard.App.Tests;

public sealed class SingleInstanceActivationTests
{
    [Fact]
    public void Session_names_are_scoped_by_session_id()
    {
        var first = SingleInstanceActivation.GetSessionName(1);
        var second = SingleInstanceActivation.GetSessionName(2);

        Assert.Contains(@"Local\TimeGuard.App.Activate.", first);
        Assert.NotEqual(first, second);
    }

    [Fact]
    public void Signal_before_listen_is_delivered_to_callback()
    {
        var sessionId = UniqueSessionId();
        using var activation = SingleInstanceActivation.CreateForSession(sessionId);
        using var called = new ManualResetEventSlim();

        activation.Signal();
        activation.Listen(called.Set);

        Assert.True(called.Wait(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public void Existing_instance_signal_invokes_listener()
    {
        var sessionId = UniqueSessionId();
        using var activation = SingleInstanceActivation.CreateForSession(sessionId);
        using var called = new ManualResetEventSlim();
        activation.Listen(called.Set);

        var signaled = SingleInstanceActivation.TrySignalExistingForSession(sessionId);

        Assert.True(signaled);
        Assert.True(called.Wait(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public void Signal_without_existing_instance_returns_false()
    {
        var sessionId = UniqueSessionId();

        Assert.False(SingleInstanceActivation.TrySignalExistingForSession(sessionId));
    }

    private static int UniqueSessionId() =>
        Random.Shared.Next(100_000, int.MaxValue);
}
