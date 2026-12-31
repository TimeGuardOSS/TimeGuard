using Microsoft.Extensions.Logging.Abstractions;
using TimeGuard.Core;
using TimeGuard.Service.Configuration;
using TimeGuard.Service.Enforcement;
using TimeGuard.Service.Monitoring;
using TimeGuard.Service.Paths;
using TimeGuard.Service.Runtime;
using TimeGuard.Service.Scheduling;
using TimeGuard.Service.Storage;
using TimeGuard.Service.Tests.Enforcement;
using TimeGuard.Service.Tests.Monitoring;

namespace TimeGuard.Service.Tests.Scheduling;

public sealed class SchedulingConcurrencyTests
{
    private const string Game = @"C:\Games\game.exe";
    private const string Other = @"C:\Games\other.exe";
    private static readonly DateTimeOffset Monday10 = MutableSchedulingTimeProvider.Monday10Offset;

    [Fact]
    public async Task Concurrent_ticks_settings_changes_bonus_and_saves_keep_state_consistent()
    {
        using var temp = new TempDirectory();
        var paths = new TimeGuardPaths(temp.GetPath("data"));
        var time = new MutableSchedulingTimeProvider();
        var settings = TimeGuardSettings.CreateDefault();

        var runtime = new RuntimeState(
            new StateStore(paths),
            time,
            NullLogger<RuntimeState>.Instance);
        runtime.Initialize(settings, new TimeGuardState());

        var settingsService = new SettingsService(
            new SettingsStore(paths),
            [runtime],
            NullLogger<SettingsService>.Instance);
        settingsService.Initialize(settings);

        var sessions = new FakeUserSessionProvider
        {
            Sessions =
            [
                new UserSessionInfo(1, @"TESTPC\Child", false, true, "S-1-5-21-1"),
            ],
        };
        var process = new RunningProcess(
            100,
            1,
            1,
            Game,
            Monday10.AddMinutes(-5),
            null,
            @"TESTPC\Child");
        var processes = new FakeProcessSnapshotProvider { Processes = [process] };
        var collector = new MonitoringSnapshotCollector(
            sessions,
            processes,
            new AgentTelemetryStore(new AgentTelemetryOptions(), time));
        var coordinator = new EnforcementCoordinator(
            new FakeWindowCloser(),
            new FakeProcessTerminator(),
            new ProtectedProcessPolicy(9999),
            new EnforcementOptions(),
            time,
            NullLogger<EnforcementCoordinator>.Instance);
        var processor = new UsageTickProcessor(
            collector,
            settingsService,
            runtime,
            coordinator,
            new AgentTelemetryOptions(),
            new SchedulingOptions
            {
                TickInterval = TimeSpan.FromSeconds(1),
                MaxConsumeInterval = TimeSpan.FromSeconds(2),
                StateSaveInterval = TimeSpan.FromSeconds(5),
            },
            time,
            NullLogger<UsageTickProcessor>.Instance);

        const int tickCount = 30;
        const int ipcIterations = 20;
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var tickTask = Task.Run(async () =>
        {
            await start.Task;
            for (var i = 0; i < tickCount; i++)
            {
                time.UtcNow = Monday10.AddSeconds(i);
                processor.Tick();
            }
        });
        var ipcTask = Task.Run(async () =>
        {
            await start.Task;
            for (var i = 0; i < ipcIterations; i++)
            {
                var iteration = i;
                settingsService.Update(current =>
                {
                    current.SetLimit(DayOfWeek.Monday, iteration % 2 == 0 ? 30 : 60);
                    current.ResetHour = iteration % 2 == 0 ? 4 : 5;
                    current.AppRules.RemoveAll(rule =>
                        string.Equals(rule.Path, Other, StringComparison.Ordinal));
                    current.AppRules.Add(new AppRule
                    {
                        Path = Other,
                        Status = iteration % 2 == 0 ? AppStatus.Forbidden : AppStatus.Unlimited,
                    });
                });
                runtime.GrantExtraTime(TimeSpan.FromMilliseconds(1));
                runtime.SaveIfDirty();
            }
        });

        start.SetResult();
        await Task.WhenAll(tickTask, ipcTask).WaitAsync(TimeSpan.FromSeconds(10));

        runtime.SaveIfDirty();
        var loaded = new StateStore(paths).LoadOrCreate().Value;
        loaded.Validate();
        Assert.Equal((tickCount - 1) * 1000, loaded.SpentMs);
        Assert.Equal(ipcIterations, loaded.BonusMs);
        Assert.Equal((tickCount - 1) * 1000, loaded.SpentByAppMs[@"C:\GAMES\GAME.EXE"]);

        var status = runtime.GetStatus();
        Assert.Equal(TimeSpan.FromMilliseconds((tickCount - 1) * 1000), status.Spent);
        Assert.Equal(TimeSpan.FromMilliseconds(ipcIterations), status.Bonus);
    }
}
