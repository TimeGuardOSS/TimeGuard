using TimeGuard.Core;
using TimeGuard.Ipc.Contracts;
using TimeGuard.Service.Ipc;
using TimeGuard.Service.Tests.Monitoring;

namespace TimeGuard.Service.Tests.Ipc;

public sealed class IpcStatusProviderTests
{
    private static (
        IpcStatusProvider Provider,
        FakeSettingsService Settings,
        FakeRuntimeState Runtime,
        FakeTelegramBotService Telegram)
        Create()
    {
        var settings = new FakeSettingsService();
        settings.Initialize(TimeGuardSettings.CreateDefault());
        var runtime = new FakeRuntimeState();
        var telegram = new FakeTelegramBotService();
        var provider = new IpcStatusProvider(settings, runtime, new FakePinService(), telegram);
        return (provider, settings, runtime, telegram);
    }

    [Fact]
    public void Build_copies_rule_child_inheritance_mode_to_snapshot()
    {
        var (provider, settings, _, _) = Create();
        settings.Update(current => current.AppRules.Add(AppRule.CreatePath(
            @"C:\Apps\opencode.exe",
            AppStatus.Unlimited,
            childInheritance: ChildInheritanceMode.AllDescendants)));

        var snapshot = provider.Build();

        var rule = Assert.Single(
            snapshot.Settings!.AppRules,
            rule => rule.Path == @"C:\APPS\OPENCODE.EXE");
        Assert.Equal(AppStatus.Unlimited, rule.Status);
        Assert.Equal(ChildInheritanceMode.AllDescendants, rule.ChildInheritance);
        Assert.All(
            snapshot.Settings.AppRules.Where(rule => rule.Path != @"C:\APPS\OPENCODE.EXE"),
            rule => Assert.Equal(ChildInheritanceMode.None, rule.ChildInheritance));
    }

    [Fact]
    public void BuildSummary_reflects_telegram_approval_availability()
    {
        var (provider, _, _, telegram) = Create();

        Assert.False(provider.BuildSummary().TelegramApprovalAvailable);

        telegram.IsApprovalAvailable = true;

        Assert.True(provider.BuildSummary().TelegramApprovalAvailable);
    }

    [Fact]
    public void Build_reuses_fresh_spent_by_app_dictionary_from_runtime_status()
    {
        var (provider, _, runtime, _) = Create();
        var spentByApp = new Dictionary<string, long> { [@"C:\GAMES\GAME.EXE"] = 120_000 };
        runtime.Status = new TimeGuardStatus(
            new DateOnly(2026, 12, 21),
            TimeSpan.FromHours(3),
            TimeSpan.FromMinutes(2),
            TimeSpan.FromMinutes(178),
            IsExhausted: false,
            ClockRollbackDetected: false,
            spentByApp,
            DayChanged: false);

        var snapshot = provider.Build();

        Assert.Same(spentByApp, snapshot.Accounting.SpentByAppMs);
    }

    [Fact]
    public void BuildSummary_returns_only_accounting_and_thresholds_without_settings_snapshot()
    {
        var (provider, settings, runtime, _) = Create();
        settings.Update(s => s.WarningThresholdMinutes = [15, 5]);
        runtime.Status = new TimeGuardStatus(
            new DateOnly(2026, 12, 21),
            TimeSpan.FromMinutes(190),
            TimeSpan.FromMinutes(2),
            TimeSpan.FromMinutes(188),
            IsExhausted: false,
            ClockRollbackDetected: false,
            new Dictionary<string, long> { [@"C:\GAMES\GAME.EXE"] = 120_000 },
            DayChanged: false,
            Bonus: TimeSpan.FromMinutes(10));
        var snapshotsBefore = settings.SnapshotCalls;

        var summary = provider.BuildSummary();

        Assert.Equal(snapshotsBefore, settings.SnapshotCalls);
        Assert.Equal("2026-12-21", summary.Accounting.LogicalDay);
        Assert.Equal((long)TimeSpan.FromMinutes(190).TotalMilliseconds, summary.Accounting.LimitMs);
        Assert.Equal((long)TimeSpan.FromMinutes(10).TotalMilliseconds, summary.Accounting.BonusMs);
        Assert.Equal(120_000, summary.Accounting.SpentMs);
        Assert.Equal((long)TimeSpan.FromMinutes(188).TotalMilliseconds, summary.Accounting.RemainingMs);
        Assert.False(summary.Accounting.IsExhausted);
        Assert.Equal([15, 5], summary.WarningThresholdMinutes);
    }
}
