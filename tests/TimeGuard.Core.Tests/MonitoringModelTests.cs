using TimeGuard.Core;

namespace TimeGuard.Core.Tests;

public sealed class MonitoringModelTests
{
    [Fact]
    public void UserSessionInfo_keeps_optional_sid_and_defaults_to_null()
    {
        var withoutSid = new UserSessionInfo(1, @"TESTPC\Child", false, true);
        var withSid = new UserSessionInfo(1, @"TESTPC\Child", false, true, "S-1-5-21-1");

        Assert.Null(withoutSid.Sid);
        Assert.Equal("S-1-5-21-1", withSid.Sid);
    }

    [Fact]
    public void RunningProcess_keeps_optional_owner_and_defaults_to_null()
    {
        var withoutOwner = new RunningProcess(10, 5, 1, @"C:\Games\game.exe");
        var withOwner = new RunningProcess(10, 5, 1, @"C:\Games\game.exe", null, null, @"TESTPC\Child");

        Assert.Null(withoutOwner.Owner);
        Assert.Equal(@"TESTPC\Child", withOwner.Owner);
    }
}
