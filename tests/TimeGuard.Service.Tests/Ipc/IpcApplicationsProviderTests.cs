using TimeGuard.Core;
using TimeGuard.Service.Ipc;
using TimeGuard.Service.Monitoring;
using TimeGuard.Service.Tests.Monitoring;

namespace TimeGuard.Service.Tests.Ipc;

public sealed class IpcApplicationsProviderTests
{
    private const string Game = @"C:\Games\game.exe";
    private const string Bad = @"C:\Games\bad.exe";
    private const string Allowed = @"C:\Games\allowed.exe";
    private const string Running = @"C:\Games\running.exe";
    private const string HashApp = @"C:\Games\hash-app.exe";
    private const string OpenCode = @"C:\Tools\OpenCode\opencode.exe";
    private const string Helper = @"C:\Tools\OpenCode\rg.exe";
    private const string OutsideHelper = @"C:\Tools\OpenCode2\rg.exe";
    private const string Hash = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private static readonly DateTimeOffset T0 = new(2026, 12, 21, 10, 0, 0, TimeSpan.Zero);

    private sealed class FixedTimeProvider : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = T0;

        public override DateTimeOffset GetUtcNow() => Now;

        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }

    private static UsageStatistics SampleStatistics()
    {
        return new UsageStatistics(
        [
            new UsageDaySummary(
                new DateOnly(2026, 12, 20),
                10_800_000,
                60_000,
                10_740_000,
                IsExhausted: false,
                IsToday: false,
                new Dictionary<string, long> { [@"C:\GAMES\GAME.EXE"] = 60_000 }),
            new UsageDaySummary(
                new DateOnly(2026, 12, 21),
                10_800_000,
                120_000,
                10_680_000,
                IsExhausted: false,
                IsToday: true,
                new Dictionary<string, long>
                {
                    [@"C:\GAMES\GAME.EXE"] = 30_000,
                    [@"C:\GAMES\BAD.EXE"] = 30_000,
                    [@"C:\GAMES\ALLOWED.EXE"] = 60_000,
                }),
        ]);
    }

    private static (IpcApplicationsProvider Provider,
        FakeSettingsService Settings,
        FakeRuntimeState Runtime,
        AgentTelemetryStore Telemetry,
        ObservedApplicationStore Observed,
        FixedTimeProvider Time) Create()
    {
        var time = new FixedTimeProvider();
        var settings = new FakeSettingsService();
        var defaults = TimeGuardSettings.CreateDefault();
        defaults.AppRules.Add(new AppRule { Path = Bad, Status = AppStatus.Forbidden });
        defaults.AppRules.Add(new AppRule { Path = Allowed, Status = AppStatus.Unlimited });
        defaults.AppRules.Add(new AppRule { Sha256 = Hash, Status = AppStatus.Forbidden });
        settings.Initialize(defaults);

        var runtime = new FakeRuntimeState
        {
            StatisticsHandler = _ => SampleStatistics(),
        };
        var telemetry = new AgentTelemetryStore(new AgentTelemetryOptions(), time);
        var observed = new ObservedApplicationStore();
        observed.Observe(
            new MonitoringSnapshot(
                [],
                [new RunningProcess(100, 1, 1, @"c:/games/running.exe")],
                []),
            defaults.SystemRoot,
            T0.AddSeconds(-10));
        telemetry.Record(1, HashApp, Hash.ToUpperInvariant(), screenLocked: false);
        time.Now = T0;

        var provider = new IpcApplicationsProvider(settings, runtime, telemetry, observed);
        return (provider, settings, runtime, telemetry, observed, time);
    }

    [Fact]
    public void Build_combines_spent_observed_and_telemetry_apps_with_statuses()
    {
        var (provider, _, runtime, _, _, _) = Create();

        var snapshot = provider.Build();

        Assert.Equal(UsageHistory.RetentionDays + 1, runtime.LastRequestedDays);
        Assert.Equal(5, snapshot.Items.Count);
        Assert.Equal(
            [@"C:\GAMES\HASH-APP.EXE", @"C:\GAMES\RUNNING.EXE", @"C:\GAMES\ALLOWED.EXE", @"C:\GAMES\BAD.EXE", @"C:\GAMES\GAME.EXE"],
            snapshot.Items.Select(item => item.Path));

        var hashApp = snapshot.Items[0];
        Assert.Equal(Hash, hashApp.Sha256);
        Assert.Equal(AppStatus.Forbidden, hashApp.Status);
        Assert.True(hashApp.IsRunning);
        Assert.Equal(T0, hashApp.LastSeenUtc);

        var running = snapshot.Items[1];
        Assert.Equal(AppStatus.Normal, running.Status);
        Assert.True(running.IsRunning);
        Assert.Equal(T0.AddSeconds(-10), running.LastSeenUtc);

        var allowed = snapshot.Items[2];
        Assert.Equal(AppStatus.Unlimited, allowed.Status);
        Assert.False(allowed.IsRunning);
        Assert.Null(allowed.LastSeenUtc);

        var bad = snapshot.Items[3];
        Assert.Equal(AppStatus.Forbidden, bad.Status);

        var game = snapshot.Items[4];
        Assert.Equal(AppStatus.Normal, game.Status);
        Assert.False(game.IsRunning);
        Assert.Null(game.LastSeenUtc);
    }

    [Fact]
    public void Build_uses_current_rules_after_settings_change()
    {
        var (provider, settings, _, _, _, _) = Create();
        Assert.Equal(AppStatus.Normal, provider.Build().Items.Single(item => item.Path == @"C:\GAMES\GAME.EXE").Status);

        settings.Update(current => current.AppRules.Add(new AppRule
        {
            Path = Game,
            Status = AppStatus.Forbidden,
        }));

        Assert.Equal(AppStatus.Forbidden, provider.Build().Items.Single(item => item.Path == @"C:\GAMES\GAME.EXE").Status);
    }

    [Fact]
    public void Build_includes_configured_rule_paths_not_yet_observed()
    {
        var (provider, settings, _, _, _, _) = Create();
        var notepad = @"C:\Windows\System32\notepad.exe";
        settings.Update(current => current.AppRules.Add(
            AppRule.CreatePath(notepad, AppStatus.Unlimited)));

        var snapshot = provider.Build();

        var item = Assert.Single(snapshot.Items, candidate => candidate.Path == notepad.ToUpperInvariant());
        Assert.Equal(AppStatus.Unlimited, item.Status);
        Assert.False(item.IsRunning);
        Assert.Null(item.LastSeenUtc);
    }

    [Fact]
    public void Build_omits_expired_agent_telemetry_but_returns_observed_apps()
    {
        var (provider, _, _, _, _, time) = Create();

        time.Now = T0 + new AgentTelemetryOptions().ReportTimeout + TimeSpan.FromMilliseconds(1);

        var paths = provider.Build().Items.Select(item => item.Path).ToList();
        Assert.DoesNotContain(@"C:\GAMES\HASH-APP.EXE", paths);
        Assert.Contains(@"C:\GAMES\RUNNING.EXE", paths);
    }

    private static (
        IpcApplicationsProvider Provider,
        FakeSettingsService Settings,
        ObservedApplicationStore Observed)
        CreateInheritanceProvider(
            ChildInheritanceMode mode,
            IReadOnlyList<RunningProcess> processes)
    {
        var time = new FixedTimeProvider();
        var settings = new FakeSettingsService();
        var defaults = TimeGuardSettings.CreateDefault();
        defaults.AppRules.Add(AppRule.CreatePath(
            OpenCode,
            AppStatus.Unlimited,
            childInheritance: mode));
        settings.Initialize(defaults);

        var runtime = new FakeRuntimeState();
        var telemetry = new AgentTelemetryStore(new AgentTelemetryOptions(), time);
        var observed = new ObservedApplicationStore();
        var resolver = new ProcessStatusResolver(
            settings.Settings.AppRules,
            processes,
            settings.Settings.SystemRoot);
        observed.Observe(
            new MonitoringSnapshot([], processes, []),
            settings.Settings.SystemRoot,
            T0,
            resolver);
        return (new IpcApplicationsProvider(settings, runtime, telemetry, observed), settings, observed);
    }

    private static RunningProcess Process(
        int pid,
        int parentPid,
        string path,
        int secondsOffset) =>
        new(pid, parentPid, 1, path, T0.AddSeconds(secondsOffset));

    [Fact]
    public void Build_exposes_inherited_effective_status_and_source_link()
    {
        var processes = new[]
        {
            Process(10, 1, OpenCode, -10),
            Process(11, 10, Helper, -5),
        };
        var (provider, _, _) = CreateInheritanceProvider(
            ChildInheritanceMode.AllDescendants,
            processes);

        var snapshot = provider.Build();

        var parent = Assert.Single(snapshot.Items, item => item.Path == @"C:\TOOLS\OPENCODE\OPENCODE.EXE");
        Assert.Equal(AppStatus.Unlimited, parent.Status);
        Assert.Equal(AppStatus.Unlimited, parent.EffectiveStatus);
        Assert.True(parent.HasOwnRule);
        Assert.Equal(ChildInheritanceMode.AllDescendants, parent.ChildInheritance);
        Assert.Null(parent.InheritedFromPath);
        Assert.True(parent.IsRunning);

        var child = Assert.Single(snapshot.Items, item => item.Path == @"C:\TOOLS\OPENCODE\RG.EXE");
        Assert.Equal(AppStatus.Normal, child.Status);
        Assert.Equal(AppStatus.Unlimited, child.EffectiveStatus);
        Assert.False(child.HasOwnRule);
        Assert.Equal(ChildInheritanceMode.None, child.ChildInheritance);
        Assert.Equal(@"C:\TOOLS\OPENCODE\OPENCODE.EXE", child.InheritedFromPath);
        Assert.True(child.IsRunning);
    }

    [Fact]
    public void Build_keeps_mixed_running_instances_of_helper_top_level()
    {
        var processes = new[]
        {
            Process(10, 1, OpenCode, -10),
            Process(11, 10, Helper, -5),
            Process(12, 1, Helper, -4),
        };
        var (provider, _, _) = CreateInheritanceProvider(
            ChildInheritanceMode.AllDescendants,
            processes);

        var helper = Assert.Single(
            provider.Build().Items,
            item => item.Path == @"C:\TOOLS\OPENCODE\RG.EXE");

        Assert.Equal(AppStatus.Normal, helper.Status);
        Assert.Equal(AppStatus.Normal, helper.EffectiveStatus);
        Assert.False(helper.HasOwnRule);
        Assert.Null(helper.InheritedFromPath);
    }

    [Fact]
    public void Build_recalculates_inheritance_after_rule_changes_without_new_observation()
    {
        var processes = new[]
        {
            Process(10, 1, OpenCode, -10),
            Process(11, 10, Helper, -5),
        };
        var (provider, settings, _) = CreateInheritanceProvider(
            ChildInheritanceMode.AllDescendants,
            processes);
        Assert.Equal(
            AppStatus.Unlimited,
            provider.Build().Items.Single(item => item.Path == @"C:\TOOLS\OPENCODE\RG.EXE").EffectiveStatus);

        settings.Update(current =>
            current.AppRules.Single(rule => rule.Path == @"C:\TOOLS\OPENCODE\OPENCODE.EXE").ChildInheritance =
                ChildInheritanceMode.None);
        var disabled = provider.Build().Items.Single(item => item.Path == @"C:\TOOLS\OPENCODE\RG.EXE");
        Assert.Equal(AppStatus.Normal, disabled.EffectiveStatus);
        Assert.Null(disabled.InheritedFromPath);

        settings.Update(current =>
            current.AppRules.Single(rule => rule.Path == @"C:\TOOLS\OPENCODE\OPENCODE.EXE").ChildInheritance =
                ChildInheritanceMode.AllDescendants);
        settings.Update(current => current.AppRules.Add(
            AppRule.CreatePath(Helper, AppStatus.Normal)));
        var exception = provider.Build().Items.Single(item => item.Path == @"C:\TOOLS\OPENCODE\RG.EXE");
        Assert.True(exception.HasOwnRule);
        Assert.Equal(AppStatus.Normal, exception.Status);
        Assert.Equal(AppStatus.Normal, exception.EffectiveStatus);
        Assert.Null(exception.InheritedFromPath);

        settings.Update(current =>
        {
            current.AppRules.RemoveAll(rule => rule.Path == @"C:\TOOLS\OPENCODE\OPENCODE.EXE");
            current.AppRules.RemoveAll(rule => rule.Path == @"C:\TOOLS\OPENCODE\RG.EXE");
        });
        var sourceRemoved = provider.Build().Items.Single(item => item.Path == @"C:\TOOLS\OPENCODE\RG.EXE");
        Assert.False(sourceRemoved.HasOwnRule);
        Assert.Equal(AppStatus.Normal, sourceRemoved.EffectiveStatus);
        Assert.Null(sourceRemoved.InheritedFromPath);
    }

    [Fact]
    public void Build_does_not_inherit_for_same_folder_mode_outside_source_folder()
    {
        var processes = new[]
        {
            Process(10, 1, OpenCode, -10),
            Process(11, 10, OutsideHelper, -5),
        };
        var (provider, _, _) = CreateInheritanceProvider(
            ChildInheritanceMode.SameFolder,
            processes);

        var helper = Assert.Single(
            provider.Build().Items,
            item => item.Path == @"C:\TOOLS\OPENCODE2\RG.EXE");

        Assert.Equal(AppStatus.Normal, helper.EffectiveStatus);
        Assert.Null(helper.InheritedFromPath);
    }

    [Fact]
    public void Build_returns_empty_snapshot_when_nothing_is_known()
    {
        var time = new FixedTimeProvider();
        var settings = new FakeSettingsService();
        settings.Initialize(TimeGuardSettings.CreateDefault());
        var runtime = new FakeRuntimeState
        {
            StatisticsHandler = days => new UsageStatistics(
                Enumerable.Range(0, days)
                    .Select(offset => new UsageDaySummary(
                        new DateOnly(2026, 12, 21).AddDays(offset - days + 1),
                        10_800_000,
                        0,
                        10_800_000,
                        IsExhausted: false,
                        IsToday: offset == days - 1,
                        new Dictionary<string, long>()))
                    .ToList()),
        };
        var provider = new IpcApplicationsProvider(
            settings,
            runtime,
            new AgentTelemetryStore(new AgentTelemetryOptions(), time),
            new ObservedApplicationStore());

        var snapshot = provider.Build();

        Assert.Empty(snapshot.Items);
    }
}
