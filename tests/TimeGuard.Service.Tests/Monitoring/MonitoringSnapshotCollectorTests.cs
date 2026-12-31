using TimeGuard.Core;
using TimeGuard.Service.Monitoring;

namespace TimeGuard.Service.Tests.Monitoring;

public sealed class MonitoringSnapshotCollectorTests
{
    private static readonly UserSessionInfo Child = new(1, @"TESTPC\Child", false, true, "S-1-5-21-1");
    private static readonly UserSessionInfo SecondChild = new(4, @"TESTPC\Child2", false, true, "S-1-5-21-2");
    private static readonly UserSessionInfo Admin = new(2, @"TESTPC\Parent", true, true, "S-1-5-21-3");
    private static readonly UserSessionInfo NonInteractive = new(3, @"TESTPC\Child", false, false, "S-1-5-21-4");
    private static readonly UserSessionInfo ServiceSession = new(0, @"TESTPC\Child", false, true, "S-1-5-21-5");
    private static readonly DateTimeOffset Now = new(2026, 12, 25, 10, 0, 0, TimeSpan.Zero);

    private static RunningProcess Process(int pid, int sessionId) =>
        new(pid, 100, sessionId, $@"C:\Apps\app{pid}.exe");

    private static AgentReport Report(int sessionId, string path) =>
        new(sessionId, path, null, false, Now);

    [Fact]
    public void Collect_requests_processes_only_for_child_sessions()
    {
        var userSessions = new FakeUserSessionProvider
        {
            Sessions = [Admin, Child, NonInteractive, ServiceSession],
        };
        var processProvider = new FakeProcessSnapshotProvider
        {
            Processes =
            [
                Process(10, Child.SessionId),
                Process(11, Admin.SessionId),
                Process(12, NonInteractive.SessionId),
                Process(13, ServiceSession.SessionId),
            ],
        };
        var collector = new MonitoringSnapshotCollector(userSessions, processProvider);

        var snapshot = collector.Collect();

        var requested = Assert.Single(processProvider.Requests);
        Assert.Equal([Child.SessionId], requested.ToArray());
        Assert.Equal([10], snapshot.Processes.Select(process => process.ProcessId).ToArray());
        Assert.Equal(4, snapshot.Sessions.Count);
        Assert.Empty(snapshot.AgentReports);
    }

    [Fact]
    public void Collect_supports_multiple_child_sessions_and_defensively_filters_returned_processes()
    {
        var userSessions = new FakeUserSessionProvider
        {
            Sessions = [Admin, Child, SecondChild],
        };
        var processProvider = new FakeProcessSnapshotProvider
        {
            Processes =
            [
                Process(20, SecondChild.SessionId),
                Process(10, Child.SessionId),
                Process(30, Admin.SessionId),
            ],
        };
        var collector = new MonitoringSnapshotCollector(userSessions, processProvider);

        var snapshot = collector.Collect();

        var requested = Assert.Single(processProvider.Requests);
        Assert.Equal([1, 4], requested.OrderBy(id => id).ToArray());
        Assert.Equal([20, 10], snapshot.Processes.Select(process => process.ProcessId).ToArray());
    }

    [Fact]
    public void Collect_does_not_query_processes_without_child_sessions()
    {
        var userSessions = new FakeUserSessionProvider { Sessions = [Admin, NonInteractive, ServiceSession] };
        var processProvider = new FakeProcessSnapshotProvider();
        var collector = new MonitoringSnapshotCollector(userSessions, processProvider);

        var snapshot = collector.Collect([Report(Admin.SessionId, @"C:\Games\game.exe")]);

        Assert.Empty(processProvider.Requests);
        Assert.Empty(snapshot.Processes);
        Assert.Empty(snapshot.AgentReports);
        Assert.Equal(3, snapshot.Sessions.Count);
    }

    [Fact]
    public void Collect_filters_agent_reports_to_child_sessions_and_preserves_order()
    {
        var userSessions = new FakeUserSessionProvider { Sessions = [Admin, Child, SecondChild, NonInteractive] };
        var processProvider = new FakeProcessSnapshotProvider();
        var collector = new MonitoringSnapshotCollector(userSessions, processProvider);
        var childReport = Report(Child.SessionId, @"C:\Games\game.exe");
        var secondReport = Report(SecondChild.SessionId, @"C:\Games\other.exe");

        var snapshot = collector.Collect(
        [
            Report(Admin.SessionId, @"C:\Games\admin.exe"),
            childReport,
            Report(NonInteractive.SessionId, @"C:\Games\background.exe"),
            secondReport,
            null!,
        ]);

        Assert.Equal(2, snapshot.AgentReports.Count);
        Assert.Same(childReport, snapshot.AgentReports[0]);
        Assert.Same(secondReport, snapshot.AgentReports[1]);
    }

    [Fact]
    public void Collect_handles_null_provider_results_as_empty()
    {
        var userSessions = new FakeUserSessionProvider { Sessions = null! };
        var processProvider = new FakeProcessSnapshotProvider();
        var collector = new MonitoringSnapshotCollector(userSessions, processProvider);

        var snapshot = collector.Collect();

        Assert.Empty(snapshot.Sessions);
        Assert.Empty(snapshot.Processes);
        Assert.Empty(processProvider.Requests);

        var childUserSessions = new FakeUserSessionProvider { Sessions = [Child] };
        var nullProcesses = new FakeProcessSnapshotProvider { Processes = null! };
        var secondCollector = new MonitoringSnapshotCollector(childUserSessions, nullProcesses);

        Assert.Empty(secondCollector.Collect().Processes);
    }

    [Fact]
    public void Constructor_validates_arguments()
    {
        var sessions = new FakeUserSessionProvider();
        var processes = new FakeProcessSnapshotProvider();

        Assert.Throws<ArgumentNullException>(() => new MonitoringSnapshotCollector(null!, processes));
        Assert.Throws<ArgumentNullException>(() => new MonitoringSnapshotCollector(sessions, null!));
    }
}
