namespace TimeGuard.Core.Tests;

public class MonitoredSessionPolicyTests
{
    [Fact]
    public void Non_admin_interactive_session_is_monitored()
    {
        var session = new UserSessionInfo(1, @"TESTPC\Child", IsAdministrator: false, IsInteractive: true);

        Assert.True(MonitoredSessionPolicy.IsMonitored(session));
    }

    [Fact]
    public void Administrator_session_is_ignored()
    {
        var session = new UserSessionInfo(2, @"TESTPC\Parent", IsAdministrator: true, IsInteractive: true);

        Assert.False(MonitoredSessionPolicy.IsMonitored(session));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Service_session_and_invalid_ids_are_ignored(int sessionId)
    {
        var session = new UserSessionInfo(sessionId, @"TESTPC\Child", IsAdministrator: false, IsInteractive: true);

        Assert.False(MonitoredSessionPolicy.IsMonitored(session));
    }

    [Fact]
    public void Non_interactive_session_is_ignored()
    {
        var session = new UserSessionInfo(1, @"TESTPC\Child", IsAdministrator: false, IsInteractive: false);

        Assert.False(MonitoredSessionPolicy.IsMonitored(session));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Session_without_user_name_is_ignored(string userName)
    {
        var session = new UserSessionInfo(1, userName, IsAdministrator: false, IsInteractive: true);

        Assert.False(MonitoredSessionPolicy.IsMonitored(session));
    }

    [Fact]
    public void Null_session_is_ignored()
    {
        Assert.False(MonitoredSessionPolicy.IsMonitored(null));
    }

    [Fact]
    public void GetMonitoredSessionIds_filters_and_deduplicates()
    {
        var sessions = new[]
        {
            new UserSessionInfo(1, @"TESTPC\Child", IsAdministrator: false, IsInteractive: true),
            new UserSessionInfo(1, @"TESTPC\Child", IsAdministrator: false, IsInteractive: true),
            new UserSessionInfo(2, @"TESTPC\Parent", IsAdministrator: true, IsInteractive: true),
            new UserSessionInfo(0, @"TESTPC\Child", IsAdministrator: false, IsInteractive: true),
            new UserSessionInfo(3, @"TESTPC\Other", IsAdministrator: false, IsInteractive: true),
            new UserSessionInfo(4, @"TESTPC\Background", IsAdministrator: false, IsInteractive: false),
        };

        var ids = MonitoredSessionPolicy.GetMonitoredSessionIds(sessions);

        Assert.Equal([1, 3], ids.OrderBy(id => id).ToArray());
        Assert.Equal(2, ids.Count);
    }

    [Fact]
    public void GetMonitoredSessionIds_rejects_null_list()
    {
        Assert.Throws<ArgumentNullException>(() => MonitoredSessionPolicy.GetMonitoredSessionIds(null!));
    }
}
