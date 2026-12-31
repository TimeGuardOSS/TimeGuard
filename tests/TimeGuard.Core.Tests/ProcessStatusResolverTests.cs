namespace TimeGuard.Core.Tests;

public class ProcessStatusResolverTests
{
    private const string OpenCode = @"C:\Tools\OpenCode\opencode.exe";
    private const string SameFolderHelper = @"C:\Tools\OpenCode\rg.exe";
    private const string NestedHelper = @"C:\Tools\OpenCode\bin\helper.exe";
    private const string SimilarFolderApp = @"C:\Tools\OpenCode2\rg.exe";
    private const string OtherFolderApp = @"C:\Tools\Other\game.exe";
    private const string Cmd = @"C:\Windows\System32\cmd.exe";
    private const string Explorer = @"C:\Windows\explorer.exe";
    private const string ProtectedAgent = @"C:\Program Files\TimeGuard\TimeGuard.App.exe";
    private const string HashA = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";

    private static readonly DateTimeOffset Start = new(2026, 12, 30, 10, 0, 0, TimeSpan.Zero);

    private static RunningProcess Process(
        int pid,
        int parentPid,
        string? path,
        DateTimeOffset? start = null,
        int sessionId = 1,
        string? sha256 = null) =>
        new(pid, parentPid, sessionId, path, start ?? Start, sha256);

    private static ProcessStatusResolver Resolver(
        IEnumerable<AppRule> rules,
        params RunningProcess[] processes) =>
        new(rules, processes);

    [Fact]
    public void None_mode_does_not_inherit()
    {
        var parent = Process(10, 1, OpenCode);
        var child = Process(11, 10, SameFolderHelper, Start.AddSeconds(1));
        var resolver = Resolver(
            [AppRule.CreatePath(OpenCode, AppStatus.Unlimited, childInheritance: ChildInheritanceMode.None)],
            parent,
            child);

        var parentStatus = resolver.Resolve(parent);
        var childStatus = resolver.Resolve(child);

        Assert.Equal(AppStatus.Unlimited, parentStatus.Status);
        Assert.False(parentStatus.IsInherited);
        Assert.Equal(AppStatus.Normal, childStatus.Status);
        Assert.Null(childStatus.InheritedFromPath);
    }

    [Fact]
    public void All_descendants_inherits_direct_child_and_deep_grandchild()
    {
        var parent = Process(10, 1, OpenCode);
        var child = Process(11, 10, Cmd, Start.AddSeconds(1));
        var grandchild = Process(12, 11, OtherFolderApp, Start.AddSeconds(2));
        var resolver = Resolver(
            [AppRule.CreatePath(OpenCode, AppStatus.Unlimited, childInheritance: ChildInheritanceMode.AllDescendants)],
            parent,
            child,
            grandchild);

        var childStatus = resolver.Resolve(child);
        var grandchildStatus = resolver.Resolve(grandchild);

        Assert.Equal(AppStatus.Unlimited, childStatus.Status);
        Assert.True(childStatus.IsInherited);
        Assert.Equal(@"C:\TOOLS\OPENCODE\OPENCODE.EXE", childStatus.InheritedFromPath);
        Assert.Equal(AppStatus.Unlimited, grandchildStatus.Status);
        Assert.Equal(@"C:\TOOLS\OPENCODE\OPENCODE.EXE", grandchildStatus.InheritedFromPath);
    }

    [Fact]
    public void Same_folder_inherits_children_and_nested_subfolders_only()
    {
        var parent = Process(10, 1, OpenCode);
        var sameFolder = Process(11, 10, SameFolderHelper, Start.AddSeconds(1));
        var nested = Process(12, 11, NestedHelper, Start.AddSeconds(2));
        var similarFolder = Process(13, 10, SimilarFolderApp, Start.AddSeconds(1));
        var otherFolder = Process(14, 10, OtherFolderApp, Start.AddSeconds(1));
        var resolver = Resolver(
            [AppRule.CreatePath(OpenCode, AppStatus.Unlimited, childInheritance: ChildInheritanceMode.SameFolder)],
            parent,
            sameFolder,
            nested,
            similarFolder,
            otherFolder);

        Assert.Equal(AppStatus.Unlimited, resolver.Resolve(sameFolder).Status);
        Assert.Equal(AppStatus.Unlimited, resolver.Resolve(nested).Status);
        Assert.Equal(AppStatus.Normal, resolver.Resolve(similarFolder).Status);
        Assert.Equal(AppStatus.Normal, resolver.Resolve(otherFolder).Status);
    }

