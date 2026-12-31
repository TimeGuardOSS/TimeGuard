namespace TimeGuard.Core.Tests;

public class UsageTickPlannerTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 21, 10, 0, 0, TimeSpan.Zero);
    private static readonly UserSessionInfo ChildSession = new(1, @"TESTPC\Child", false, true);
    private static readonly UserSessionInfo SecondChildSession = new(3, @"TESTPC\Child2", false, true);
    private static readonly UserSessionInfo AdminSession = new(2, @"TESTPC\Parent", true, true);
    private const string Game = @"C:\Games\game.exe";
    private const string Other = @"C:\Apps\other.exe";
    private const string Explorer = @"C:\Windows\explorer.exe";
    private const string Blocked = @"C:\Games\blocked.exe";
    private const string OpenCode = @"C:\Tools\OpenCode\opencode.exe";
    private const string Helper = @"C:\Tools\OpenCode\rg.exe";
    private const string Host = @"C:\Windows\System32\conhost.exe";
    private const string Hash = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";

    private static AppRuleMatcher NewMatcher(Action<TimeGuardSettings>? configure = null)
    {
        var settings = TimeGuardSettings.CreateDefault();
        configure?.Invoke(settings);
        return new AppRuleMatcher(settings.AppRules, settings.SystemRoot);
    }

    private static ProcessStatusResolver NewResolver(
        MonitoringSnapshot snapshot,
        Action<TimeGuardSettings>? configure = null)
    {
        var settings = TimeGuardSettings.CreateDefault();
        configure?.Invoke(settings);
        return new ProcessStatusResolver(
            settings.AppRules,
            snapshot.Processes,
            settings.SystemRoot);
    }

    private static RunningProcess Process(
        int pid,
        string? path,
        int sessionId = 1,
        int parentPid = 100,
        DateTimeOffset? startTime = null,
        string? sha256 = null,
        string? owner = null) =>
        new(pid, parentPid, sessionId, path, startTime, sha256, owner);

    private static AgentReport Report(
        string? foregroundPath,
        bool locked = false,
        DateTimeOffset? receivedAt = null,
        int sessionId = 1,
        string? sha256 = null,
        int? processId = null) =>
        new(
            sessionId,
            foregroundPath,
            sha256,
            locked,
            receivedAt ?? Now.AddSeconds(-1),
            processId);

    [Fact]
    public void Fresh_agent_report_normal_app_consumes_foreground_app()
    {
        var snapshot = new MonitoringSnapshot(
            [ChildSession],
            [],
            [Report(Game, sha256: Hash)]);

        var plan = UsageTickPlanner.Plan(snapshot, NewMatcher(), Now);

        Assert.Equal(UsageTickAction.Consume, plan.Action);
        Assert.Equal(UsagePauseReason.None, plan.PauseReason);
        Assert.Equal(Game, plan.AppPath);
        Assert.Equal(Hash, plan.AppSha256);
        Assert.Equal(AppStatus.Normal, plan.AppStatus);
    }

    [Fact]
    public void Fresh_agent_report_unlimited_app_pauses()
    {
        var snapshot = new MonitoringSnapshot(
            [ChildSession],
            [],
            [Report(Explorer)]);

        var plan = UsageTickPlanner.Plan(snapshot, NewMatcher(), Now);

        Assert.Equal(UsageTickAction.Pause, plan.Action);
        Assert.Equal(UsagePauseReason.UnlimitedApp, plan.PauseReason);
        Assert.Equal(Explorer, plan.AppPath);
        Assert.Equal(AppStatus.Unlimited, plan.AppStatus);
    }

    [Fact]
    public void Fresh_agent_report_forbidden_app_requires_enforcement()
    {
        var matcher = NewMatcher(settings =>
            settings.AppRules.Add(AppRule.CreatePath(Blocked, AppStatus.Forbidden)));
        var snapshot = new MonitoringSnapshot(
            [ChildSession],
            [],
            [Report(Blocked)]);

        var plan = UsageTickPlanner.Plan(snapshot, matcher, Now);

        Assert.Equal(UsageTickAction.Enforce, plan.Action);
        Assert.Equal(UsagePauseReason.None, plan.PauseReason);
        Assert.Equal(Blocked, plan.AppPath);
        Assert.Equal(AppStatus.Forbidden, plan.AppStatus);
    }

    [Fact]
    public void Fresh_agent_report_forbidden_by_hash_requires_enforcement()
    {
        var matcher = NewMatcher(settings =>
            settings.AppRules.Add(AppRule.CreateHash(Hash, AppStatus.Forbidden)));
        var snapshot = new MonitoringSnapshot(
            [ChildSession],
            [],
            [Report(@"D:\Copied\renamed.exe", sha256: Hash)]);

        var plan = UsageTickPlanner.Plan(snapshot, matcher, Now);

        Assert.Equal(UsageTickAction.Enforce, plan.Action);
        Assert.Equal(AppStatus.Forbidden, plan.AppStatus);
        Assert.Equal(Hash, plan.AppSha256);
    }

    [Fact]
    public void Fresh_agent_report_locked_screen_pauses_before_foreground()
    {
        var snapshot = new MonitoringSnapshot(
            [ChildSession],
            [],
            [Report(Game, locked: true)]);

        var plan = UsageTickPlanner.Plan(snapshot, NewMatcher(), Now);

        Assert.Equal(UsageTickAction.Pause, plan.Action);
        Assert.Equal(UsagePauseReason.ScreenLocked, plan.PauseReason);
        Assert.Null(plan.AppPath);
        Assert.Null(plan.AppStatus);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Fresh_agent_report_without_foreground_pauses(string? foregroundPath)
    {
        var snapshot = new MonitoringSnapshot(
            [ChildSession],
            [Process(10, Game)],
            [Report(foregroundPath)]);

        var plan = UsageTickPlanner.Plan(snapshot, NewMatcher(), Now);

        Assert.Equal(UsageTickAction.Pause, plan.Action);
        Assert.Equal(UsagePauseReason.NoForegroundApp, plan.PauseReason);
        Assert.Null(plan.AppPath);
    }

    [Fact]
    public void Default_agent_timeout_is_fifteen_seconds()
    {
        Assert.Equal(TimeSpan.FromSeconds(15), UsageTickPlanner.DefaultAgentTimeout);
    }

    [Fact]
    public void Agent_report_exactly_at_default_timeout_is_fresh()
    {
        var snapshot = new MonitoringSnapshot(
            [ChildSession],
            [Process(10, Other, startTime: Now.AddMinutes(-1))],
            [Report(Game, receivedAt: Now - UsageTickPlanner.DefaultAgentTimeout)]);

        var plan = UsageTickPlanner.Plan(snapshot, NewMatcher(), Now);

        Assert.Equal(UsageTickAction.Consume, plan.Action);
        Assert.Equal(Game, plan.AppPath);
    }

    [Fact]
    public void Stale_agent_report_falls_back_to_running_process()
    {
        var stale = Now - UsageTickPlanner.DefaultAgentTimeout - TimeSpan.FromMilliseconds(1);
        var snapshot = new MonitoringSnapshot(
            [ChildSession],
            [Process(10, Other, startTime: Now.AddMinutes(-1))],
            [Report(Game, receivedAt: stale)]);

        var plan = UsageTickPlanner.Plan(snapshot, NewMatcher(), Now);

        Assert.Equal(UsageTickAction.Consume, plan.Action);
        Assert.Equal(Other, plan.AppPath);
    }

    [Fact]
    public void Future_agent_report_is_ignored()
    {
        var snapshot = new MonitoringSnapshot(
            [ChildSession],
            [Process(10, Other)],
            [Report(Game, receivedAt: Now.AddSeconds(1))]);

        var plan = UsageTickPlanner.Plan(snapshot, NewMatcher(), Now);

        Assert.Equal(UsageTickAction.Consume, plan.Action);
        Assert.Equal(Other, plan.AppPath);
    }

    [Fact]
    public void Agent_report_from_unmonitored_session_is_ignored()
    {
        var snapshot = new MonitoringSnapshot(
            [ChildSession, AdminSession],
            [Process(10, Other, sessionId: ChildSession.SessionId)],
            [Report(Game, sessionId: AdminSession.SessionId)]);

        var plan = UsageTickPlanner.Plan(snapshot, NewMatcher(), Now);

        Assert.Equal(UsageTickAction.Consume, plan.Action);
        Assert.Equal(Other, plan.AppPath);
    }

    [Fact]
    public void Newest_fresh_agent_report_is_selected()
    {
        var snapshot = new MonitoringSnapshot(
            [ChildSession, SecondChildSession],
            [],
            [
                Report(Game, sessionId: ChildSession.SessionId, receivedAt: Now.AddSeconds(-5)),
                Report(Other, sessionId: SecondChildSession.SessionId, receivedAt: Now.AddSeconds(-1)),
            ]);

        var plan = UsageTickPlanner.Plan(snapshot, NewMatcher(), Now);

        Assert.Equal(UsageTickAction.Consume, plan.Action);
        Assert.Equal(Other, plan.AppPath);
    }

    [Fact]
    public void No_monitored_session_pauses()
    {
        var sessionZero = new UserSessionInfo(0, @"TESTPC\Child", false, true);
        var nonInteractive = new UserSessionInfo(3, @"TESTPC\Child", false, false);
        var snapshot = new MonitoringSnapshot(
            [AdminSession, sessionZero, nonInteractive],
            [
                Process(10, Game, sessionId: AdminSession.SessionId),
                Process(11, Game, sessionId: 0),
                Process(12, Game, sessionId: 3),
            ],
            [
                Report(Game, sessionId: AdminSession.SessionId),
                Report(Game, sessionId: 0),
            ]);

        var plan = UsageTickPlanner.Plan(snapshot, NewMatcher(), Now);

        Assert.Equal(UsageTickAction.Pause, plan.Action);
        Assert.Equal(UsagePauseReason.NoMonitoredSession, plan.PauseReason);
        Assert.Null(plan.AppPath);
    }

    [Fact]
    public void Fallback_consumes_earliest_started_normal_process()
    {
        var snapshot = new MonitoringSnapshot(
            [ChildSession],
            [
                Process(10, Other, startTime: Now.AddSeconds(-10)),
                Process(20, Game, startTime: Now.AddSeconds(-30)),
            ]);

        var plan = UsageTickPlanner.Plan(snapshot, NewMatcher(), Now);

        Assert.Equal(UsageTickAction.Consume, plan.Action);
        Assert.Equal(Game, plan.AppPath);
        Assert.Equal(AppStatus.Normal, plan.AppStatus);
    }

    [Fact]
    public void Fallback_uses_pid_as_tie_breaker_when_start_time_is_equal()
    {
        var started = Now.AddMinutes(-5);
        var snapshot = new MonitoringSnapshot(
            [ChildSession],
            [
                Process(30, Other, startTime: started),
                Process(15, Game, startTime: started),
                Process(20, Blocked, startTime: null),
            ]);

        var plan = UsageTickPlanner.Plan(snapshot, NewMatcher(), Now);

        Assert.Equal(UsageTickAction.Consume, plan.Action);
        Assert.Equal(Game, plan.AppPath);
    }

    [Fact]
    public void Fallback_ignores_unmonitored_sessions_and_system_processes()
    {
        var snapshot = new MonitoringSnapshot(
            [ChildSession, AdminSession],
            [
                Process(10, Game, sessionId: AdminSession.SessionId),
                Process(11, Game, sessionId: 0),
                Process(4, Game, sessionId: ChildSession.SessionId),
                Process(12, null, sessionId: ChildSession.SessionId),
                Process(13, "   ", sessionId: ChildSession.SessionId),
            ]);

        var plan = UsageTickPlanner.Plan(snapshot, NewMatcher(), Now);

        Assert.Equal(UsageTickAction.Pause, plan.Action);
        Assert.Equal(UsagePauseReason.NoAccountedApp, plan.PauseReason);
    }

    [Fact]
    public void Fallback_ignores_named_and_system_owned_processes()
    {
        var snapshot = new MonitoringSnapshot(
            [ChildSession],
            [
                Process(10, @"C:\Windows\System32\csrss.exe", startTime: Now.AddMinutes(-20), owner: @"NT AUTHORITY\SYSTEM"),
                Process(11, @"C:\Windows\System32\sihost.exe", startTime: Now.AddMinutes(-19), owner: @"TESTPC\Child"),
                Process(12, @"C:\Windows\System32\taskhostw.exe", startTime: Now.AddMinutes(-18), owner: @"TESTPC\Child"),
                Process(13, @"C:\Windows\System32\conhost.exe", startTime: Now.AddMinutes(-17), owner: @"TESTPC\Child"),
                Process(14, @"C:\Windows\System32\svchost.exe", startTime: Now.AddMinutes(-16), owner: @"TESTPC\Child"),
                Process(15, Game, startTime: Now.AddMinutes(-1), owner: @"TESTPC\Child"),
            ]);

        var plan = UsageTickPlanner.Plan(snapshot, NewMatcher(), Now);

        Assert.Equal(UsageTickAction.Consume, plan.Action);
        Assert.Equal(Game, plan.AppPath);
        Assert.Equal(AppStatus.Normal, plan.AppStatus);
    }

    [Fact]
    public void Fallback_ignores_system_process_with_unknown_name_when_owner_is_system()
    {
        var snapshot = new MonitoringSnapshot(
            [ChildSession],
            [
                Process(10, @"C:\Windows\System32\custom-host.exe", startTime: Now.AddMinutes(-20), owner: @"NT AUTHORITY\SYSTEM"),
            ]);

        var plan = UsageTickPlanner.Plan(snapshot, NewMatcher(), Now);

        Assert.Equal(UsageTickAction.Pause, plan.Action);
        Assert.Equal(UsagePauseReason.NoAccountedApp, plan.PauseReason);
    }

    [Fact]
    public void Fallback_pauses_on_unlimited_app_when_only_system_processes_are_also_running()
    {
        var snapshot = new MonitoringSnapshot(
            [ChildSession],
            [
                Process(10, @"C:\Windows\System32\csrss.exe", startTime: Now.AddMinutes(-20), owner: @"NT AUTHORITY\SYSTEM"),
                Process(11, Explorer, startTime: Now.AddMinutes(-10), owner: @"TESTPC\Child"),
            ]);

        var plan = UsageTickPlanner.Plan(snapshot, NewMatcher(), Now);

        Assert.Equal(UsageTickAction.Pause, plan.Action);
        Assert.Equal(UsagePauseReason.UnlimitedApp, plan.PauseReason);
        Assert.Equal(Explorer, plan.AppPath);
    }

    [Fact]
    public void Fallback_prioritizes_forbidden_process_over_normal_process()
    {
        var matcher = NewMatcher(settings =>
            settings.AppRules.Add(AppRule.CreatePath(Blocked, AppStatus.Forbidden)));
        var snapshot = new MonitoringSnapshot(
            [ChildSession],
            [
                Process(10, Game, startTime: Now.AddMinutes(-10)),
                Process(20, Blocked, startTime: Now.AddMinutes(-1)),
            ]);

        var plan = UsageTickPlanner.Plan(snapshot, matcher, Now);

        Assert.Equal(UsageTickAction.Enforce, plan.Action);
        Assert.Equal(Blocked, plan.AppPath);
        Assert.Equal(AppStatus.Forbidden, plan.AppStatus);
    }

    [Fact]
    public void Fallback_recognizes_forbidden_by_hash()
    {
        var matcher = NewMatcher(settings =>
            settings.AppRules.Add(AppRule.CreateHash(Hash, AppStatus.Forbidden)));
        var snapshot = new MonitoringSnapshot(
            [ChildSession],
            [Process(10, @"D:\Copied\renamed.exe", sha256: Hash.ToUpperInvariant())]);

        var plan = UsageTickPlanner.Plan(snapshot, matcher, Now);

        Assert.Equal(UsageTickAction.Enforce, plan.Action);
        Assert.Equal(AppStatus.Forbidden, plan.AppStatus);
        Assert.Equal(Hash.ToUpperInvariant(), plan.AppSha256);
    }

    [Fact]
    public void Fallback_pauses_when_only_unlimited_process_is_running()
    {
        var snapshot = new MonitoringSnapshot(
            [ChildSession],
            [Process(10, Explorer)]);

        var plan = UsageTickPlanner.Plan(snapshot, NewMatcher(), Now);

        Assert.Equal(UsageTickAction.Pause, plan.Action);
        Assert.Equal(UsagePauseReason.UnlimitedApp, plan.PauseReason);
        Assert.Equal(Explorer, plan.AppPath);
        Assert.Equal(AppStatus.Unlimited, plan.AppStatus);
    }

    [Fact]
    public void Fallback_pauses_when_nothing_is_running()
    {
        var snapshot = new MonitoringSnapshot([ChildSession], []);

        var plan = UsageTickPlanner.Plan(snapshot, NewMatcher(), Now);

        Assert.Equal(UsageTickAction.Pause, plan.Action);
        Assert.Equal(UsagePauseReason.NoAccountedApp, plan.PauseReason);
        Assert.Null(plan.AppPath);
    }

    [Fact]
    public void Custom_agent_timeout_is_respected()
    {
        var snapshot = new MonitoringSnapshot(
            [ChildSession],
            [Process(10, Other)],
            [Report(Game, receivedAt: Now.AddSeconds(-5))]);

        var fresh = UsageTickPlanner.Plan(snapshot, NewMatcher(), Now, TimeSpan.FromSeconds(10));
        var stale = UsageTickPlanner.Plan(snapshot, NewMatcher(), Now, TimeSpan.FromSeconds(2));

        Assert.Equal(Game, fresh.AppPath);
        Assert.Equal(Other, stale.AppPath);
    }

    [Fact]
    public void Negative_agent_timeout_is_rejected()
    {
        var snapshot = new MonitoringSnapshot([ChildSession], []);

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            UsageTickPlanner.Plan(snapshot, NewMatcher(), Now, TimeSpan.FromSeconds(-1)));
    }

    [Fact]
    public void Fresh_agent_report_with_pid_of_inherited_helper_pauses_as_unlimited()
    {
        var snapshot = new MonitoringSnapshot(
            [ChildSession],
            [
                Process(10, OpenCode, parentPid: 1, startTime: Now.AddSeconds(-10)),
                Process(11, Helper, parentPid: 10, startTime: Now.AddSeconds(-5)),
            ],
            [Report(Helper, processId: 11)]);
        var resolver = NewResolver(snapshot, settings =>
            settings.AppRules.Add(AppRule.CreatePath(
                OpenCode,
                AppStatus.Unlimited,
                childInheritance: ChildInheritanceMode.AllDescendants)));

        var plan = UsageTickPlanner.Plan(snapshot, resolver, Now);

        Assert.Equal(UsageTickAction.Pause, plan.Action);
        Assert.Equal(UsagePauseReason.UnlimitedApp, plan.PauseReason);
        Assert.Equal(Helper, plan.AppPath);
        Assert.Equal(AppStatus.Unlimited, plan.AppStatus);
    }

    [Fact]
    public void Fresh_agent_report_without_pid_uses_only_explicit_rules()
    {
        var snapshot = new MonitoringSnapshot(
            [ChildSession],
            [
                Process(10, OpenCode, parentPid: 1, startTime: Now.AddSeconds(-10)),
                Process(11, Helper, parentPid: 10, startTime: Now.AddSeconds(-5)),
            ],
            [Report(Helper)]);
        var resolver = NewResolver(snapshot, settings =>
            settings.AppRules.Add(AppRule.CreatePath(
                OpenCode,
                AppStatus.Unlimited,
                childInheritance: ChildInheritanceMode.AllDescendants)));

        var plan = UsageTickPlanner.Plan(snapshot, resolver, Now);

        Assert.Equal(UsageTickAction.Consume, plan.Action);
        Assert.Equal(Helper, plan.AppPath);
        Assert.Equal(AppStatus.Normal, plan.AppStatus);
    }

    [Fact]
    public void Fresh_agent_report_with_pid_mismatched_to_path_or_session_falls_back_to_explicit_rules()
    {
        var processes = new[]
        {
            Process(10, OpenCode, parentPid: 1, startTime: Now.AddSeconds(-10)),
            Process(11, Helper, parentPid: 10, startTime: Now.AddSeconds(-5)),
        };
        var mismatchedPath = new MonitoringSnapshot(
            [ChildSession],
            processes,
            [Report(Game, processId: 11)]);
        var mismatchedSession = new MonitoringSnapshot(
            [ChildSession, SecondChildSession],
            processes,
            [Report(Helper, sessionId: SecondChildSession.SessionId, processId: 11)]);
        void Configure(TimeGuardSettings settings) =>
            settings.AppRules.Add(AppRule.CreatePath(
                OpenCode,
                AppStatus.Unlimited,
                childInheritance: ChildInheritanceMode.AllDescendants));

        var pathPlan = UsageTickPlanner.Plan(
            mismatchedPath,
            NewResolver(mismatchedPath, Configure),
            Now);
        var sessionPlan = UsageTickPlanner.Plan(
            mismatchedSession,
            NewResolver(mismatchedSession, Configure),
            Now);

        Assert.Equal(UsageTickAction.Consume, pathPlan.Action);
        Assert.Equal(Game, pathPlan.AppPath);
        Assert.Equal(AppStatus.Normal, pathPlan.AppStatus);
        Assert.Equal(UsageTickAction.Consume, sessionPlan.Action);
        Assert.Equal(Helper, sessionPlan.AppPath);
        Assert.Equal(AppStatus.Normal, sessionPlan.AppStatus);
    }

    [Fact]
    public void Fallback_treats_inherited_helper_as_unlimited()
    {
        var snapshot = new MonitoringSnapshot(
            [ChildSession],
            [
                // Системный процесс не выбирается учитываемым кандидатом, но остаётся
                // в снимке как источник наследования для потомка.
                Process(10, Host, parentPid: 1, startTime: Now.AddSeconds(-10)),
                Process(11, Helper, parentPid: 10, startTime: Now.AddSeconds(-5)),
            ]);
        var resolver = NewResolver(snapshot, settings =>
            settings.AppRules.Add(AppRule.CreatePath(
                Host,
                AppStatus.Unlimited,
                childInheritance: ChildInheritanceMode.AllDescendants)));

        var plan = UsageTickPlanner.Plan(snapshot, resolver, Now);

        Assert.Equal(UsageTickAction.Pause, plan.Action);
        Assert.Equal(UsagePauseReason.UnlimitedApp, plan.PauseReason);
        Assert.Equal(Helper, plan.AppPath);
        Assert.Equal(AppStatus.Unlimited, plan.AppStatus);
    }

    [Fact]
    public void Arguments_are_validated()
    {
        var snapshot = new MonitoringSnapshot([ChildSession], []);
        var matcher = NewMatcher();

        Assert.Throws<ArgumentNullException>(() => UsageTickPlanner.Plan(null!, matcher, Now));
        Assert.Throws<ArgumentNullException>(() =>
            UsageTickPlanner.Plan(snapshot, (AppRuleMatcher)null!, Now));
        Assert.Throws<ArgumentNullException>(() =>
            UsageTickPlanner.Plan(snapshot, (ProcessStatusResolver)null!, Now));
        Assert.Throws<ArgumentNullException>(() => new MonitoringSnapshot(null!, []));
        Assert.Throws<ArgumentNullException>(() => new MonitoringSnapshot([], null!));
    }
}
