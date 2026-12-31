using TimeGuard.Core;
using TimeGuard.Service.Monitoring;

namespace TimeGuard.Service.Tests.Monitoring;

public sealed class AgentTelemetryFallbackTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 25, 10, 0, 0, TimeSpan.Zero);
    private static readonly UserSessionInfo Child = new(1, @"TESTPC\Child", false, true, "S-1-5-21-1");

    [Fact]
    public void Fresh_agent_report_drives_tick_and_expired_report_falls_back_to_running_processes()
    {
        var time = new MonitoringFixedTimeProvider { UtcNow = Now };
        var store = new AgentTelemetryStore(new AgentTelemetryOptions(), time);
        var sessions = new FakeUserSessionProvider { Sessions = [Child] };
        var processes = new FakeProcessSnapshotProvider
        {
            Processes =
            [
                new RunningProcess(100, 1, Child.SessionId, @"C:\Games\game.exe"),
            ],
        };
        var collector = new MonitoringSnapshotCollector(sessions, processes, store);
        var matcher = new AppRuleMatcher(DefaultAppRules.Create());

        // Агент ещё ничего не прислал — резервный режим учитывает запущенное обычное приложение.
        var noReport = UsageTickPlanner.Plan(collector.Collect(), matcher, Now);
        Assert.Equal(UsageTickAction.Consume, noReport.Action);
        Assert.Equal(@"C:\Games\game.exe", noReport.AppPath);
        Assert.Equal(AppStatus.Normal, noReport.AppStatus);

        // Свежий отчёт сообщает о безлимитном explorer.exe — учёт на паузе.
        store.Record(Child.SessionId, @"C:\Windows\explorer.exe", null, screenLocked: false);
        var fresh = UsageTickPlanner.Plan(collector.Collect(), matcher, Now);
        Assert.Equal(UsageTickAction.Pause, fresh.Action);
        Assert.Equal(UsagePauseReason.UnlimitedApp, fresh.PauseReason);

        // Заблокированный экран в свежем отчёте останавливает учёт.
        store.Record(Child.SessionId, @"C:\Windows\explorer.exe", null, screenLocked: true);
        var locked = UsageTickPlanner.Plan(collector.Collect(), matcher, Now);
        Assert.Equal(UsageTickAction.Pause, locked.Action);
        Assert.Equal(UsagePauseReason.ScreenLocked, locked.PauseReason);

        // Агент молчит дольше таймаута — снова резервный режим, паузы из-за трея нет.
        time.UtcNow = Now + UsageTickPlanner.DefaultAgentTimeout + TimeSpan.FromMilliseconds(1);
        var expired = UsageTickPlanner.Plan(collector.Collect(), matcher, time.UtcNow);
        Assert.Equal(UsageTickAction.Consume, expired.Action);
        Assert.Equal(@"C:\Games\game.exe", expired.AppPath);
        Assert.Equal(UsagePauseReason.None, expired.PauseReason);
    }

    [Fact]
    public void Fresh_report_from_another_session_is_ignored()
    {
        const int adminSessionId = 2;
        var time = new MonitoringFixedTimeProvider { UtcNow = Now };
        var store = new AgentTelemetryStore(new AgentTelemetryOptions(), time);
        var sessions = new FakeUserSessionProvider
        {
            Sessions =
            [
                Child,
                new UserSessionInfo(adminSessionId, @"TESTPC\Parent", true, true, "S-1-5-21-2"),
            ],
        };
        var processes = new FakeProcessSnapshotProvider
        {
            Processes =
            [
                new RunningProcess(100, 1, Child.SessionId, @"C:\Games\game.exe"),
            ],
        };
        var collector = new MonitoringSnapshotCollector(sessions, processes, store);
        var matcher = new AppRuleMatcher(DefaultAppRules.Create());

        store.Record(adminSessionId, @"C:\Windows\explorer.exe", null, screenLocked: true);

        var snapshot = collector.Collect();
        Assert.Empty(snapshot.AgentReports);
        var plan = UsageTickPlanner.Plan(snapshot, matcher, Now);
        Assert.Equal(UsageTickAction.Consume, plan.Action);
        Assert.Equal(@"C:\Games\game.exe", plan.AppPath);
    }
}