    [Fact]
    public void Same_folder_chain_breaks_at_intermediate_outside_folder()
    {
        var parent = Process(10, 1, OpenCode);
        var cmd = Process(11, 10, Cmd, Start.AddSeconds(1));
        var helper = Process(12, 11, SameFolderHelper, Start.AddSeconds(2));
        var resolver = Resolver(
            [AppRule.CreatePath(OpenCode, AppStatus.Unlimited, childInheritance: ChildInheritanceMode.SameFolder)],
            parent,
            cmd,
            helper);

        Assert.Equal(AppStatus.Normal, resolver.Resolve(cmd).Status);
        Assert.Equal(AppStatus.Normal, resolver.Resolve(helper).Status);
    }

    [Fact]
    public void All_descendants_requires_existing_parent_in_snapshot()
    {
        var orphan = Process(11, 10, SameFolderHelper, Start.AddSeconds(1));
        var resolver = Resolver(
            [AppRule.CreatePath(OpenCode, AppStatus.Unlimited, childInheritance: ChildInheritanceMode.AllDescendants)],
            orphan);

        var status = resolver.Resolve(orphan);

        Assert.Equal(AppStatus.Normal, status.Status);
        Assert.False(status.IsInherited);
    }

    [Fact]
    public void Missing_start_time_breaks_inheritance_for_child_and_parent()
    {
        var parent = Process(10, 1, OpenCode);
        var child = new RunningProcess(11, 10, 1, SameFolderHelper, StartTime: null);
        var parentWithoutStart = new RunningProcess(20, 1, 1, OpenCode, StartTime: null);
        var childWithParentWithoutStart = Process(21, 20, SameFolderHelper, Start.AddSeconds(1));
        var rules = new[]
        {
            AppRule.CreatePath(OpenCode, AppStatus.Unlimited, childInheritance: ChildInheritanceMode.AllDescendants),
        };

        var resolver = Resolver(rules, parent, child);
        var resolverWithoutParentStart = Resolver(rules, parentWithoutStart, childWithParentWithoutStart);

        Assert.Equal(AppStatus.Normal, resolver.Resolve(child).Status);
        Assert.Equal(AppStatus.Normal, resolverWithoutParentStart.Resolve(childWithParentWithoutStart).Status);
    }

    [Fact]
    public void Parent_started_after_child_is_treated_as_reused_pid()
    {
        var unrelatedParentWithReusedPid = Process(10, 1, OpenCode, Start.AddMinutes(5));
        var child = Process(11, 10, SameFolderHelper, Start.AddSeconds(1));
        var resolver = Resolver(
            [AppRule.CreatePath(OpenCode, AppStatus.Unlimited, childInheritance: ChildInheritanceMode.AllDescendants)],
            unrelatedParentWithReusedPid,
            child);

        Assert.Equal(AppStatus.Normal, resolver.Resolve(child).Status);
    }

    [Fact]
    public void Parent_in_other_session_does_not_grant_inheritance()
    {
        var parent = Process(10, 1, OpenCode, sessionId: 2);
        var child = Process(11, 10, SameFolderHelper, Start.AddSeconds(1), sessionId: 1);
        var resolver = Resolver(
            [AppRule.CreatePath(OpenCode, AppStatus.Unlimited, childInheritance: ChildInheritanceMode.AllDescendants)],
            parent,
            child);

        Assert.Equal(AppStatus.Normal, resolver.Resolve(child).Status);
    }

    [Fact]
    public void Parent_graph_cycle_is_safe_and_does_not_inherit()
    {
        var first = Process(10, 11, OtherFolderApp);
        var second = Process(11, 10, SameFolderHelper);
        var resolver = Resolver([], first, second);

        Assert.Equal(AppStatus.Normal, resolver.Resolve(first).Status);
        Assert.Equal(AppStatus.Normal, resolver.Resolve(second).Status);
    }

    [Fact]
    public void Explicit_child_rule_overrides_inheritance()
    {
        var parent = Process(10, 1, OpenCode);
        var forbiddenChild = Process(11, 10, SameFolderHelper, Start.AddSeconds(1));
        var unlimitedChild = Process(12, 10, OtherFolderApp, Start.AddSeconds(1));
        var resolver = Resolver(
        [
            AppRule.CreatePath(OpenCode, AppStatus.Unlimited, childInheritance: ChildInheritanceMode.AllDescendants),
            AppRule.CreatePath(SameFolderHelper, AppStatus.Forbidden),
            AppRule.CreatePath(OtherFolderApp, AppStatus.Unlimited, childInheritance: ChildInheritanceMode.None),
        ],
        parent,
        forbiddenChild,
        unlimitedChild);

        var forbidden = resolver.Resolve(forbiddenChild);
        var unlimited = resolver.Resolve(unlimitedChild);

        Assert.Equal(AppStatus.Forbidden, forbidden.Status);
        Assert.False(forbidden.IsInherited);
        Assert.Equal(AppStatus.Unlimited, unlimited.Status);
        Assert.False(unlimited.IsInherited);
        Assert.Null(unlimited.InheritedFromPath);
    }

