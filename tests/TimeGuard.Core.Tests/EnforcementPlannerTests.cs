namespace TimeGuard.Core.Tests;

public class EnforcementPlannerTests
{
    private static readonly UserSessionInfo ChildSession = new(1, @"TESTPC\Child", false, true);
    private static readonly UserSessionInfo AdminSession = new(2, @"TESTPC\Parent", true, true);
    private static readonly DateTimeOffset Start = new(2026, 12, 30, 10, 0, 0, TimeSpan.Zero);
    private const string Game = @"C:\Games\game.exe";
    private const string Other = @"C:\Apps\other.exe";
    private const string Explorer = @"C:\Windows\explorer.exe";
    private const string Blocked = @"C:\Games\blocked.exe";
    private const string OpenCode = @"C:\Tools\OpenCode\opencode.exe";
    private const string Helper = @"C:\Tools\OpenCode\rg.exe";
    private const string Host = @"C:\Windows\System32\conhost.exe";
    private const string Hash = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";

    private static AppRuleMatcher NewMatcher(Action<TimeGuardSettings>? configure = null)
    {
        var settings = TimeGuardSettings.CreateDefault();
        configure?.Invoke(settings);
        return new AppRuleMatcher(settings.AppRules, settings.SystemRoot);
    }

    private static AppRuleMatcher MatcherWithForbidden(Action<TimeGuardSettings>? configure = null) =>
        NewMatcher(settings =>
        {
            settings.AppRules.Add(AppRule.CreatePath(Blocked, AppStatus.Forbidden));
            configure?.Invoke(settings);
        });

    private static RunningProcess Process(
        int pid,
        string? path,
        int sessionId = 1,
        int parentPid = 100,
        string? sha256 = null,
        DateTimeOffset? startTime = null) =>
        new(pid, parentPid, sessionId, path, startTime, sha256);

    private static MonitoringSnapshot Snapshot(params RunningProcess[] processes) =>
        new([ChildSession], processes);

    [Fact]
    public void Forbidden_process_is_targeted_even_when_limit_is_not_exhausted()
    {
        var plan = EnforcementPlanner.CreatePlan(
            Snapshot(Process(10, Blocked)),
            MatcherWithForbidden(),
            isExhausted: false);

        var target = Assert.Single(plan.Targets);
        Assert.Equal(10, target.Process.ProcessId);
        Assert.Equal(AppStatus.Forbidden, target.Status);
        Assert.Equal(EnforcementReason.ForbiddenApp, target.Reason);
        Assert.False(plan.IsEmpty);
    }

    [Fact]
    public void Normal_process_is_targeted_only_when_limit_is_exhausted()
    {
        var matcher = NewMatcher();
        var snapshot = Snapshot(Process(10, Game));

        var notExhausted = EnforcementPlanner.CreatePlan(snapshot, matcher, isExhausted: false);
        var exhausted = EnforcementPlanner.CreatePlan(snapshot, matcher, isExhausted: true);

        Assert.True(notExhausted.IsEmpty);
        var target = Assert.Single(exhausted.Targets);
        Assert.Equal(10, target.Process.ProcessId);
        Assert.Equal(AppStatus.Normal, target.Status);
        Assert.Equal(EnforcementReason.LimitExhausted, target.Reason);
    }

    [Fact]
    public void Unlimited_process_is_never_targeted()
    {
        var plan = EnforcementPlanner.CreatePlan(
            Snapshot(Process(10, Explorer)),
            NewMatcher(),
            isExhausted: true);

        Assert.True(plan.IsEmpty);
        Assert.Empty(plan.Targets);
    }

    [Fact]
    public void Forbidden_rule_overrides_unlimited_process()
    {
        var matcher = NewMatcher(settings =>
            settings.AppRules.Add(AppRule.CreatePath(Explorer, AppStatus.Forbidden)));

        var plan = EnforcementPlanner.CreatePlan(
            Snapshot(Process(10, Explorer)),
            matcher,
            isExhausted: false);

        var target = Assert.Single(plan.Targets);
        Assert.Equal(EnforcementReason.ForbiddenApp, target.Reason);
        Assert.Equal(AppStatus.Forbidden, target.Status);
    }

    [Fact]
    public void Processes_in_unmonitored_sessions_are_ignored()
    {
        var snapshot = new MonitoringSnapshot(
            [ChildSession, AdminSession],
            [
                Process(10, Blocked, sessionId: AdminSession.SessionId),
                Process(11, Blocked, sessionId: 0),
                Process(12, Game, sessionId: AdminSession.SessionId),
            ]);

        var plan = EnforcementPlanner.CreatePlan(snapshot, MatcherWithForbidden(), isExhausted: true);

        Assert.True(plan.IsEmpty);
    }

    [Fact]
    public void Processes_without_path_and_system_pids_are_ignored()
    {
        var snapshot = Snapshot(
            Process(10, null),
            Process(11, ""),
            Process(12, "   "),
            Process(4, Blocked),
            Process(0, Game));

        var plan = EnforcementPlanner.CreatePlan(snapshot, MatcherWithForbidden(), isExhausted: true);

        Assert.True(plan.IsEmpty);
    }

