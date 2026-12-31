using TimeGuard.App.Core.Services;

namespace TimeGuard.App.Tests;

public sealed class SingleInstanceGuardTests
{
    [Fact]
    public void Second_acquire_on_another_thread_fails_until_first_is_disposed()
    {
        var name = $"TimeGuard.Tests.{Guid.NewGuid():N}";
        using var first = SingleInstanceGuard.TryAcquire(name);

        Assert.NotNull(first);
        Assert.False(TryAcquireFromAnotherThread(name));

        first!.Dispose();

        Assert.True(TryAcquireFromAnotherThread(name));
    }

    [Fact]
    public void Dispose_is_idempotent()
    {
        var name = $"TimeGuard.Tests.{Guid.NewGuid():N}";
        var guard = SingleInstanceGuard.TryAcquire(name);

        Assert.NotNull(guard);
        Assert.False(TryAcquireFromAnotherThread(name));
        guard!.Dispose();
        guard.Dispose();

        Assert.True(TryAcquireFromAnotherThread(name));
    }

    [Fact]
    public void Session_names_are_scoped_by_session_id()
    {
        var first = SingleInstanceGuard.GetSessionName(1);
        var second = SingleInstanceGuard.GetSessionName(2);

        Assert.Contains(@"Local\TimeGuard.App.Agent.", first);
        Assert.NotEqual(first, second);
    }

    [Fact]
    public void Empty_name_is_rejected()
    {
        Assert.Throws<ArgumentException>(() => SingleInstanceGuard.TryAcquire(""));
        Assert.Throws<ArgumentException>(() => SingleInstanceGuard.TryAcquire("   "));
    }

    private static bool TryAcquireFromAnotherThread(string name)
    {
        var acquired = false;
        var thread = new Thread(() =>
        {
            using var guard = SingleInstanceGuard.TryAcquire(name);
            acquired = guard is not null;
        });
        thread.Start();
        thread.Join();
        return acquired;
    }
}
