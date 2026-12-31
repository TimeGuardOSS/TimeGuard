using TimeGuard.Core;
using TimeGuard.Service.Monitoring;
using TimeGuard.Service.Tests.Enforcement;
using TimeGuard.Windows;

namespace TimeGuard.Service.Tests.Monitoring;

public sealed class WindowsUserSessionProviderTests
{
    private static FakeWindowsSessionApi NewApi()
    {
        var api = new FakeWindowsSessionApi();
        api.Accounts[1] = new WindowsSessionAccount(@"TESTPC\Child", "S-1-5-21-1001", IsAdministrator: false);
        api.Accounts[2] = new WindowsSessionAccount(@"TESTPC\Parent", "S-1-5-21-500", IsAdministrator: true);
        api.Accounts[4] = new WindowsSessionAccount(@"TESTPC\Child2", "S-1-5-21-1002", IsAdministrator: false);
        return api;
    }

    [Fact]
    public void GetSessions_maps_active_and_disconnected_sessions_with_admin_and_sid()
    {
        var api = NewApi();
        api.Sessions =
        [
            new RawWindowsSession(2, "rdp-tcp", WindowsSessionNativeMethods.WtsActive),
            new RawWindowsSession(1, "console", WindowsSessionNativeMethods.WtsActive),
            new RawWindowsSession(4, "rdp-tcp#1", WindowsSessionNativeMethods.WtsDisconnected),
        ];
        var provider = new WindowsUserSessionProvider(api);

        var sessions = provider.GetSessions();

        Assert.Equal([1, 2, 4], sessions.Select(session => session.SessionId).ToArray());
        Assert.Equal(
            [
                new UserSessionInfo(1, @"TESTPC\Child", false, true, "S-1-5-21-1001"),
                new UserSessionInfo(2, @"TESTPC\Parent", true, true, "S-1-5-21-500"),
                new UserSessionInfo(4, @"TESTPC\Child2", false, false, "S-1-5-21-1002"),
            ],
            sessions);
    }

    [Fact]
    public void GetSessions_skips_session_zero_service_and_non_user_states()
    {
        var api = NewApi();
        api.Accounts[0] = new WindowsSessionAccount(@"NT AUTHORITY\SYSTEM", "S-1-5-18", IsAdministrator: true);
        api.Accounts[3] = new WindowsSessionAccount(@"TESTPC\Idle", "S-1-5-21-2000", IsAdministrator: false);
        api.Accounts[5] = new WindowsSessionAccount(@"TESTPC\Listen", "S-1-5-21-3000", IsAdministrator: false);
        api.Sessions =
        [
            new RawWindowsSession(0, "services", WindowsSessionNativeMethods.WtsActive),
            new RawWindowsSession(3, "console", 5),
            new RawWindowsSession(5, "rdp-tcp", 6),
            new RawWindowsSession(1, "console", WindowsSessionNativeMethods.WtsActive),
        ];
        var provider = new WindowsUserSessionProvider(api);

        var sessions = provider.GetSessions();

        var session = Assert.Single(sessions);
        Assert.Equal(1, session.SessionId);
        Assert.Equal([1], api.AccountRequests);
    }

    [Fact]
    public void GetSessions_skips_session_when_account_cannot_be_resolved()
    {
        var api = NewApi();
        api.Sessions =
        [
            new RawWindowsSession(1, "console", WindowsSessionNativeMethods.WtsActive),
            new RawWindowsSession(9, "rdp-tcp", WindowsSessionNativeMethods.WtsActive),
        ];
        var provider = new WindowsUserSessionProvider(api);

        var sessions = provider.GetSessions();

        Assert.Equal(1, Assert.Single(sessions).SessionId);
        Assert.Equal([1, 9], api.AccountRequests);
    }

    [Fact]
    public void GetSessions_skips_account_with_blank_user_name()
    {
        var api = new FakeWindowsSessionApi();
        api.Accounts[1] = new WindowsSessionAccount("   ", "S-1-5-21-1", IsAdministrator: false);
        api.Sessions = [new RawWindowsSession(1, "console", WindowsSessionNativeMethods.WtsActive)];
        var provider = new WindowsUserSessionProvider(api);

        Assert.Empty(provider.GetSessions());
    }