    [Fact]
    public void Forbidden_by_hash_is_targeted()
    {
        var matcher = NewMatcher(settings =>
            settings.AppRules.Add(AppRule.CreateHash(Hash, AppStatus.Forbidden)));

        var plan = EnforcementPlanner.CreatePlan(
            Snapshot(Process(10, @"D:\Copied\renamed.exe", sha256: Hash.ToUpperInvariant())),
            matcher,
            isExhausted: false);

        var target = Assert.Single(plan.Targets);
        Assert.Equal(AppStatus.Forbidden, target.Status);
        Assert.Equal(EnforcementReason.ForbiddenApp, target.Reason);
    }

    [Fact]
    public void Duplicate_pids_are_reported_once()
    {
        var snapshot = Snapshot(
            Process(10, Blocked),
            Process(10, Blocked));

        var plan = EnforcementPlanner.CreatePlan(snapshot, MatcherWithForbidden(), isExhausted: false);

        Assert.Single(plan.Targets);
    }

    [Fact]
    public void Targets_are_ordered_by_reason_then_pid()
    {
        var snapshot = Snapshot(
            Process(30, Other),
            Process(10, Blocked),
            Process(20, Game),
            Process(25, Blocked));

        var plan = EnforcementPlanner.CreatePlan(snapshot, MatcherWithForbidden(), isExhausted: true);

        Assert.Equal([10, 25, 20, 30], plan.Targets.Select(target => target.Process.ProcessId).ToArray());
        Assert.Equal(
            [
                EnforcementReason.ForbiddenApp,
                EnforcementReason.ForbiddenApp,
                EnforcementReason.LimitExhausted,
                EnforcementReason.LimitExhausted,
            ],
            plan.Targets.Select(target => target.Reason).ToArray());
    }

    [Fact]
    public void No_monitored_sessions_or_empty_snapshot_produces_empty_plan()
    {
        var adminOnly = new MonitoringSnapshot(
            [AdminSession],
            [Process(10, Blocked, sessionId: AdminSession.SessionId)]);
        var empty = new MonitoringSnapshot([ChildSession], []);

        Assert.True(EnforcementPlanner.CreatePlan(adminOnly, MatcherWithForbidden(), isExhausted: true).IsEmpty);
        Assert.True(EnforcementPlanner.CreatePlan(empty, MatcherWithForbidden(), isExhausted: true).IsEmpty);
    }

    [Fact]
    public void Inherited_unlimited_helper_is_not_targeted_even_when_limit_is_exhausted()
    {
        var snapshot = Snapshot(
            Process(10, Host, parentPid: 1, startTime: Start),
            Process(11, Helper, parentPid: 10, startTime: Start.AddSeconds(1)),
            Process(12, Game, parentPid: 1, startTime: Start));
        var matcher = NewMatcher(settings =>
            settings.AppRules.Add(AppRule.CreatePath(
                Host,
                AppStatus.Unlimited,
                childInheritance: ChildInheritanceMode.AllDescendants)));

        var plan = EnforcementPlanner.CreatePlan(snapshot, matcher, isExhausted: true);

        var target = Assert.Single(plan.Targets);
        Assert.Equal(12, target.Process.ProcessId);
        Assert.Equal(EnforcementReason.LimitExhausted, target.Reason);
    }

    [Fact]
    public void Explicitly_forbidden_helper_of_unlimited_parent_is_still_targeted()
    {
        var snapshot = Snapshot(
            Process(10, OpenCode, parentPid: 1, startTime: Start),
            Process(11, Helper, parentPid: 10, startTime: Start.AddSeconds(1)));
        var matcher = NewMatcher(settings =>
        {
            settings.AppRules.Add(AppRule.CreatePath(
                OpenCode,
                AppStatus.Unlimited,
                childInheritance: ChildInheritanceMode.AllDescendants));
            settings.AppRules.Add(AppRule.CreatePath(Helper, AppStatus.Forbidden));
        });

        var plan = EnforcementPlanner.CreatePlan(snapshot, matcher, isExhausted: false);

        var target = Assert.Single(plan.Targets);
        Assert.Equal(11, target.Process.ProcessId);
        Assert.Equal(EnforcementReason.ForbiddenApp, target.Reason);
        Assert.Equal(AppStatus.Forbidden, target.Status);
    }

    [Fact]
    public void Arguments_are_validated()
    {
        var snapshot = Snapshot();
        var matcher = NewMatcher();

        Assert.Throws<ArgumentNullException>(() =>
            EnforcementPlanner.CreatePlan(null!, matcher, isExhausted: true));
        Assert.Throws<ArgumentNullException>(() =>
            EnforcementPlanner.CreatePlan(snapshot, (AppRuleMatcher)null!, isExhausted: true));
        Assert.Throws<ArgumentNullException>(() =>
            EnforcementPlanner.CreatePlan(snapshot, (ProcessStatusResolver)null!, isExhausted: true));
        Assert.Throws<ArgumentNullException>(() => new EnforcementPlan(null!));
    }
}
