using TimeGuard.Core;
using TimeGuard.Service.Enforcement;

namespace TimeGuard.Service.Tests.Enforcement;

public sealed class ProcessIdentityGuardTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 25, 10, 0, 0, TimeSpan.Zero);

    private static RunningProcess Expected(
        int pid = 100,
        int sessionId = 1,
        DateTimeOffset? startTime = null,
        string? path = @"C:\Games\game.exe") =>
        new(pid, 1, sessionId, path, startTime, null, @"TESTPC\Child");

    [Fact]
    public void Matching_session_and_start_time_is_accepted()
    {
        var expected = Expected(startTime: Start);

        Assert.True(ProcessIdentityGuard.Matches(expected, 1, Start, @"C:\Games\game.exe"));
        Assert.True(ProcessIdentityGuard.Matches(expected, 1, Start.AddMilliseconds(500), @"C:\Other\path.exe"));
    }

    [Fact]
    public void Different_start_time_or_missing_start_time_is_rejected_as_pid_reuse()
    {
        var expected = Expected(startTime: Start);

        Assert.False(ProcessIdentityGuard.Matches(expected, 1, Start.AddSeconds(2), @"C:\Games\game.exe"));
        Assert.False(ProcessIdentityGuard.Matches(expected, 1, Start.AddSeconds(-2), @"C:\Games\game.exe"));
        Assert.False(ProcessIdentityGuard.Matches(expected, 1, null, @"C:\Games\game.exe"));
    }

    [Fact]
    public void Session_mismatch_and_invalid_pid_are_rejected()
    {
        var expected = Expected(startTime: Start);

        Assert.False(ProcessIdentityGuard.Matches(expected, 2, Start, @"C:\Games\game.exe"));
        Assert.False(ProcessIdentityGuard.Matches(Expected(pid: 0, startTime: Start), 1, Start, @"C:\Games\game.exe"));
    }

    [Fact]
    public void Without_start_time_matching_path_is_used_as_fallback()
    {
        var expected = Expected(startTime: null, path: @"C:\Games\game.exe");

        Assert.True(ProcessIdentityGuard.Matches(expected, 1, null, @"c:\games\GAME.EXE"));
        Assert.False(ProcessIdentityGuard.Matches(expected, 1, null, @"C:\Games\other.exe"));
        Assert.False(ProcessIdentityGuard.Matches(expected, 1, null, null));
        Assert.False(ProcessIdentityGuard.Matches(Expected(startTime: null, path: null), 1, null, null));
    }
}
