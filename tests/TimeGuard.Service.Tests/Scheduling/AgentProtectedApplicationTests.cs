using TimeGuard.Core;
using TimeGuard.Service.Agents;

namespace TimeGuard.Service.Tests.Scheduling;

public sealed class AgentProtectedApplicationTests
{
    private const string AgentPath = @"C:\Program Files\TimeGuard\TimeGuard.App.exe";
    private static readonly DateTimeOffset Monday10 = MutableSchedulingTimeProvider.Monday10Offset;

    private static RunningProcess AgentProcess() =>
        new(100, 1, 1, AgentPath, Monday10.AddMinutes(-5), null, @"TESTPC\Child");

    [Fact]
    public void Running_agent_is_unlimited_and_does_not_consume_child_time()
    {
        using var harness = new SchedulingTestHarness(
            agentOptions: new AgentOptions { ExecutablePath = AgentPath });
        harness.Processes.Processes = [AgentProcess()];

        harness.Processor.Tick();
        harness.Time.UtcNow = Monday10.AddSeconds(1);
        harness.Processor.Tick();

        Assert.Equal(TimeSpan.Zero, harness.Runtime.GetStatus().Spent);
        Assert.False(File.Exists(harness.Paths.StateFilePath));
        Assert.Empty(harness.Closer.Requests);
        Assert.Contains(harness.ProcessorLogger.Entries, entry =>
            entry.Message.Contains(nameof(UsagePauseReason.UnlimitedApp)));
    }

    [Fact]
    public void Agent_foreground_report_is_unlimited_and_does_not_consume_time()
    {
        using var harness = new SchedulingTestHarness(
            agentOptions: new AgentOptions { ExecutablePath = AgentPath });
        harness.Processes.Processes = [AgentProcess()];
        harness.AgentStore.Record(1, AgentPath, null, screenLocked: false);

        harness.Processor.Tick();
        harness.Time.UtcNow = Monday10.AddSeconds(1);
        harness.Processor.Tick();

        Assert.Equal(TimeSpan.Zero, harness.Runtime.GetStatus().Spent);
        Assert.Contains(harness.ProcessorLogger.Entries, entry =>
            entry.Message.Contains(nameof(UsagePauseReason.UnlimitedApp)));
    }

    [Fact]
    public void Agent_is_not_closed_when_limit_is_exhausted()
    {
        using var harness = new SchedulingTestHarness(
            configure: settings => settings.SetLimit(DayOfWeek.Monday, 0),
            agentOptions: new AgentOptions { ExecutablePath = AgentPath });
        harness.Processes.Processes = [AgentProcess()];

        harness.Processor.Tick();
        harness.Time.UtcNow = Monday10.AddSeconds(3);
        harness.Processor.Tick();

        Assert.True(harness.Runtime.GetStatus().IsExhausted);
        Assert.Empty(harness.Closer.Requests);
        Assert.Empty(harness.Terminator.Requests);
        Assert.Equal(0, harness.Coordinator.PendingCount);
    }
}