    [Fact]
    public void Explicit_normal_rule_blocks_inheritance_for_child_and_grandchild()
    {
        var parent = Process(10, 1, OpenCode);
        var child = Process(11, 10, Cmd, Start.AddSeconds(1));
        var grandchild = Process(12, 11, SameFolderHelper, Start.AddSeconds(2));
        var resolver = Resolver(
        [
            AppRule.CreatePath(OpenCode, AppStatus.Unlimited, childInheritance: ChildInheritanceMode.AllDescendants),
            AppRule.CreatePath(Cmd, AppStatus.Normal),
        ],
        parent,
        child,
        grandchild);

        Assert.Equal(AppStatus.Normal, resolver.Resolve(child).Status);
        Assert.Equal(AppStatus.Normal, resolver.Resolve(grandchild).Status);
    }

    [Fact]
    public void Own_unlimited_rule_without_inheritance_stops_chain()
    {
        var parent = Process(10, 1, OpenCode);
        var intermediate = Process(11, 10, OtherFolderApp, Start.AddSeconds(1));
        var child = Process(12, 11, Cmd, Start.AddSeconds(2));
        var resolver = Resolver(
        [
            AppRule.CreatePath(OpenCode, AppStatus.Unlimited, childInheritance: ChildInheritanceMode.AllDescendants),
            AppRule.CreatePath(OtherFolderApp, AppStatus.Unlimited, childInheritance: ChildInheritanceMode.None),
        ],
        parent,
        intermediate,
        child);

        var intermediateStatus = resolver.Resolve(intermediate);
        var childStatus = resolver.Resolve(child);

        Assert.Equal(AppStatus.Unlimited, intermediateStatus.Status);
        Assert.False(intermediateStatus.IsInherited);
        Assert.Equal(AppStatus.Normal, childStatus.Status);
    }

    [Fact]
    public void Default_explorer_rule_is_never_inheritance_source()
    {
        var settings = TimeGuardSettings.CreateDefault();
        settings.AppRules.Add(AppRule.CreatePath(
            Explorer,
            AppStatus.Unlimited,
            childInheritance: ChildInheritanceMode.AllDescendants));
        var explorer = Process(10, 1, Explorer);
        var child = Process(11, 10, OtherFolderApp, Start.AddSeconds(1));
        var resolver = Resolver(settings.AppRules, explorer, child);

        Assert.Equal(AppStatus.Unlimited, resolver.Resolve(explorer).Status);
        Assert.Equal(AppStatus.Normal, resolver.Resolve(child).Status);
    }

    [Fact]
    public void Protected_path_is_unlimited_but_never_inheritance_source()
    {
        var agent = Process(10, 1, ProtectedAgent);
        var child = Process(11, 10, OtherFolderApp, Start.AddSeconds(1));
        var resolver = new ProcessStatusResolver(
            [AppRule.CreatePath(ProtectedAgent, AppStatus.Unlimited, childInheritance: ChildInheritanceMode.AllDescendants)],
            [agent, child],
            protectedPaths: [ProtectedAgent]);

        Assert.Equal(AppStatus.Unlimited, resolver.Resolve(agent).Status);
        Assert.Equal(AppStatus.Normal, resolver.Resolve(child).Status);
    }

    [Fact]
    public void Forbidden_rule_beats_matching_unlimited_inheritance_source()
    {
        var app = Process(10, 1, OpenCode);
        var resolver = Resolver(
        [
            AppRule.CreatePath(OpenCode, AppStatus.Unlimited, childInheritance: ChildInheritanceMode.AllDescendants),
            AppRule.CreateHash(HashA, AppStatus.Forbidden),
        ],
        app with { Sha256 = HashA });

        var status = resolver.Resolve(app with { Sha256 = HashA });

        Assert.Equal(AppStatus.Forbidden, status.Status);
        Assert.False(status.IsInherited);
    }

