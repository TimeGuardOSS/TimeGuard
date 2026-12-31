using TimeGuard.Core;
using TimeGuard.Service.Monitoring;

namespace TimeGuard.Service.Tests.Monitoring;

public sealed class ObservedApplicationStoreTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 21, 10, 0, 0, TimeSpan.Zero);

    private static MonitoringSnapshot Snapshot(
        IReadOnlyList<RunningProcess>? processes = null,
        IReadOnlyList<AgentReport>? reports = null) =>
        new([], processes ?? [], reports ?? []);

    [Fact]
    public void Observe_records_normalized_processes_and_agent_foreground_apps()
    {
        var store = new ObservedApplicationStore();
        var process = new RunningProcess(
            100,
            1,
            1,
            @"c:/games/./game.exe",
            Sha256: new string('A', Sha256Hash.HexLength));
        var report = new AgentReport(1, @"C:\Windows\explorer.exe", null, false, T0);

        store.Observe(Snapshot([process], [report]), @"C:\Windows", T0);

        var items = store.GetSnapshot();
        Assert.Equal(2, items.Count);
        var game = Assert.Single(items, item => item.Path == @"C:\GAMES\GAME.EXE");
        Assert.True(game.IsRunning);
        Assert.Equal(new string('a', Sha256Hash.HexLength), game.Sha256);
        Assert.Equal(T0, game.LastSeenUtc);
        var explorer = Assert.Single(items, item => item.Path == @"C:\WINDOWS\EXPLORER.EXE");
        Assert.True(explorer.IsRunning);
        Assert.Null(explorer.Sha256);
        Assert.Equal(T0, explorer.LastSeenUtc);
    }

    [Fact]
    public void Later_observation_marks_missing_apps_not_running_and_preserves_last_seen()
    {
        var store = new ObservedApplicationStore();
        store.Observe(
            Snapshot([new RunningProcess(100, 1, 1, @"C:\Games\game.exe", Sha256: new string('A', 64))]),
            @"C:\Windows",
            T0);

        store.Observe(Snapshot(), @"C:\Windows", T0.AddSeconds(1));

        var stopped = Assert.Single(store.GetSnapshot());
        Assert.False(stopped.IsRunning);
        Assert.Equal(T0, stopped.LastSeenUtc);
        Assert.Equal(new string('a', 64), stopped.Sha256);

        store.Observe(
            Snapshot([new RunningProcess(101, 1, 1, @"c:\games\game.exe")]),
            @"C:\Windows",
            T0.AddSeconds(2));

        var restarted = Assert.Single(store.GetSnapshot());
        Assert.True(restarted.IsRunning);
        Assert.Equal(T0.AddSeconds(2), restarted.LastSeenUtc);
        Assert.Equal(new string('a', 64), restarted.Sha256);
    }

    [Fact]
    public void Same_app_from_process_and_report_is_stored_once()
    {
        var store = new ObservedApplicationStore();
        var hash = new string('b', 64);

        store.Observe(
            Snapshot(
                [new RunningProcess(100, 1, 1, @"C:\Games\game.exe")],
                [new AgentReport(1, @"c:\games\game.exe", hash, false, T0)]),
            @"C:\Windows",
            T0);

        var item = Assert.Single(store.GetSnapshot());
        Assert.Equal(@"C:\GAMES\GAME.EXE", item.Path);
        Assert.Equal(hash, item.Sha256);
        Assert.True(item.IsRunning);
    }

    [Fact]
    public void Non_running_entries_older_than_retention_are_pruned()
    {
        var store = new ObservedApplicationStore();
        store.Observe(
            Snapshot([new RunningProcess(100, 1, 1, @"C:\Games\game.exe")]),
            @"C:\Windows",
            T0);

        store.Observe(Snapshot(), @"C:\Windows", T0.AddDays(UsageHistory.RetentionDays));
        Assert.Single(store.GetSnapshot());

        store.Observe(
            Snapshot(),
            @"C:\Windows",
            T0.AddDays(UsageHistory.RetentionDays).AddMilliseconds(1));
        Assert.Empty(store.GetSnapshot());
    }

    [Fact]
    public void Invalid_paths_are_skipped_and_arguments_are_validated()
    {
        var store = new ObservedApplicationStore();

        Assert.Throws<ArgumentNullException>(() => store.Observe(null!, @"C:\Windows", T0));
        Assert.Throws<ArgumentException>(() => store.Observe(Snapshot(), " ", T0));

        store.Observe(
            Snapshot(
                [
                    new RunningProcess(1, 0, 1, null),
                    new RunningProcess(2, 0, 1, "   "),
                    new RunningProcess(3, 0, 1, "relative.exe"),
                    new RunningProcess(4, 0, 1, @"C:\Games\bad.exe", Sha256: "not-a-hash"),
                ]),
            @"C:\Windows",
            T0);

        var item = Assert.Single(store.GetSnapshot());
        Assert.Equal(@"C:\GAMES\BAD.EXE", item.Path);
        Assert.Null(item.Sha256);
    }

    [Fact]
    public void Snapshot_is_sorted_by_last_seen_descending()
    {
        var store = new ObservedApplicationStore();
        store.Observe(
            Snapshot([new RunningProcess(1, 0, 1, @"C:\Games\old.exe")]),
            @"C:\Windows",
            T0);
        store.Observe(
            Snapshot([new RunningProcess(2, 0, 1, @"C:\Games\new.exe")]),
            @"C:\Windows",
            T0.AddSeconds(5));

        var items = store.GetSnapshot();

        Assert.Equal([@"C:\GAMES\NEW.EXE", @"C:\GAMES\OLD.EXE"], items.Select(item => item.Path));
        Assert.True(items[0].IsRunning);
        Assert.False(items[1].IsRunning);
    }

    private const string OpenCode = @"C:\Tools\OpenCode\opencode.exe";
    private const string Helper = @"C:\Tools\OpenCode\rg.exe";

    private static TimeGuardSettings InheritanceSettings(ChildInheritanceMode mode)
    {
        var settings = new TimeGuardSettings();
        settings.AppRules.Add(AppRule.CreatePath(
            OpenCode,
            AppStatus.Unlimited,
            childInheritance: mode));
        return settings;
    }

    private static ProcessStatusResolver InheritanceResolver(
        TimeGuardSettings settings,
        IReadOnlyList<RunningProcess> processes) =>
        new(settings.AppRules, processes, settings.SystemRoot);

    [Fact]
    public void Observe_records_inheritance_source_when_all_instances_share_parent()
    {
        var settings = InheritanceSettings(ChildInheritanceMode.AllDescendants);
        var processes = new[]
        {
            new RunningProcess(10, 1, 1, OpenCode, StartTime: T0),
            new RunningProcess(11, 10, 1, Helper, StartTime: T0.AddSeconds(1)),
        };
        var store = new ObservedApplicationStore();
        store.Observe(Snapshot(processes), @"C:\Windows", T0, InheritanceResolver(settings, processes));

        var items = store.GetSnapshot();
        var parent = Assert.Single(items, item => item.Path == @"C:\TOOLS\OPENCODE\OPENCODE.EXE");
        var child = Assert.Single(items, item => item.Path == @"C:\TOOLS\OPENCODE\RG.EXE");
        Assert.Null(parent.InheritedFromPath);
        Assert.Equal(@"C:\TOOLS\OPENCODE\OPENCODE.EXE", child.InheritedFromPath);
        Assert.True(child.IsRunning);
    }

    [Fact]
    public void Observe_does_not_mark_helper_nested_when_instances_are_mixed_or_have_different_parents()
    {
        var settings = InheritanceSettings(ChildInheritanceMode.AllDescendants);
        var mixedProcesses = new[]
        {
            new RunningProcess(10, 1, 1, OpenCode, StartTime: T0),
            new RunningProcess(11, 10, 1, Helper, StartTime: T0.AddSeconds(1)),
            new RunningProcess(12, 1, 1, Helper, StartTime: T0.AddSeconds(2)),
        };
        var mixedStore = new ObservedApplicationStore();
        mixedStore.Observe(
            Snapshot(mixedProcesses),
            @"C:\Windows",
            T0,
            InheritanceResolver(settings, mixedProcesses));

        const string otherLauncher = @"C:\Tools\Other\launcher.exe";
        var twoParentSettings = InheritanceSettings(ChildInheritanceMode.AllDescendants);
        twoParentSettings.AppRules.Add(AppRule.CreatePath(
            otherLauncher,
            AppStatus.Unlimited,
            childInheritance: ChildInheritanceMode.AllDescendants));
        var differentParentProcesses = new[]
        {
            new RunningProcess(20, 1, 1, OpenCode, StartTime: T0),
            new RunningProcess(21, 1, 1, otherLauncher, StartTime: T0),
            new RunningProcess(22, 20, 1, Helper, StartTime: T0.AddSeconds(1)),
            new RunningProcess(23, 21, 1, Helper, StartTime: T0.AddSeconds(1)),
        };
        var differentParentStore = new ObservedApplicationStore();
        differentParentStore.Observe(
            Snapshot(differentParentProcesses),
            @"C:\Windows",
            T0,
            InheritanceResolver(twoParentSettings, differentParentProcesses));

        var mixed = Assert.Single(
            mixedStore.GetSnapshot(),
            item => item.Path == @"C:\TOOLS\OPENCODE\RG.EXE");
        var differentParents = Assert.Single(
            differentParentStore.GetSnapshot(),
            item => item.Path == @"C:\TOOLS\OPENCODE\RG.EXE");
        Assert.Null(mixed.InheritedFromPath);
        Assert.Null(differentParents.InheritedFromPath);
    }

    [Fact]
    public void Observe_recomputes_inheritance_after_rule_change_and_clears_when_stopped()
    {
        var processes = new[]
        {
            new RunningProcess(10, 1, 1, OpenCode, StartTime: T0),
            new RunningProcess(11, 10, 1, Helper, StartTime: T0.AddSeconds(1)),
        };
        var store = new ObservedApplicationStore();
        store.Observe(
            Snapshot(processes),
            @"C:\Windows",
            T0,
            InheritanceResolver(
                InheritanceSettings(ChildInheritanceMode.AllDescendants),
                processes));
        Assert.Equal(
            @"C:\TOOLS\OPENCODE\OPENCODE.EXE",
            Assert.Single(store.GetSnapshot(), item => item.Path == @"C:\TOOLS\OPENCODE\RG.EXE")
                .InheritedFromPath);

        store.Observe(
            Snapshot(processes),
            @"C:\Windows",
            T0.AddSeconds(1),
            InheritanceResolver(InheritanceSettings(ChildInheritanceMode.None), processes));
        Assert.Null(Assert.Single(store.GetSnapshot(), item => item.Path == @"C:\TOOLS\OPENCODE\RG.EXE")
            .InheritedFromPath);

        store.Observe(
            Snapshot(processes),
            @"C:\Windows",
            T0.AddSeconds(2),
            InheritanceResolver(
                InheritanceSettings(ChildInheritanceMode.AllDescendants),
                processes));
        Assert.NotNull(Assert.Single(store.GetSnapshot(), item => item.Path == @"C:\TOOLS\OPENCODE\RG.EXE")
            .InheritedFromPath);

        store.Observe(Snapshot(), @"C:\Windows", T0.AddSeconds(3));
        var stopped = Assert.Single(store.GetSnapshot(), item => item.Path == @"C:\TOOLS\OPENCODE\RG.EXE");
        Assert.False(stopped.IsRunning);
        Assert.Null(stopped.InheritedFromPath);
    }
}
