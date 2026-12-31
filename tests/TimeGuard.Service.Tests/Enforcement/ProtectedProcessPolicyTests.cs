using TimeGuard.Core;
using TimeGuard.Service.Enforcement;

namespace TimeGuard.Service.Tests.Enforcement;

public sealed class ProtectedProcessPolicyTests
{
    private static readonly UserSessionInfo Child = new(1, @"TESTPC\Child", false, true, "S-1-5-21-1");
    private static readonly UserSessionInfo Admin = new(2, @"TESTPC\Admin", true, true, "S-1-5-21-2");
    private static readonly IReadOnlySet<int> Monitored = new HashSet<int> { 1 };

    private static RunningProcess Process(
        int pid = 100,
        int sessionId = 1,
        string? path = @"C:\Games\game.exe",
        string? owner = @"TESTPC\Child",
        int parentPid = 1,
        DateTimeOffset? startTime = null) =>
        new(pid, parentPid, sessionId, path, startTime, null, owner);

    private static AppRuleMatcher DefaultMatcher() =>
        new(DefaultAppRules.Create());

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(4)]
    public void System_pids_0_to_4_are_protected(int pid)
    {
        var policy = new ProtectedProcessPolicy(9999);

        Assert.True(policy.IsProtected(Process(pid), Monitored, DefaultMatcher()));
    }

    [Fact]
    public void Service_process_pid_is_protected()
    {
        var policy = new ProtectedProcessPolicy(4242);

        Assert.True(policy.IsProtected(Process(4242), Monitored, DefaultMatcher()));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    [InlineData(-1)]
    public void Session_zero_and_foreign_sessions_are_protected(int sessionId)
    {
        var policy = new ProtectedProcessPolicy(9999);

        Assert.True(policy.IsProtected(Process(sessionId: sessionId), Monitored, DefaultMatcher()));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Processes_without_path_are_protected(string? path)
    {
        var policy = new ProtectedProcessPolicy(9999);

        Assert.True(policy.IsProtected(Process(path: path), Monitored, DefaultMatcher()));
    }

    [Theory]
    [InlineData(@"C:\Windows\System32\svchost.exe")]
    [InlineData(@"C:\Windows\System32\csrss.exe")]
    [InlineData(@"C:\Windows\System32\winlogon.exe")]
    [InlineData(@"C:\Windows\System32\lsass.exe")]
    [InlineData(@"C:\TimeGuardTest\app\TimeGuardSvc.exe")]
    [InlineData(@"C:/Windows/System32/svchost.exe")]
    [InlineData(@"C:\Windows\System32\sihost.exe")]
    [InlineData(@"C:\Windows\System32\taskhostw.exe")]
    [InlineData(@"C:\Windows\System32\TextInputHost.exe")]
    [InlineData(@"C:\Windows\System32\conhost.exe")]
    [InlineData(@"C:\Windows\System32\DllHost.exe")]
    public void Critical_system_process_names_are_protected(string path)
    {
        var policy = new ProtectedProcessPolicy(9999);

        Assert.True(policy.IsProtected(Process(path: path), Monitored, DefaultMatcher()));
    }

    [Theory]
    [InlineData(@"NT AUTHORITY\SYSTEM")]
    [InlineData("SYSTEM")]
    [InlineData("LocalSystem")]
    [InlineData(@"TESTPC\LocalSystem")]
    public void System_owned_processes_are_protected(string owner)
    {
        var policy = new ProtectedProcessPolicy(9999);

        Assert.True(policy.IsProtected(Process(owner: owner), Monitored, DefaultMatcher()));
    }

    [Fact]
    public void Unlimited_applications_from_current_rules_are_protected()
    {
        var policy = new ProtectedProcessPolicy(9999);
        var settings = TimeGuardSettings.CreateDefault();
        settings.AppRules.Add(AppRule.CreatePath(@"C:\Games\allowed.exe", AppStatus.Unlimited));
        var matcher = new AppRuleMatcher(settings.AppRules, settings.SystemRoot);

        Assert.True(policy.IsProtected(
            Process(path: @"C:\Games\allowed.exe"),
            Monitored,
            matcher));
        Assert.True(policy.IsProtected(
            Process(path: @"C:\Windows\explorer.exe"),
            Monitored,
            DefaultMatcher()));
    }

    [Fact]
    public void Normal_and_forbidden_child_processes_are_not_protected()
    {
        var policy = new ProtectedProcessPolicy(9999);
        var settings = TimeGuardSettings.CreateDefault();
        settings.AppRules.Add(AppRule.CreatePath(@"C:\Games\bad.exe", AppStatus.Forbidden));
        var matcher = new AppRuleMatcher(settings.AppRules, settings.SystemRoot);

        Assert.False(policy.IsProtected(Process(100), Monitored, matcher));
        Assert.False(policy.IsProtected(
            Process(101, path: @"C:\Games\bad.exe"),
            Monitored,
            matcher));
        Assert.False(policy.IsProtected(Process(102, owner: null), Monitored, matcher));
    }

    [Fact]
    public void Configured_protected_executable_paths_are_protected_regardless_of_rules()
    {
        const string agent = @"C:\Program Files\TimeGuard\TimeGuard.App.exe";
        var policy = new ProtectedProcessPolicy(9999, [agent]);
        var settings = TimeGuardSettings.CreateDefault();
        settings.AppRules.Add(AppRule.CreatePath(agent, AppStatus.Forbidden));
        var matcher = new AppRuleMatcher(settings.AppRules, settings.SystemRoot);

        Assert.True(policy.IsProtected(
            Process(path: @"c:/program files/timeguard/./TimeGuard.App.exe"),
            Monitored,
            matcher));
        Assert.False(policy.IsProtected(
            Process(path: @"C:\Other\TimeGuard.App.exe"),
            Monitored,
            matcher));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("relative.exe")]
    public void Invalid_protected_executable_path_is_rejected(string path)
    {
        Assert.Throws<ArgumentException>(() =>
            new ProtectedProcessPolicy(9999, [path]));
    }

    [Fact]
    public void Snapshot_overload_uses_monitored_sessions_from_snapshot()
    {
        var policy = new ProtectedProcessPolicy(9999);
        var snapshot = new MonitoringSnapshot([Child, Admin], []);

        Assert.False(policy.IsProtected(Process(100, sessionId: 1), snapshot, DefaultMatcher()));
        Assert.True(policy.IsProtected(Process(100, sessionId: 2), snapshot, DefaultMatcher()));
    }

    [Fact]
    public void Inherited_unlimited_helper_is_protected_by_snapshot_effective_status()
    {
        const string openCode = @"C:\Tools\OpenCode\opencode.exe";
        const string helper = @"C:\Tools\OpenCode\rg.exe";
        var start = new DateTimeOffset(2026, 12, 30, 10, 0, 0, TimeSpan.Zero);
        var settings = TimeGuardSettings.CreateDefault();
        settings.AppRules.Add(AppRule.CreatePath(
            openCode,
            AppStatus.Unlimited,
            childInheritance: ChildInheritanceMode.AllDescendants));
        var matcher = new AppRuleMatcher(settings.AppRules, settings.SystemRoot);
        var parent = Process(100, path: openCode, startTime: start);
        var child = Process(
            101,
            path: helper,
            parentPid: 100,
            startTime: start.AddSeconds(1));
        var snapshot = new MonitoringSnapshot([Child, Admin], [parent, child]);
        var policy = new ProtectedProcessPolicy(9999);

        Assert.True(policy.IsProtected(child, snapshot, matcher));
        Assert.True(policy.IsProtected(child, snapshot, matcher.CreateResolver(snapshot.Processes)));
        Assert.True(policy.IsProtected(parent, Monitored, matcher));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Invalid_service_pid_is_rejected(int pid)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new ProtectedProcessPolicy(pid));
    }
}