    [Fact]
    public void Hash_rule_can_be_inheritance_source_and_broadest_mode_wins()
    {
        var parent = Process(10, 1, OpenCode, sha256: HashA);
        var child = Process(11, 10, OtherFolderApp, Start.AddSeconds(1));
        var resolver = Resolver(
        [
            AppRule.CreateHash(HashA, AppStatus.Unlimited, ChildInheritanceMode.SameFolder),
            AppRule.CreatePath(OpenCode, AppStatus.Unlimited, childInheritance: ChildInheritanceMode.AllDescendants),
        ],
        parent,
        child);

        var status = resolver.Resolve(child);

        Assert.Equal(AppStatus.Unlimited, status.Status);
        Assert.Equal(@"C:\TOOLS\OPENCODE\OPENCODE.EXE", status.InheritedFromPath);
    }

    [Theory]
    [InlineData(AppStatus.Forbidden, ChildInheritanceMode.AllDescendants)]
    [InlineData(AppStatus.Normal, ChildInheritanceMode.SameFolder)]
    public void Invalid_mode_for_non_unlimited_rule_is_rejected(
        AppStatus status,
        ChildInheritanceMode mode)
    {
        var rule = new AppRule { Path = OpenCode, Status = status, ChildInheritance = mode };

        Assert.Throws<ArgumentException>(() => Resolver([rule]));
    }

    [Fact]
    public void Unknown_mode_is_rejected()
    {
        var rule = new AppRule
        {
            Path = OpenCode,
            Status = AppStatus.Unlimited,
            ChildInheritance = (ChildInheritanceMode)99,
        };

        Assert.Throws<ArgumentException>(() => Resolver([rule]));
    }

    [Fact]
    public void Null_process_element_is_rejected()
    {
        Assert.Throws<ArgumentException>(() => new ProcessStatusResolver([], [null!]));
    }

    [Fact]
    public void ResolveWithoutInheritance_uses_only_own_rules()
    {
        var parent = Process(10, 1, OpenCode);
        var child = Process(11, 10, SameFolderHelper, Start.AddSeconds(1));
        var resolver = Resolver(
            [AppRule.CreatePath(OpenCode, AppStatus.Unlimited, childInheritance: ChildInheritanceMode.AllDescendants)],
            parent,
            child);

        Assert.Equal(AppStatus.Normal, resolver.ResolveWithoutInheritance(SameFolderHelper).Status);
        Assert.Equal(AppStatus.Unlimited, resolver.ResolveWithoutInheritance(OpenCode).Status);
        Assert.Equal(AppStatus.Normal, resolver.ResolveWithoutInheritance(null).Status);
        Assert.Equal(AppStatus.Unlimited, resolver.Resolve(parent).Status);
    }

    [Fact]
    public void ResolveProcess_requires_matching_pid_session_path_and_hash()
    {
        var parent = Process(10, 1, OpenCode);
        var child = Process(11, 10, SameFolderHelper, Start.AddSeconds(1), sha256: HashA);
        var resolver = Resolver(
            [AppRule.CreatePath(OpenCode, AppStatus.Unlimited, childInheritance: ChildInheritanceMode.AllDescendants)],
            parent,
            child);

        var resolved = resolver.ResolveProcess(11, 1, SameFolderHelper, HashA);
        var wrongPath = resolver.ResolveProcess(11, 1, OtherFolderApp, HashA);
        var wrongSession = resolver.ResolveProcess(11, 2, SameFolderHelper, HashA);
        var wrongHash = resolver.ResolveProcess(11, 1, SameFolderHelper, new string('b', 64));
        var unknownPid = resolver.ResolveProcess(99, 1, SameFolderHelper, HashA);
        var nonPositivePid = resolver.ResolveProcess(0, 1, SameFolderHelper, HashA);

        Assert.NotNull(resolved);
        Assert.Equal(AppStatus.Unlimited, resolved.Status);
        Assert.Equal(@"C:\TOOLS\OPENCODE\OPENCODE.EXE", resolved.InheritedFromPath);
        Assert.Null(wrongPath);
        Assert.Null(wrongSession);
        Assert.Null(wrongHash);
        Assert.Null(unknownPid);
        Assert.Null(nonPositivePid);
        Assert.Null(resolver.ResolveProcess(11, 1, SameFolderHelper, "not-a-hash"));
    }

