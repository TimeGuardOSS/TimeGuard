using TimeGuard.Core;
using TimeGuard.Service.Monitoring;

namespace TimeGuard.Service.Tests.Monitoring;

public sealed class WindowsProcessSnapshotProviderTests
{
    private static readonly DateTimeOffset Started = new(2026, 12, 25, 9, 0, 0, TimeSpan.Zero);

    private static WindowsProcessRecord Record(
        int pid,
        int sessionId,
        int parentPid = 100,
        string? path = null,
        string? owner = @"TESTPC\Child",
        DateTimeOffset? startTime = null) =>
        new(pid, parentPid, sessionId, path ?? $@"C:\Apps\app{pid}.exe", startTime ?? Started, owner);

    [Fact]
    public void GetProcesses_maps_records_and_sorts_by_pid()
    {
        var api = new FakeWindowsProcessSnapshotApi
        {
            Records =
            [
                Record(30, 1, parentPid: 5, path: @"C:\Games\game.exe", owner: @"TESTPC\Child", startTime: Started),
                new WindowsProcessRecord(10, 1, 1, @"C:\Apps\other.exe", StartTime: null, Owner: @"TESTPC\Child2"),
            ],
        };
        var provider = new WindowsProcessSnapshotProvider(api);
        var requestedIds = new HashSet<int> { 1 };

        var processes = provider.GetProcesses(requestedIds);

        Assert.Equal([10, 30], processes.Select(process => process.ProcessId).ToArray());
        Assert.Equal([requestedIds], api.Requests);

        var first = processes[0];
        Assert.Equal(1, first.ParentProcessId);
        Assert.Equal(1, first.SessionId);
        Assert.Equal(@"C:\Apps\other.exe", first.ExecutablePath);
        Assert.Null(first.StartTime);
        Assert.Null(first.Sha256);
        Assert.Equal(@"TESTPC\Child2", first.Owner);

        var second = processes[1];
        Assert.Equal(5, second.ParentProcessId);
        Assert.Equal(@"C:\Games\game.exe", second.ExecutablePath);
        Assert.Equal(Started, second.StartTime);
        Assert.Equal(@"TESTPC\Child", second.Owner);
    }

    [Fact]
    public void GetProcesses_filters_unmonitored_sessions_and_skips_invalid_records()
    {
        var api = new FakeWindowsProcessSnapshotApi
        {
            Records =
            [
                Record(10, 1),
                Record(11, 2),
                Record(0, 1),
                Record(-5, 1),
                Record(10, 1, path: @"C:\Duplicate\dup.exe"),
                null!,
                Record(12, 1),
            ],
        };
        var provider = new WindowsProcessSnapshotProvider(api);

        var processes = provider.GetProcesses(new HashSet<int> { 1 });

        Assert.Equal([10, 12], processes.Select(process => process.ProcessId).ToArray());
        Assert.Equal(@"C:\Apps\app10.exe", processes[0].ExecutablePath);
    }

    [Fact]
    public void GetProcessPaths_uses_lightweight_api_and_maps_records()
    {
        var api = new FakeWindowsProcessSnapshotApi
        {
            PathRecords =
            [
                new WindowsProcessRecord(30, 5, 1, @"C:\Games\game.exe", Started, null),
                new WindowsProcessRecord(10, 1, 2, @"C:\Other\other.exe", null, null),
            ],
        };
        var provider = new WindowsProcessSnapshotProvider(api);
        var requestedIds = new HashSet<int> { 1 };

        var processes = provider.GetProcessPaths(requestedIds);

        var process = Assert.Single(processes);
        Assert.Equal(30, process.ProcessId);
        Assert.Equal(5, process.ParentProcessId);
        Assert.Equal(1, process.SessionId);
        Assert.Equal(@"C:\Games\game.exe", process.ExecutablePath);
        Assert.Equal(Started, process.StartTime);
        Assert.Null(process.Owner);
        Assert.Empty(api.Requests);
        Assert.Equal([requestedIds], api.PathRequests);
    }

    [Fact]
    public void GetProcessPaths_returns_empty_without_calling_api_when_no_sessions()
    {
        var api = new FakeWindowsProcessSnapshotApi
        {
            PathRecords = [new WindowsProcessRecord(10, 1, 1, @"C:\Apps\app.exe", null, null)],
        };
        var provider = new WindowsProcessSnapshotProvider(api);

        Assert.Empty(provider.GetProcessPaths(new HashSet<int>()));
        Assert.Empty(api.PathRequests);
    }

    [Fact]
    public void GetProcesses_returns_empty_without_calling_api_when_no_sessions()
    {
        var api = new FakeWindowsProcessSnapshotApi { Records = [Record(10, 1)] };
        var provider = new WindowsProcessSnapshotProvider(api);

        var processes = provider.GetProcesses(new HashSet<int>());

        Assert.Empty(processes);
        Assert.Empty(api.Requests);
    }

    [Fact]
    public void GetProcesses_handles_null_api_result()
    {
        var api = new FakeWindowsProcessSnapshotApi { Records = null! };
        var provider = new WindowsProcessSnapshotProvider(api);

        Assert.Empty(provider.GetProcesses(new HashSet<int> { 1 }));
    }

    [Fact]
    public void GetProcesses_rejects_null_session_set()
    {
        var provider = new WindowsProcessSnapshotProvider(new FakeWindowsProcessSnapshotApi());

        Assert.Throws<ArgumentNullException>(() => provider.GetProcesses(null!));
    }

    [Fact]
    public void Internal_constructor_rejects_null_api()
    {
        Assert.Throws<ArgumentNullException>(() => new WindowsProcessSnapshotProvider((IWindowsProcessSnapshotApi)null!));
    }
}
