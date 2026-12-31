using TimeGuard.Agent;
using TimeGuard.Agent.Interop;

namespace TimeGuard.Agent.Tests.Interop;

public sealed class WindowsSessionRoleProviderTests
{
    [Fact]
    public void Administrator_account_resolves_to_parent_role()
    {
        var api = new FakeWindowsSessionRoleApi
        {
            CurrentSessionId = 1,
            Account = new WindowsAccountInfo(
                @"TESTPC\TestAdmin",
                "S-1-5-21-1000-2000-3000-500",
                IsAdministrator: true),
        };
        var provider = new WindowsSessionRoleProvider(api);

        var session = provider.GetCurrentSession();

        Assert.Equal(1, session.SessionId);
        Assert.Equal(@"TESTPC\TestAdmin", session.UserName);
        Assert.Equal("S-1-5-21-1000-2000-3000-500", session.Sid);
        Assert.True(session.IsAdministrator);
        Assert.Equal(AgentSessionRole.ParentAdministrator, session.Role);
    }

    [Fact]
    public void Non_administrator_account_resolves_to_child_role()
    {
        var api = new FakeWindowsSessionRoleApi
        {
            CurrentSessionId = 2,
            Account = new WindowsAccountInfo(
                @"TESTPC\TestChild",
                "S-1-5-21-1000-2000-3000-1001",
                IsAdministrator: false),
        };
        var provider = new WindowsSessionRoleProvider(api);

        var session = provider.GetCurrentSession();

        Assert.Equal(2, session.SessionId);
        Assert.Equal(@"TESTPC\TestChild", session.UserName);
        Assert.Equal("S-1-5-21-1000-2000-3000-1001", session.Sid);
        Assert.False(session.IsAdministrator);
        Assert.Equal(AgentSessionRole.Child, session.Role);
    }

    [Fact]
    public void Unknown_account_falls_back_to_child_role()
    {
        var api = new FakeWindowsSessionRoleApi
        {
            CurrentSessionId = 2,
            Account = null,
        };
        var provider = new WindowsSessionRoleProvider(api);

        var session = provider.GetCurrentSession();

        Assert.Equal(2, session.SessionId);
        Assert.Equal(string.Empty, session.UserName);
        Assert.Null(session.Sid);
        Assert.False(session.IsAdministrator);
        Assert.Equal(AgentSessionRole.Child, session.Role);
    }

    [Fact]
    public void Unknown_session_id_falls_back_to_zero()
    {
        var api = new FakeWindowsSessionRoleApi
        {
            CurrentSessionId = null,
            Account = new WindowsAccountInfo(@"TESTPC\TestAdmin", null, IsAdministrator: true),
        };
        var provider = new WindowsSessionRoleProvider(api);

        var session = provider.GetCurrentSession();

        Assert.Equal(0, session.SessionId);
        Assert.Equal(AgentSessionRole.ParentAdministrator, session.Role);
    }

    [Fact]
    public void Constructor_rejects_null_api()
    {
        Assert.Throws<ArgumentNullException>(
            () => new WindowsSessionRoleProvider(null!));
    }
}