    [Fact]
    public void GetSessions_deduplicates_session_ids_and_queries_account_once()
    {
        var api = NewApi();
        api.Sessions =
        [
            new RawWindowsSession(1, "console", WindowsSessionNativeMethods.WtsActive),
            new RawWindowsSession(1, "console", WindowsSessionNativeMethods.WtsActive),
        ];
        var provider = new WindowsUserSessionProvider(api);

        var sessions = provider.GetSessions();

        Assert.Single(sessions);
        Assert.Equal([1], api.AccountRequests);
    }

    [Fact]
    public void GetSessions_caches_account_within_ttl_and_refreshes_after_it()
    {
        var api = NewApi();
        api.Sessions = [new RawWindowsSession(1, "console", WindowsSessionNativeMethods.WtsActive)];
        var time = new MonitoringFixedTimeProvider();
        var provider = new WindowsUserSessionProvider(
            api,
            timeProvider: time,
            accountCacheDuration: TimeSpan.FromSeconds(30));

        provider.GetSessions();
        provider.GetSessions();
        Assert.Single(api.AccountRequests);

        time.UtcNow = time.UtcNow.AddSeconds(29);
        provider.GetSessions();
        Assert.Single(api.AccountRequests);

        time.UtcNow = time.UtcNow.AddSeconds(1);
        provider.GetSessions();
        Assert.Equal(2, api.AccountRequests.Count);
    }

    [Fact]
    public void GetSessions_invalidates_account_cache_when_session_list_changes()
    {
        var api = NewApi();
        api.Sessions = [new RawWindowsSession(1, "console", WindowsSessionNativeMethods.WtsActive)];
        var time = new MonitoringFixedTimeProvider();
        var provider = new WindowsUserSessionProvider(
            api,
            timeProvider: time,
            accountCacheDuration: TimeSpan.FromMinutes(5));

        provider.GetSessions();
        provider.GetSessions();
        Assert.Equal([1], api.AccountRequests);

        api.Sessions = [new RawWindowsSession(1, "console", WindowsSessionNativeMethods.WtsDisconnected)];
        provider.GetSessions();

        Assert.Equal([1, 1], api.AccountRequests);
    }

    [Fact]
    public void GetSessions_caches_unresolved_account_until_ttl()
    {
        var api = new FakeWindowsSessionApi();
        api.Sessions = [new RawWindowsSession(9, "rdp-tcp", WindowsSessionNativeMethods.WtsActive)];
        var time = new MonitoringFixedTimeProvider();
        var provider = new WindowsUserSessionProvider(
            api,
            timeProvider: time,
            accountCacheDuration: TimeSpan.FromSeconds(30));

        provider.GetSessions();
        provider.GetSessions();
        Assert.Single(api.AccountRequests);

        time.UtcNow = time.UtcNow.AddSeconds(30);
        provider.GetSessions();
        Assert.Equal(2, api.AccountRequests.Count);
    }

    [Fact]
    public void Constructor_rejects_non_positive_account_cache_duration()
    {
        var api = NewApi();
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new WindowsUserSessionProvider(api, accountCacheDuration: TimeSpan.Zero));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new WindowsUserSessionProvider(api, accountCacheDuration: TimeSpan.FromSeconds(-1)));
    }

    [Fact]
    public void GetSessions_throttles_repeated_account_warnings()
    {
        var api = new FakeWindowsSessionApi();
        api.Sessions = [new RawWindowsSession(9, "rdp-tcp", WindowsSessionNativeMethods.WtsActive)];
        var logger = new RecordingLogger<WindowsUserSessionProvider>();
        var time = new MonitoringFixedTimeProvider();
        var provider = new WindowsUserSessionProvider(api, logger, time, TimeSpan.FromMinutes(1));

        provider.GetSessions();
        provider.GetSessions();

        Assert.Single(logger.Entries);

        time.UtcNow = time.UtcNow.AddMinutes(1);
        provider.GetSessions();

        Assert.Equal(2, logger.Entries.Count);
    }

    [Fact]
    public void GetSessions_returns_empty_for_empty_enumeration()
    {
        var api = new FakeWindowsSessionApi();
        var provider = new WindowsUserSessionProvider(api);

        Assert.Empty(provider.GetSessions());
        Assert.Empty(api.AccountRequests);
    }

    [Fact]
    public void Internal_constructor_rejects_null_api()
    {
        Assert.Throws<ArgumentNullException>(() => new WindowsUserSessionProvider((IWindowsSessionApi)null!));
    }
}