    [Fact]
    public void DescribeOwnRule_reports_explicit_rule_presence_status_and_mode()
    {
        var settings = TimeGuardSettings.CreateDefault();
        settings.AppRules.Add(AppRule.CreatePath(
            OpenCode,
            AppStatus.Unlimited,
            childInheritance: ChildInheritanceMode.AllDescendants));
        settings.AppRules.Add(new AppRule { Path = SameFolderHelper, Status = AppStatus.Normal });
        var resolver = Resolver(settings.AppRules);

        var openCode = resolver.DescribeOwnRule(OpenCode);
        var explicitNormal = resolver.DescribeOwnRule(SameFolderHelper);
        var unknown = resolver.DescribeOwnRule(OtherFolderApp);
        var explorer = resolver.DescribeOwnRule(Explorer);
        var protectedDetails = new ProcessStatusResolver(
            [AppRule.CreatePath(ProtectedAgent, AppStatus.Unlimited, childInheritance: ChildInheritanceMode.AllDescendants)],
            [],
            protectedPaths: [ProtectedAgent])
            .DescribeOwnRule(ProtectedAgent);

        Assert.Equal(new AppOwnRuleDetails(
            AppStatus.Unlimited,
            HasExplicitRule: true,
            ChildInheritanceMode.AllDescendants), openCode);
        Assert.Equal(new AppOwnRuleDetails(
            AppStatus.Normal,
            HasExplicitRule: true,
            ChildInheritanceMode.None), explicitNormal);
        Assert.Equal(new AppOwnRuleDetails(
            AppStatus.Normal,
            HasExplicitRule: false,
            ChildInheritanceMode.None), unknown);
        Assert.Equal(new AppOwnRuleDetails(
            AppStatus.Unlimited,
            HasExplicitRule: true,
            ChildInheritanceMode.None), explorer);
        Assert.Equal(new AppOwnRuleDetails(
            AppStatus.Unlimited,
            HasExplicitRule: false,
            ChildInheritanceMode.None), protectedDetails);
    }

    [Fact]
    public void ResolveInheritedFrom_recomputes_effective_status_under_current_rules()
    {
        var allSettings = new TimeGuardSettings();
        allSettings.AppRules.Add(AppRule.CreatePath(
            OpenCode,
            AppStatus.Unlimited,
            childInheritance: ChildInheritanceMode.AllDescendants));
        var allResolver = Resolver(allSettings.AppRules);

        var sameFolderSettings = new TimeGuardSettings();
        sameFolderSettings.AppRules.Add(AppRule.CreatePath(
            OpenCode,
            AppStatus.Unlimited,
            childInheritance: ChildInheritanceMode.SameFolder));
        var sameFolderResolver = Resolver(sameFolderSettings.AppRules);

        var normalSettings = new TimeGuardSettings();
        normalSettings.AppRules.Add(AppRule.CreatePath(
            OpenCode,
            AppStatus.Unlimited,
            childInheritance: ChildInheritanceMode.AllDescendants));
        normalSettings.AppRules.Add(new AppRule { Path = SameFolderHelper, Status = AppStatus.Normal });
        var normalResolver = Resolver(normalSettings.AppRules);

        var inherited = allResolver.ResolveInheritedFrom(SameFolderHelper, null, OpenCode);
        var outsideWithAll = allResolver.ResolveInheritedFrom(OtherFolderApp, null, OpenCode);
        var insideWithSameFolder = sameFolderResolver.ResolveInheritedFrom(SameFolderHelper, null, OpenCode);
        var outsideWithSameFolder = sameFolderResolver.ResolveInheritedFrom(OtherFolderApp, null, OpenCode);
        var explicitNormal = normalResolver.ResolveInheritedFrom(SameFolderHelper, null, OpenCode);
        var noSourceRule = Resolver([]).ResolveInheritedFrom(SameFolderHelper, null, OpenCode);
        var normalizedSource = allResolver.ResolveInheritedFrom(
            SameFolderHelper,
            null,
            @"c:/tools/opencode/opencode.exe");

        Assert.Equal(AppStatus.Unlimited, inherited.Status);
        Assert.Equal(@"C:\TOOLS\OPENCODE\OPENCODE.EXE", inherited.InheritedFromPath);
        Assert.Equal(AppStatus.Unlimited, outsideWithAll.Status);
        Assert.Equal(AppStatus.Unlimited, insideWithSameFolder.Status);
        Assert.Equal(AppStatus.Normal, outsideWithSameFolder.Status);
        Assert.Equal(AppStatus.Normal, explicitNormal.Status);
        Assert.Null(explicitNormal.InheritedFromPath);
        Assert.Equal(AppStatus.Normal, noSourceRule.Status);
        Assert.Equal(@"C:\TOOLS\OPENCODE\OPENCODE.EXE", normalizedSource.InheritedFromPath);
    }
}
