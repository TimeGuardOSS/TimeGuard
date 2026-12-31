using TimeGuard.Agent.Interop;
using TimeGuard.Windows;

namespace TimeGuard.Agent.Tests.Interop;

public sealed class WindowsScreenLockSourceTests
{
    [Fact]
    public void Active_session_with_unlock_flag_is_not_locked()
    {
        var api = new FakeWindowsSessionLockApi
        {
            CurrentSessionId = 2,
            Result = new(WindowsSessionNativeMethods.WtsActive, WindowsSessionNativeMethods.WtsSessionStateUnlock),
        };
        var source = new WindowsScreenLockSource(api);

        Assert.False(source.IsScreenLocked());
        Assert.Equal([2], api.Requests);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public void Active_session_without_unlock_flag_is_locked(int flags)
    {
        var api = new FakeWindowsSessionLockApi
        {
            CurrentSessionId = 2,
            Result = new(WindowsSessionNativeMethods.WtsActive, flags),
        };
        var source = new WindowsScreenLockSource(api);

        Assert.True(source.IsScreenLocked());
    }

    [Fact]
    public void Disconnected_session_is_locked_even_with_unlock_flag()
    {
        var api = new FakeWindowsSessionLockApi
        {
            CurrentSessionId = 2,
            Result = new(4, WindowsSessionNativeMethods.WtsSessionStateUnlock),
        };
        var source = new WindowsScreenLockSource(api);

        Assert.True(source.IsScreenLocked());
    }

    [Fact]
    public void Unknown_lock_state_is_treated_as_locked()
    {
        var api = new FakeWindowsSessionLockApi { Result = null };
        var source = new WindowsScreenLockSource(api);

        Assert.True(source.IsScreenLocked());
        Assert.Equal([2], api.Requests);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    [InlineData(-1)]
    public void Unknown_current_session_is_treated_as_locked(int? sessionId)
    {
        var api = new FakeWindowsSessionLockApi { CurrentSessionId = sessionId };
        var source = new WindowsScreenLockSource(api);

        Assert.True(source.IsScreenLocked());
        Assert.Empty(api.Requests);
    }

    [Fact]
    public void Constructor_rejects_null_api()
    {
        Assert.Throws<ArgumentNullException>(
            () => new WindowsScreenLockSource(null!));
    }
}
