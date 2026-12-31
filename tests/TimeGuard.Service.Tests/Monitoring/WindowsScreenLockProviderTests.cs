using TimeGuard.Service.Monitoring;
using TimeGuard.Service.Tests.Enforcement;
using TimeGuard.Windows;

namespace TimeGuard.Service.Tests.Monitoring;

public sealed class WindowsScreenLockProviderTests
{
    private const int Active = WindowsSessionNativeMethods.WtsActive;
    private const int Disconnected = WindowsSessionNativeMethods.WtsDisconnected;
    private const int UnlockedFlag = 1;
    private const int LockedFlag = 0;

    [Fact]
    public void Active_session_with_unlock_flag_is_not_locked()
    {
        var api = new FakeWindowsSessionLockApi
        {
            Result = new WindowsSessionLockState(Active, UnlockedFlag),
        };
        var provider = new WindowsScreenLockProvider(api);

        var locked = provider.IsScreenLocked(1);

        Assert.False(locked);
        Assert.Equal([1], api.Requests);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public void Active_session_without_unlock_flag_is_locked(int flags)
    {
        var api = new FakeWindowsSessionLockApi
        {
            Result = new WindowsSessionLockState(Active, flags),
        };
        var provider = new WindowsScreenLockProvider(api);

        Assert.True(provider.IsScreenLocked(1));
    }

    [Fact]
    public void Disconnected_session_is_locked_even_with_unlock_flag()
    {
        var api = new FakeWindowsSessionLockApi
        {
            Result = new WindowsSessionLockState(Disconnected, UnlockedFlag),
        };
        var provider = new WindowsScreenLockProvider(api);

        Assert.True(provider.IsScreenLocked(1));
    }

    [Fact]
    public void Unknown_session_state_is_treated_as_locked()
    {
        var api = new FakeWindowsSessionLockApi { Result = null };
        var provider = new WindowsScreenLockProvider(api);

        Assert.True(provider.IsScreenLocked(1));
        Assert.Equal([1], api.Requests);
    }

    [Fact]
    public void Unknown_state_warning_is_throttled()
    {
        var api = new FakeWindowsSessionLockApi { Result = null };
        var logger = new RecordingLogger<WindowsScreenLockProvider>();
        var time = new MonitoringFixedTimeProvider();
        var provider = new WindowsScreenLockProvider(api, logger, time, TimeSpan.FromMinutes(1));

        provider.IsScreenLocked(1);
        provider.IsScreenLocked(1);

        Assert.Single(logger.Entries);

        time.UtcNow = time.UtcNow.AddMinutes(1);
        provider.IsScreenLocked(1);

        Assert.Equal(2, logger.Entries.Count);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Invalid_session_id_is_rejected(int sessionId)
    {
        var provider = new WindowsScreenLockProvider(new FakeWindowsSessionLockApi());

        Assert.Throws<ArgumentOutOfRangeException>(() => provider.IsScreenLocked(sessionId));
    }

    [Fact]
    public void Internal_constructor_rejects_null_api()
    {
        Assert.Throws<ArgumentNullException>(() => new WindowsScreenLockProvider((IWindowsSessionLockApi)null!));
    }
}
