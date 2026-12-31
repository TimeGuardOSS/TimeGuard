namespace TimeGuard.Core.Tests;

public class ProcessTreePlannerTests
{
    private const string Game = @"C:\Games\game.exe";
    private const string ChildApp = @"C:\Games\child.exe";
    private const string GrandchildApp = @"C:\Games\grandchild.exe";
    private const string OtherApp = @"C:\Apps\other.exe";
    private const string Explorer = @"C:\Windows\explorer.exe";

    private static AppRuleMatcher NewMatcher() =>
        new(TimeGuardSettings.CreateDefault().AppRules);

    private static RunningProcess Process(
        int pid,
        int parentPid,
        string? path = null,
        int sessionId = 1) =>
        new(pid, parentPid, sessionId, path ?? Game);

    private static EnforcementPlan EnforcementPlan(params RunningProcess[] roots) =>
        new(roots.Select(root => new EnforcementTarget(root, AppStatus.Normal, EnforcementReason.LimitExhausted)).ToList());

    [Fact]
    public void Empty_enforcement_plan_returns_empty_closure()
    {
        var allProcesses = new[] { Process(10, 1) };

        var plan = ProcessTreePlanner.CreatePlan(allProcesses, new EnforcementPlan([]), NewMatcher());

        Assert.True(plan.IsEmpty);
        Assert.Empty(plan.Processes);
        Assert.Empty(plan.ProcessIds);
    }

    [Fact]
    public void Root_without_children_closes_only_root()
    {
        var root = Process(10, 1);

        var plan = ProcessTreePlanner.CreatePlan([root], EnforcementPlan(root), NewMatcher());

        Assert.False(plan.IsEmpty);
        Assert.Equal([10], plan.ProcessIds.ToArray());
        Assert.Same(root, Assert.Single(plan.Processes));
    }

    [Fact]
    public void Closure_includes_children_and_grandchildren_in_breadth_first_order()
    {
        var root = Process(10, 1);
        var firstChild = Process(11, 10, ChildApp);
        var secondChild = Process(12, 10, OtherApp);
        var grandchild = Process(21, 11, GrandchildApp);
        var processes = new[] { root, firstChild, secondChild, grandchild };

        var plan = ProcessTreePlanner.CreatePlan(processes, EnforcementPlan(root), NewMatcher());

        Assert.Equal([10, 11, 12, 21], plan.ProcessIds.ToArray());
    }

    [Fact]
    public void Descendants_in_other_session_are_excluded_with_their_subtree()
    {
        var root = Process(10, 1);
        var foreignChild = Process(11, 10, ChildApp, sessionId: 2);
        var foreignGrandchild = Process(21, 11, GrandchildApp, sessionId: 2);
        var ownChild = Process(12, 10, OtherApp);
        var processes = new[] { root, foreignChild, foreignGrandchild, ownChild };

        var plan = ProcessTreePlanner.CreatePlan(processes, EnforcementPlan(root), NewMatcher());

        Assert.Equal([10, 12], plan.ProcessIds.ToArray());
    }

    [Fact]
    public void Unlimited_descendant_and_its_subtree_are_excluded()
    {
        var root = Process(10, 1);
        var unlimitedChild = Process(11, 10, Explorer);
        var grandchild = Process(21, 11, ChildApp);
        var normalChild = Process(12, 10, OtherApp);
        var processes = new[] { root, unlimitedChild, grandchild, normalChild };

        var plan = ProcessTreePlanner.CreatePlan(processes, EnforcementPlan(root), NewMatcher());

        Assert.Equal([10, 12], plan.ProcessIds.ToArray());
    }

    [Fact]
    public void Cycles_in_parent_graph_are_safe()
    {
        var root = Process(10, 11);
        var child = Process(11, 10, ChildApp);

        var plan = ProcessTreePlanner.CreatePlan([root, child], EnforcementPlan(root), NewMatcher());

        Assert.Equal([10, 11], plan.ProcessIds.ToArray());
    }

    [Fact]
    public void Duplicate_roots_and_shared_descendants_are_deduplicated()
    {
        var root = Process(10, 1);
        var child = Process(11, 10, ChildApp);
        var duplicatePlan = new EnforcementPlan(
        [
            new EnforcementTarget(root, AppStatus.Normal, EnforcementReason.LimitExhausted),
            new EnforcementTarget(root, AppStatus.Normal, EnforcementReason.LimitExhausted),
        ]);

        var plan = ProcessTreePlanner.CreatePlan([root, child], duplicatePlan, NewMatcher());

        Assert.Equal([10, 11], plan.ProcessIds.ToArray());
    }

    [Fact]
    public void Unlimited_root_is_ignored_defensively()
    {
        var explorer = Process(10, 1, Explorer);

        var plan = ProcessTreePlanner.CreatePlan([explorer], EnforcementPlan(explorer), NewMatcher());

        Assert.True(plan.IsEmpty);
    }

    [Fact]
    public void Descendant_without_path_is_skipped_with_its_subtree()
    {
        var root = Process(10, 1);
        var unknownChild = Process(11, 10, Game) with { ExecutablePath = null };
        var grandchild = Process(21, 11, ChildApp);
        var normalChild = Process(12, 10, OtherApp);
        var processes = new[] { root, unknownChild, grandchild, normalChild };

        var plan = ProcessTreePlanner.CreatePlan(processes, EnforcementPlan(root), NewMatcher());

        Assert.Equal([10, 12], plan.ProcessIds.ToArray());
    }

    [Fact]
    public void Root_can_be_taken_from_enforcement_plan_when_missing_in_snapshot()
    {
        var root = Process(10, 1, ChildApp);

        var plan = ProcessTreePlanner.CreatePlan([], EnforcementPlan(root), NewMatcher());

        Assert.Equal([10], plan.ProcessIds.ToArray());
    }

    [Fact]
    public void Arguments_are_validated()
    {
        var matcher = NewMatcher();
        var enforcementPlan = new EnforcementPlan([]);

        Assert.Throws<ArgumentNullException>(() =>
            ProcessTreePlanner.CreatePlan(null!, enforcementPlan, matcher));
        Assert.Throws<ArgumentNullException>(() =>
            ProcessTreePlanner.CreatePlan([], null!, matcher));
        Assert.Throws<ArgumentNullException>(() =>
            ProcessTreePlanner.CreatePlan([], enforcementPlan, (AppRuleMatcher)null!));
        Assert.Throws<ArgumentNullException>(() =>
            ProcessTreePlanner.CreatePlan([], enforcementPlan, (ProcessStatusResolver)null!));
        Assert.Throws<ArgumentNullException>(() => new ProcessClosurePlan(null!));
    }
}
