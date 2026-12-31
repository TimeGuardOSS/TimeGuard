using TimeGuard.Core;
using TimeGuard.Service.Monitoring;

namespace TimeGuard.Service.Tests.Monitoring;

public sealed class MonitoredProcessFilterTests
{
    private static readonly UserSessionInfo Child = new(1, @"TESTPC\Child", false, true);
    private static readonly UserSessionInfo SecondChild = new(4, @"TESTPC\Child2", false, true);
    private static readonly UserSessionInfo Admin = new(2, @"TESTPC\Parent", true, true);
    private static readonly UserSessionInfo NonInteractive = new(3, @"TESTPC\Child", false, false);
    private static readonly UserSessionInfo ServiceSession = new(0, @"TESTPC\Child", false, true);

    private static RunningProcess Process(int pid, int sessionId, string? path = null) =>
        new(pid, 100, sessionId, path ?? $@"C:\Apps\app{pid}.exe");

    [Fact]
    public void Filter_by_sessions_keeps_only_non_admin_interactive_sessions()
    {
        var processes = new[]
        {
            Process(10, Child.SessionId),
            Process(11, Admin.SessionId),
            Process(12, NonInteractive.SessionId),
            Process(13, ServiceSession.SessionId),
            Process(14, SecondChild.SessionId),
        };

        var filtered = MonitoredProcessFilter.Filter(processes, [Admin, Child, NonInteractive, ServiceSession, SecondChild]);

        Assert.Equal([10, 14], filtered.Select(process => process.ProcessId).ToArray());
    }

    [Fact]
    public void Filter_by_session_ids_preserves_order_and_supports_multiple_sessions()
    {
        var processes = new[]
        {
            Process(30, 4),
            Process(10, 1),
            Process(20, 2),
            Process(15, 1),
        };

        var filtered = MonitoredProcessFilter.Filter(processes, new HashSet<int> { 1, 4 });

        Assert.Equal([30, 10, 15], filtered.Select(process => process.ProcessId).ToArray());
        Assert.Same(processes[0], filtered[0]);
    }

    [Fact]
    public void Filter_skips_null_entries()
    {
        var processes = new RunningProcess?[] { null, Process(10, 1), null };

        var filtered = MonitoredProcessFilter.Filter(processes!, new HashSet<int> { 1 });

        var process = Assert.Single(filtered);
        Assert.Equal(10, process.ProcessId);
    }

    [Fact]
    public void Filter_returns_empty_when_no_sessions_or_no_monitored_ids()
    {
        var processes = new[] { Process(10, 1) };

        Assert.Empty(MonitoredProcessFilter.Filter(processes, Array.Empty<UserSessionInfo>()));
        Assert.Empty(MonitoredProcessFilter.Filter(processes, new HashSet<int>()));
        Assert.Empty(MonitoredProcessFilter.Filter([], new HashSet<int> { 1 }));
    }

    [Fact]
    public void Filter_ignores_admin_processes_when_only_admin_sessions_exist()
    {
        var processes = new[] { Process(10, Admin.SessionId), Process(11, NonInteractive.SessionId) };

        var filtered = MonitoredProcessFilter.Filter(processes, [Admin, NonInteractive]);

        Assert.Empty(filtered);
    }

    [Fact]
    public void Arguments_are_validated()
    {
        var processes = new[] { Process(10, 1) };
        var ids = new HashSet<int> { 1 };

        Assert.Throws<ArgumentNullException>(() => MonitoredProcessFilter.Filter(null!, ids));
        Assert.Throws<ArgumentNullException>(() => MonitoredProcessFilter.Filter(processes, (IReadOnlySet<int>)null!));
        Assert.Throws<ArgumentNullException>(() => MonitoredProcessFilter.Filter(null!, [Child]));
        Assert.Throws<ArgumentNullException>(() => MonitoredProcessFilter.Filter(processes, (IReadOnlyList<UserSessionInfo>)null!));
    }
}
