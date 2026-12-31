using TimeGuard.Core;
using TimeGuard.Service.Monitoring;

namespace TimeGuard.Service.Tests.Monitoring;

public sealed class AgentTelemetryStoreTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 25, 10, 0, 0, TimeSpan.Zero);

    private static AgentTelemetryStore CreateStore(
        MonitoringFixedTimeProvider? time = null,
        TimeSpan? timeout = null) =>
        new(
            new AgentTelemetryOptions { ReportTimeout = timeout ?? UsageTickPlanner.DefaultAgentTimeout },
            time ?? new MonitoringFixedTimeProvider { UtcNow = Now });

    [Fact]
    public void Record_stamps_service_time_and_returns_report()
    {
        var time = new MonitoringFixedTimeProvider { UtcNow = Now };
        var store = CreateStore(time);

        var report = store.Record(
            1,
            @"  C:\Games\game.exe  ",
            new string('A', 64),
            screenLocked: true,
            foregroundProcessId: 42);

        Assert.Equal(1, report.SessionId);
        Assert.Equal(@"C:\Games\game.exe", report.ForegroundPath);
        Assert.Equal(new string('a', 64), report.ForegroundSha256);
        Assert.Equal(42, report.ForegroundProcessId);
        Assert.True(report.ScreenLocked);
        Assert.Equal(Now, report.ReceivedAt);
        Assert.Equal(report, Assert.Single(store.GetFreshReports()));
    }

    [Fact]
    public void Record_replaces_latest_report_per_session_and_returns_sorted_reports()
    {
        var time = new MonitoringFixedTimeProvider { UtcNow = Now };
        var store = CreateStore(time);

        store.Record(4, @"C:\Apps\other.exe", null, false);
        store.Record(1, @"C:\Games\first.exe", null, false);
        time.UtcNow = Now.AddSeconds(3);
        var replaced = store.Record(1, @"C:\Games\second.exe", null, true);
        store.Record(2, null, null, true);

        var reports = store.GetFreshReports();

        Assert.Equal([1, 2, 4], reports.Select(report => report.SessionId).ToArray());
        Assert.Same(replaced, reports[0]);
        Assert.Equal(@"C:\Games\second.exe", reports[0].ForegroundPath);
        Assert.True(reports[0].ScreenLocked);
        Assert.Equal(Now.AddSeconds(3), reports[0].ReceivedAt);
        Assert.Null(reports[1].ForegroundPath);
        Assert.Equal(@"C:\Apps\other.exe", reports[2].ForegroundPath);
    }

    [Fact]
    public void HasFreshReport_checks_only_requested_session()
    {
        var time = new MonitoringFixedTimeProvider { UtcNow = Now };
        var store = CreateStore(time);

        Assert.False(store.HasFreshReport(1));

        store.Record(1, @"C:\Games\game.exe", null, false);

        Assert.True(store.HasFreshReport(1));
        Assert.False(store.HasFreshReport(2));
    }

    [Fact]
    public void HasFreshReport_keeps_report_exactly_at_timeout_and_expires_after()
    {
        var time = new MonitoringFixedTimeProvider { UtcNow = Now };
        var store = CreateStore(time);
        store.Record(1, @"C:\Games\game.exe", null, false);

        time.UtcNow = Now + UsageTickPlanner.DefaultAgentTimeout;
        Assert.True(store.HasFreshReport(1));

        time.UtcNow = Now + UsageTickPlanner.DefaultAgentTimeout + TimeSpan.FromMilliseconds(1);
        Assert.False(store.HasFreshReport(1));
    }

    [Fact]
    public void HasFreshReport_removes_expired_report_so_it_does_not_reappear_after_clock_rollback()
    {
        var time = new MonitoringFixedTimeProvider { UtcNow = Now };
        var store = CreateStore(time);
        store.Record(1, @"C:\Games\game.exe", null, false);
        time.UtcNow = Now + UsageTickPlanner.DefaultAgentTimeout + TimeSpan.FromSeconds(1);

        Assert.False(store.HasFreshReport(1));

        time.UtcNow = Now;
        Assert.False(store.HasFreshReport(1));
        Assert.Empty(store.GetFreshReports());
    }

    [Fact]
    public void HasFreshReport_treats_future_report_as_stale_and_removes_it()
    {
        var time = new MonitoringFixedTimeProvider { UtcNow = Now };
        var store = CreateStore(time);
        store.Record(1, @"C:\Games\game.exe", null, false);
        time.UtcNow = Now.AddSeconds(-1);

        Assert.False(store.HasFreshReport(1));

        time.UtcNow = Now;
        Assert.False(store.HasFreshReport(1));
        Assert.Empty(store.GetFreshReports());
    }

    [Fact]
    public void GetFreshReports_keeps_report_exactly_at_timeout_and_expires_after()
    {
        var time = new MonitoringFixedTimeProvider { UtcNow = Now };
        var store = CreateStore(time);
        store.Record(1, @"C:\Games\game.exe", null, false);

        time.UtcNow = Now + UsageTickPlanner.DefaultAgentTimeout;
        Assert.Single(store.GetFreshReports());

        time.UtcNow = Now + UsageTickPlanner.DefaultAgentTimeout + TimeSpan.FromMilliseconds(1);
        Assert.Empty(store.GetFreshReports());
    }

    [Fact]
    public void Expired_report_is_removed_and_does_not_reappear_after_clock_rollback()
    {
        var time = new MonitoringFixedTimeProvider { UtcNow = Now };
        var store = CreateStore(time);
        store.Record(1, @"C:\Games\game.exe", null, false);
        time.UtcNow = Now + UsageTickPlanner.DefaultAgentTimeout + TimeSpan.FromSeconds(1);
        Assert.Empty(store.GetFreshReports());

        time.UtcNow = Now;
        Assert.Empty(store.GetFreshReports());
    }

    [Fact]
    public void Report_with_future_timestamp_is_ignored_and_removed()
    {
        var time = new MonitoringFixedTimeProvider { UtcNow = Now };
        var store = CreateStore(time);
        store.Record(1, @"C:\Games\game.exe", null, false);

        time.UtcNow = Now.AddSeconds(-1);
        Assert.Empty(store.GetFreshReports());

        time.UtcNow = Now;
        Assert.Empty(store.GetFreshReports());
    }

    [Fact]
    public void Custom_timeout_is_respected()
    {
        var time = new MonitoringFixedTimeProvider { UtcNow = Now };
        var store = CreateStore(time, TimeSpan.FromSeconds(2));
        store.Record(1, @"C:\Games\game.exe", null, false);

        time.UtcNow = Now.AddSeconds(2);
        Assert.Single(store.GetFreshReports());

        time.UtcNow = Now.AddSeconds(2) + TimeSpan.FromMilliseconds(1);
        Assert.Empty(store.GetFreshReports());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Blank_path_and_hash_are_stored_as_null(string? value)
    {
        var store = CreateStore();

        var report = store.Record(1, value, value, false, foregroundProcessId: 42);

        Assert.Null(report.ForegroundPath);
        Assert.Null(report.ForegroundSha256);
        Assert.Null(report.ForegroundProcessId);
    }

    [Fact]
    public void Hash_without_path_is_dropped()
    {
        var store = CreateStore();

        var report = store.Record(1, null, new string('B', 64), false, foregroundProcessId: 42);

        Assert.Null(report.ForegroundPath);
        Assert.Null(report.ForegroundSha256);
        Assert.Null(report.ForegroundProcessId);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Non_positive_foreground_process_id_is_dropped(int processId)
    {
        var store = CreateStore();

        var report = store.Record(1, @"C:\Games\game.exe", null, false, foregroundProcessId: processId);

        Assert.Equal(@"C:\Games\game.exe", report.ForegroundPath);
        Assert.Null(report.ForegroundProcessId);
    }

    [Fact]
    public void Missing_foreground_process_id_is_stored_as_null()
    {
        var store = CreateStore();

        var report = store.Record(1, @"C:\Games\game.exe", null, false);

        Assert.Null(report.ForegroundProcessId);
    }

    [Fact]
    public void Invalid_hash_is_rejected()
    {
        var store = CreateStore();

        Assert.Throws<FormatException>(() => store.Record(1, @"C:\Games\game.exe", "not-a-hash", false));
        Assert.Empty(store.GetFreshReports());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Invalid_session_id_is_rejected(int sessionId)
    {
        var store = CreateStore();

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            store.Record(sessionId, @"C:\Games\game.exe", null, false));
        Assert.Throws<ArgumentOutOfRangeException>(() => store.HasFreshReport(sessionId));
    }

    [Fact]
    public void Constructor_and_options_are_validated()
    {
        var time = new MonitoringFixedTimeProvider();
        var options = new AgentTelemetryOptions();

        Assert.Throws<ArgumentNullException>(() => new AgentTelemetryStore(null!, time));
        Assert.Throws<ArgumentNullException>(() => new AgentTelemetryStore(options, null!));

        foreach (var timeout in new[] { TimeSpan.Zero, TimeSpan.FromMilliseconds(-1) })
        {
            var invalid = new AgentTelemetryOptions { ReportTimeout = timeout };
            Assert.Throws<ArgumentOutOfRangeException>(() => invalid.Validate());
            Assert.Throws<ArgumentOutOfRangeException>(() => new AgentTelemetryStore(invalid, time));
        }
    }

    [Fact]
    public void Parallel_record_and_read_are_thread_safe()
    {
        var time = new MonitoringFixedTimeProvider { UtcNow = Now };
        var store = CreateStore(time);

        Parallel.For(0, 200, index =>
        {
            var sessionId = (index % 20) + 1;
            store.Record(sessionId, $@"C:\Apps\app{sessionId}.exe", null, index % 2 == 0);
            _ = store.GetFreshReports();
            _ = store.HasFreshReport(sessionId);
        });

        var reports = store.GetFreshReports();
        Assert.Equal(Enumerable.Range(1, 20), reports.Select(report => report.SessionId));
        Assert.All(reports, report => Assert.Equal($@"C:\Apps\app{report.SessionId}.exe", report.ForegroundPath));
    }
}
