using TimeGuard.Core;

namespace TimeGuard.Service.Tests.Scheduling;

public sealed class ObservedApplicationTickTests
{
    [Fact]
    public void Tick_records_running_processes_and_agent_foreground_and_marks_stopped_apps()
    {
        using var harness = new SchedulingTestHarness();
        harness.Processes.Processes =
        [
            new RunningProcess(100, 1, 1, @"C:\Games\game.exe", null, null, @"TESTPC\Child"),
        ];

        harness.Processor.Tick();

        var game = Assert.Single(harness.ObservedApplications.GetSnapshot());
        Assert.Equal(@"C:\GAMES\GAME.EXE", game.Path);
        Assert.True(game.IsRunning);
        Assert.Equal(MutableSchedulingTimeProvider.Monday10Offset, game.LastSeenUtc);

        harness.Processes.Processes = [];
        harness.AgentStore.Record(1, @"C:\Games\foreground.exe", null, screenLocked: false);
        harness.Time.UtcNow = MutableSchedulingTimeProvider.Monday10Offset.AddSeconds(1);
        harness.Processor.Tick();

        var items = harness.ObservedApplications.GetSnapshot();
        var foreground = Assert.Single(items, item => item.Path == @"C:\GAMES\FOREGROUND.EXE");
        Assert.True(foreground.IsRunning);
        Assert.Equal(MutableSchedulingTimeProvider.Monday10Offset.AddSeconds(1), foreground.LastSeenUtc);
        var stoppedGame = Assert.Single(items, item => item.Path == @"C:\GAMES\GAME.EXE");
        Assert.False(stoppedGame.IsRunning);
        Assert.Equal(MutableSchedulingTimeProvider.Monday10Offset, stoppedGame.LastSeenUtc);
    }
}
