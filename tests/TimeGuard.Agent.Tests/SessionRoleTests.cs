using TimeGuard.Agent;

namespace TimeGuard.Agent.Tests;

public sealed class SessionRoleTests
{
    [Theory]
    [InlineData(true, AgentSessionRole.ParentAdministrator)]
    [InlineData(false, AgentSessionRole.Child)]
    public void Policy_maps_administrator_flag_to_role(
        bool isAdministrator,
        AgentSessionRole expected)
    {
        Assert.Equal(expected, SessionRolePolicy.Resolve(isAdministrator));
    }

    [Theory]
    [InlineData(true, AgentSessionRole.ParentAdministrator)]
    [InlineData(false, AgentSessionRole.Child)]
    public void Session_info_exposes_resolved_role(
        bool isAdministrator,
        AgentSessionRole expected)
    {
        var info = new AgentSessionInfo(2, @"TESTPC\TestUser", "S-1-5-21-1", isAdministrator);

        Assert.Equal(expected, info.Role);
        Assert.Equal(2, info.SessionId);
        Assert.Equal(@"TESTPC\TestUser", info.UserName);
        Assert.Equal("S-1-5-21-1", info.Sid);
        Assert.Equal(isAdministrator, info.IsAdministrator);
    }
}
