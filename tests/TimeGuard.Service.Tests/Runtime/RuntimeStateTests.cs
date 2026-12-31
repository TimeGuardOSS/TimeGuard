using Microsoft.Extensions.Logging.Abstractions;
using TimeGuard.Core;
using TimeGuard.Service.Configuration;
using TimeGuard.Service.Paths;
using TimeGuard.Service.Runtime;
using TimeGuard.Service.Storage;

namespace TimeGuard.Service.Tests.Runtime;

public sealed class RuntimeStateTests
{
    private sealed class FixedTimeProvider : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 21, 10, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => Now;

        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }

    private sealed class ThrowingStateStore : IStateStore
    {
        public string FilePath => "memory-state.json";

        public StorageLoadResult<TimeGuardState> LoadOrCreate() => throw new NotSupportedException();

        public void Save(TimeGuardState state) => throw new IOException("disk failure");
    }

    private sealed class FlakyCountingStateStore : IStateStore
    {
        private readonly IStateStore _inner;

        public FlakyCountingStateStore(IStateStore inner)
        {
            _inner = inner;
        }

        public int SaveCalls { get; private set; }

        public int FailuresRemaining { get; set; }

        public string FilePath => _inner.FilePath;

        public StorageLoadResult<TimeGuardState> LoadOrCreate() => _inner.LoadOrCreate();

        public void Save(TimeGuardState state)
        {
            SaveCalls++;
            if (FailuresRemaining > 0)
            {
                FailuresRemaining--;
                throw new IOException("disk failure");
            }

            _inner.Save(state);
        }
    }

    private static readonly DateTime Monday10 = new(2026, 12, 21, 10, 0, 0);

    private static RuntimeState Create(
        IStateStore store,
        FixedTimeProvider? time = null)
    {
        return new RuntimeState(
            store,
            time ?? new FixedTimeProvider(),
            NullLogger<RuntimeState>.Instance);
    }

    private static TimeGuardSettings SettingsWithMondayLimit(int minutes)
    {
        var settings = TimeGuardSettings.CreateDefault();
        settings.SetLimit(DayOfWeek.Monday, minutes);
        return settings;
    }

    [Fact]
    public void BeforeInitialize_OperationsThrow()
    {
        using var temp = new TempDirectory();
        var paths = new TimeGuardPaths(temp.GetPath("data"));
        var state = Create(new StateStore(paths));

        Assert.Throws<InvalidOperationException>(() => state.GetStatus());
        Assert.Throws<InvalidOperationException>(() => state.GrantExtraTime(TimeSpan.FromMinutes(15)));
        Assert.Throws<InvalidOperationException>(() => state.GetUsageStatistics());
    }

    [Fact]
    public void Grant_override_methods_persist_state_and_keep_memory_on_save_failure()
    {
        using var temp = new TempDirectory();
        var paths = new TimeGuardPaths(temp.GetPath("data"));
        var time = new FixedTimeProvider { Now = new DateTimeOffset(Monday10, TimeSpan.Zero) };
        var runtime = Create(new StateStore(paths), time);
        runtime.Initialize(TimeGuardSettings.CreateDefault(), new TimeGuardState());

        var bonus = runtime.GrantBonusDay();
        Assert.True(bonus.IsBonusDay);
        var persistedBonus = new StateStore(paths).LoadOrCreate().Value;
        Assert.Equal(ControlOverrideKind.BonusDay, persistedBonus.ControlOverride);
        Assert.True(persistedBonus.BonusDayGranted);

        var pause = runtime.GrantControlPause(TimeSpan.FromHours(2));
        Assert.True(pause.IsControlPaused);
        Assert.Equal(
            ControlOverrideKind.Pause,
            new StateStore(paths).LoadOrCreate().Value.ControlOverride);

        var paused = runtime.RecordPausedTime(Monday10.AddMinutes(1), TimeSpan.FromMinutes(1));
        Assert.Equal(TimeSpan.FromMinutes(1), paused.Paused);
        Assert.True(runtime.SaveIfDirty());
        Assert.Equal(
            60_000,
            new StateStore(paths).LoadOrCreate().Value.PausedMs);

        var cancelled = runtime.CancelControlOverride();
        Assert.False(cancelled.HasControlOverride);
        Assert.Equal(
            ControlOverrideKind.None,
            new StateStore(paths).LoadOrCreate().Value.ControlOverride);

        var failing = Create(new ThrowingStateStore());
        failing.Initialize(TimeGuardSettings.CreateDefault(), new TimeGuardState());
        Assert.Throws<IOException>(() => failing.GrantBonusDay());
        Assert.False(failing.GetStatus().HasControlOverride);
    }

    [Fact]
    public void GetUsageStatistics_archives_completed_day_and_uses_local_time_for_today()
    {
        using var temp = new TempDirectory();
        var paths = new TimeGuardPaths(temp.GetPath("data"));
        var time = new FixedTimeProvider { Now = new DateTimeOffset(Monday10, TimeSpan.Zero) };
        var runtime = Create(new StateStore(paths), time);
        var stored = new TimeGuardState
        {
            LogicalDay = "2026-12-21",
            SpentMs = 600_000,
            SpentByAppMs = new Dictionary<string, long> { [@"C:\GAMES\GAME.EXE"] = 600_000 },
            LastObservedLocal = Monday10,
        };
        runtime.Initialize(SettingsWithMondayLimit(60), stored);

        time.Now = new DateTimeOffset(2026, 12, 22, 10, 0, 0, TimeSpan.Zero);
        var statistics = runtime.GetUsageStatistics(3);

        Assert.Equal(new DateOnly(2026, 12, 20), statistics.Days[0].LogicalDay);
        Assert.Equal(new DateOnly(2026, 12, 22), statistics.Today);
        Assert.Equal(3, statistics.Days.Count);
        var yesterday = statistics.Days[1];
        Assert.Equal(TimeSpan.FromMinutes(60).TotalMilliseconds, yesterday.LimitMs);
        Assert.Equal(600_000, yesterday.SpentMs);
        Assert.Equal(TimeSpan.FromMinutes(50).TotalMilliseconds, yesterday.RemainingMs);
        Assert.Equal(600_000, yesterday.SpentByAppMs[@"C:\GAMES\GAME.EXE"]);
        var today = statistics.TodaySummary;
        Assert.Equal(TimeSpan.FromMinutes(180).TotalMilliseconds, today.LimitMs);
        Assert.Equal(0, today.SpentMs);
        Assert.True(today.IsToday);
        Assert.False(yesterday.IsToday);

        Assert.True(runtime.SaveIfDirty());
        var saved = new StateStore(paths).LoadOrCreate().Value;
        Assert.Equal("2026-12-22", saved.LogicalDay);
        var savedHistory = Assert.Single(saved.History);
        Assert.Equal("2026-12-21", savedHistory.LogicalDay);
        Assert.Equal(600_000, savedHistory.SpentMs);

        time.Now = new DateTimeOffset(2026, 12, 23, 10, 0, 0, TimeSpan.Zero);
        var nextDay = runtime.GetUsageStatistics(4);
        var archivedMonday = Assert.Single(
            nextDay.Days,
            day => day.LogicalDay == new DateOnly(2026, 12, 21));
        Assert.Equal(600_000, archivedMonday.SpentMs);
        Assert.Equal(600_000, archivedMonday.SpentByAppMs[@"C:\GAMES\GAME.EXE"]);
        Assert.True(runtime.SaveIfDirty());
        Assert.Equal("2026-12-23", new StateStore(paths).LoadOrCreate().Value.LogicalDay);
        Assert.Throws<ArgumentOutOfRangeException>(() => runtime.GetUsageStatistics(0));
    }

    [Fact]
    public void GetStatus_UsesAppliedSettingsStateAndLocalTime()
    {
        using var temp = new TempDirectory();
        var paths = new TimeGuardPaths(temp.GetPath("data"));
        var stateStore = new StateStore(paths);
        var runtime = Create(stateStore);
        var stored = new TimeGuardState
        {
            LogicalDay = "2026-12-21",
            SpentMs = 600_000,
            SpentByAppMs = new Dictionary<string, long> { [@"C:\GAMES\GAME.EXE"] = 600_000 },
            LastObservedLocal = Monday10,
        };
        runtime.Initialize(SettingsWithMondayLimit(60), stored);

        var status = runtime.GetStatus();

        Assert.Equal(new DateOnly(2026, 12, 21), status.LogicalDay);
        Assert.Equal(TimeSpan.FromMinutes(60), status.Limit);
        Assert.Equal(TimeSpan.FromMinutes(10), status.Spent);
        Assert.Equal(TimeSpan.FromMinutes(50), status.Remaining);
        Assert.Equal(TimeSpan.Zero, status.Bonus);
        Assert.False(status.IsExhausted);
    }

    [Fact]
    public void OnSettingsChanged_UpdatesLimitButPreservesSpentAndBonus()
    {
        using var temp = new TempDirectory();
        var paths = new TimeGuardPaths(temp.GetPath("data"));
        var runtime = Create(new StateStore(paths));
        runtime.Initialize(SettingsWithMondayLimit(60), new TimeGuardState());
        runtime.GrantExtraTime(TimeSpan.FromMinutes(15));

        runtime.OnSettingsChanged(SettingsWithMondayLimit(90));

        var status = runtime.GetStatus();
        Assert.Equal(TimeSpan.FromMinutes(105), status.Limit);
        Assert.Equal(TimeSpan.FromMinutes(15), status.Bonus);
        Assert.Equal(TimeSpan.Zero, status.Spent);
        Assert.Equal(TimeSpan.FromMinutes(105), status.Remaining);
    }

    [Fact]
    public void GrantExtraTime_PersistsBonusAndReturnsUpdatedStatus()
    {
        using var temp = new TempDirectory();
        var paths = new TimeGuardPaths(temp.GetPath("data"));
        var stateStore = new StateStore(paths);
        var runtime = Create(stateStore);
        runtime.Initialize(SettingsWithMondayLimit(60), new TimeGuardState());

        var status = runtime.GrantExtraTime(TimeSpan.FromMinutes(15));

        Assert.Equal(TimeSpan.FromMinutes(15), status.Bonus);
        Assert.Equal(TimeSpan.FromMinutes(75), status.Limit);
        Assert.Equal(TimeSpan.FromMinutes(75), status.Remaining);
        Assert.True(File.Exists(paths.StateFilePath));

        var loaded = new StateStore(paths).LoadOrCreate();
        Assert.False(loaded.WasCreated);
        Assert.Equal(900_000, loaded.Value.BonusMs);
        Assert.Equal("2026-12-21", loaded.Value.LogicalDay);
        Assert.Equal(0, loaded.Value.SpentMs);
    }

    [Fact]
    public void GrantExtraTime_StartsNewLogicalDayAndResetsOldBonusOnSave()
    {
        using var temp = new TempDirectory();
        var paths = new TimeGuardPaths(temp.GetPath("data"));
        var time = new FixedTimeProvider { Now = Monday10 };
        var runtime = Create(new StateStore(paths), time);
        runtime.Initialize(SettingsWithMondayLimit(60), new TimeGuardState());

        runtime.GrantExtraTime(TimeSpan.FromMinutes(15));
        time.Now = new DateTimeOffset(2026, 12, 22, 4, 0, 0, TimeSpan.Zero);

        var status = runtime.GrantExtraTime(TimeSpan.FromMinutes(15));
        var loaded = new StateStore(paths).LoadOrCreate().Value;

        Assert.Equal(new DateOnly(2026, 12, 22), status.LogicalDay);
        Assert.Equal(TimeSpan.FromMinutes(15), status.Bonus);
        Assert.Equal(TimeSpan.FromMinutes(195), status.Remaining); // вторник: 180 + 15
        Assert.Equal("2026-12-22", loaded.LogicalDay);
        Assert.Equal(900_000, loaded.BonusMs);
    }

    [Fact]
    public void GrantExtraTime_WhenSaveFails_LeavesInMemoryStateUnchanged()
    {
        var runtime = Create(new ThrowingStateStore());
        runtime.Initialize(SettingsWithMondayLimit(60), new TimeGuardState());

        Assert.Throws<IOException>(() => runtime.GrantExtraTime(TimeSpan.FromMinutes(15)));

        var status = runtime.GetStatus();
        Assert.Equal(TimeSpan.Zero, status.Bonus);
        Assert.Equal(TimeSpan.FromMinutes(60), status.Remaining);
    }

    [Fact]
    public void GrantExtraTime_InvalidAmountDoesNotSave()
    {
        var runtime = Create(new ThrowingStateStore());
        runtime.Initialize(SettingsWithMondayLimit(60), new TimeGuardState());

        Assert.Throws<ArgumentOutOfRangeException>(() => runtime.GrantExtraTime(TimeSpan.Zero));
        Assert.Throws<ArgumentOutOfRangeException>(() => runtime.GrantExtraTime(TimeSpan.FromMinutes(-1)));
        Assert.Equal(TimeSpan.Zero, runtime.GetStatus().Bonus);
    }

    [Fact]
    public void RecordActiveTime_UpdatesStateInMemoryAndDefersSaveUntilRequested()
    {
        using var temp = new TempDirectory();
        var paths = new TimeGuardPaths(temp.GetPath("data"));
        var stateStore = new StateStore(paths);
        var runtime = Create(stateStore);
        runtime.Initialize(SettingsWithMondayLimit(5), new TimeGuardState());

        var status = runtime.RecordActiveTime(Monday10, @"c:/games/GAME.exe", "a".PadRight(64, 'a'), TimeSpan.FromSeconds(90));

        Assert.Equal(TimeSpan.FromSeconds(90), status.Spent);
        Assert.Equal(TimeSpan.FromMinutes(5) - TimeSpan.FromSeconds(90), status.Remaining);
        Assert.False(status.IsExhausted);
        Assert.Equal(90_000, status.SpentByAppMs[@"C:\GAMES\GAME.EXE"]);
        Assert.False(File.Exists(paths.StateFilePath));

        Assert.True(runtime.SaveIfDirty());
        Assert.False(runtime.SaveIfDirty());

        var loaded = new StateStore(paths).LoadOrCreate();
        Assert.False(loaded.WasCreated);
        Assert.Equal(90_000, loaded.Value.SpentMs);
        Assert.Equal(90_000, loaded.Value.SpentByAppMs[@"C:\GAMES\GAME.EXE"]);
        Assert.Equal("2026-12-21", loaded.Value.LogicalDay);
    }

    [Fact]
    public void SaveIfDirty_WithoutPendingChangesDoesNotWrite()
    {
        using var temp = new TempDirectory();
        var paths = new TimeGuardPaths(temp.GetPath("data"));
        var store = new FlakyCountingStateStore(new StateStore(paths));
        var runtime = Create(store);
        runtime.Initialize(SettingsWithMondayLimit(60), new TimeGuardState());

        Assert.False(runtime.SaveIfDirty());
        Assert.Equal(0, store.SaveCalls);

        runtime.RecordActiveTime(Monday10, @"C:\Games\game.exe", null, TimeSpan.FromSeconds(1));
        Assert.True(runtime.SaveIfDirty());
        Assert.False(runtime.SaveIfDirty());
        Assert.Equal(1, store.SaveCalls);
    }

    [Fact]
    public void SaveIfDirty_WhenSaveFailsKeepsStateDirtyAndRetries()
    {
        using var temp = new TempDirectory();
        var paths = new TimeGuardPaths(temp.GetPath("data"));
        var store = new FlakyCountingStateStore(new StateStore(paths))
        {
            FailuresRemaining = 1,
        };
        var runtime = Create(store);
        runtime.Initialize(SettingsWithMondayLimit(60), new TimeGuardState());
        runtime.RecordActiveTime(Monday10, @"C:\Games\game.exe", null, TimeSpan.FromSeconds(10));

        Assert.Throws<IOException>(() => runtime.SaveIfDirty());

        Assert.Equal(1, store.SaveCalls);
        Assert.Equal(TimeSpan.FromSeconds(10), runtime.GetStatus().Spent);
        Assert.False(File.Exists(paths.StateFilePath));

        Assert.True(runtime.SaveIfDirty());
        Assert.Equal(2, store.SaveCalls);
        var loaded = new StateStore(paths).LoadOrCreate().Value;
        Assert.Equal(10_000, loaded.SpentMs);
        Assert.False(runtime.SaveIfDirty());
    }

    [Fact]
    public void SaveIfDirty_BeforeInitializeThrow()
    {
        using var temp = new TempDirectory();
        var paths = new TimeGuardPaths(temp.GetPath("data"));
        var runtime = Create(new StateStore(paths));

        Assert.Throws<InvalidOperationException>(() => runtime.SaveIfDirty());
    }

    [Fact]
    public void GrantExtraTime_PersistsPendingRecordedTimeAndClearsDirty()
    {
        using var temp = new TempDirectory();
        var paths = new TimeGuardPaths(temp.GetPath("data"));
        var store = new FlakyCountingStateStore(new StateStore(paths));
        var runtime = Create(store);
        runtime.Initialize(SettingsWithMondayLimit(60), new TimeGuardState());
        runtime.RecordActiveTime(Monday10, @"C:\Games\game.exe", null, TimeSpan.FromSeconds(5));

        runtime.GrantExtraTime(TimeSpan.FromMinutes(15));

        Assert.Equal(1, store.SaveCalls);
        var loaded = new StateStore(paths).LoadOrCreate().Value;
        Assert.Equal(5_000, loaded.SpentMs);
        Assert.Equal(900_000, loaded.BonusMs);
        Assert.False(runtime.SaveIfDirty());
        Assert.Equal(1, store.SaveCalls);
    }

    [Fact]
    public void RecordActiveTime_RejectsInvalidArgumentsWithoutSaving()
    {
        var runtime = Create(new ThrowingStateStore());
        runtime.Initialize(SettingsWithMondayLimit(60), new TimeGuardState());

        Assert.Throws<ArgumentException>(() =>
            runtime.RecordActiveTime(Monday10, " ", null, TimeSpan.FromSeconds(1)));
        Assert.Throws<ArgumentNullException>(() =>
            runtime.RecordActiveTime(Monday10, null!, null, TimeSpan.FromSeconds(1)));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            runtime.RecordActiveTime(Monday10, @"C:\Games\game.exe", null, TimeSpan.Zero));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            runtime.RecordActiveTime(Monday10, @"C:\Games\game.exe", null, TimeSpan.FromSeconds(-1)));
        Assert.Equal(TimeSpan.Zero, runtime.GetStatus().Spent);
    }

    [Fact]
    public void RecordActiveTime_InvalidPathDoesNotMutateStateOrMarkDirty()
    {
        using var temp = new TempDirectory();
        var paths = new TimeGuardPaths(temp.GetPath("data"));
        var store = new FlakyCountingStateStore(new StateStore(paths));
        var runtime = Create(store);
        runtime.Initialize(SettingsWithMondayLimit(60), new TimeGuardState());

        Assert.Throws<ArgumentException>(() =>
            runtime.RecordActiveTime(Monday10, "relative.exe", null, TimeSpan.FromSeconds(1)));

        Assert.Equal(TimeSpan.Zero, runtime.GetStatus().Spent);
        Assert.False(runtime.SaveIfDirty());
        Assert.Equal(0, store.SaveCalls);
    }

    [Fact]
    public void RecordActiveTime_WithoutActualChangeDoesNotMarkDirty()
    {
        using var temp = new TempDirectory();
        var paths = new TimeGuardPaths(temp.GetPath("data"));
        var store = new FlakyCountingStateStore(new StateStore(paths));
        var runtime = Create(store);
        var stored = new TimeGuardState
        {
            LogicalDay = "2026-12-21",
            SpentMs = 60 * 60_000,
            SpentByAppMs = new Dictionary<string, long> { [@"C:\GAMES\GAME.EXE"] = 60 * 60_000 },
            LastObservedLocal = Monday10,
        };
        runtime.Initialize(SettingsWithMondayLimit(60), stored);

        var status = runtime.RecordActiveTime(
            Monday10.AddSeconds(1),
            @"C:\Games\game.exe",
            null,
            TimeSpan.FromSeconds(1));

        Assert.True(status.IsExhausted);
        Assert.Equal(TimeSpan.FromMinutes(60), status.Spent);
        Assert.False(runtime.SaveIfDirty());
        Assert.Equal(0, store.SaveCalls);
    }

    [Fact]
    public async Task ConcurrentRecordSaveAndIpcSettingsUpdates_KeepStateConsistent()
    {
        using var temp = new TempDirectory();
        var paths = new TimeGuardPaths(temp.GetPath("data"));
        var settings = SettingsWithMondayLimit(60);
        var runtime = Create(new StateStore(paths));
        runtime.Initialize(settings, new TimeGuardState());
        var settingsService = new SettingsService(
            new SettingsStore(paths),
            [runtime],
            NullLogger<SettingsService>.Instance);
        settingsService.Initialize(settings);

        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var recordTask = Task.Run(async () =>
        {
            await start.Task;
            for (var i = 0; i < 100; i++)
            {
                runtime.RecordActiveTime(
                    Monday10,
                    @"C:\Games\game.exe",
                    null,
                    TimeSpan.FromMilliseconds(1));
            }
        });
        var ipcTask = Task.Run(async () =>
        {
            await start.Task;
            for (var i = 0; i < 20; i++)
            {
                var iteration = i;
                settingsService.Update(current =>
                {
                    current.SetLimit(DayOfWeek.Monday, iteration % 2 == 0 ? 30 : 60);
                    current.ResetHour = iteration % 2 == 0 ? 4 : 5;
                    current.AppRules.RemoveAll(rule =>
                        string.Equals(rule.Path, @"C:\GAMES\OTHER.EXE", StringComparison.Ordinal));
                    current.AppRules.Add(new AppRule
                    {
                        Path = @"C:\GAMES\OTHER.EXE",
                        Status = iteration % 2 == 0 ? AppStatus.Forbidden : AppStatus.Unlimited,
                    });
                });
                runtime.GrantExtraTime(TimeSpan.FromMilliseconds(1));
                runtime.SaveIfDirty();
            }
        });
        var readTask = Task.Run(async () =>
        {
            await start.Task;
            for (var i = 0; i < 100; i++)
            {
                _ = runtime.GetStatus();
                _ = settingsService.GetSnapshot();
            }
        });

        start.SetResult();
        await Task.WhenAll(recordTask, ipcTask, readTask).WaitAsync(TimeSpan.FromSeconds(10));

        runtime.SaveIfDirty();
        var loaded = new StateStore(paths).LoadOrCreate().Value;
        loaded.Validate();
        Assert.Equal(100, loaded.SpentMs);
        Assert.Equal(20, loaded.BonusMs);
        Assert.Equal(100, loaded.SpentByAppMs[@"C:\GAMES\GAME.EXE"]);

        var status = runtime.GetStatus();
        Assert.Equal(TimeSpan.FromMilliseconds(100), status.Spent);
        Assert.Equal(TimeSpan.FromMilliseconds(20), status.Bonus);
        Assert.Equal(100, status.SpentByAppMs[@"C:\GAMES\GAME.EXE"]);
    }

    [Fact]
    public void Initialize_ValidatesAndAllowsSingleCall()
    {
        using var temp = new TempDirectory();
        var paths = new TimeGuardPaths(temp.GetPath("data"));
        var runtime = Create(new StateStore(paths));

        Assert.Throws<ArgumentNullException>(() => runtime.Initialize(null!, new TimeGuardState()));
        Assert.Throws<InvalidDataException>(() =>
            runtime.Initialize(TimeGuardSettings.CreateDefault(), new TimeGuardState { Version = 99 }));

        runtime.Initialize(TimeGuardSettings.CreateDefault(), new TimeGuardState());
        Assert.Throws<InvalidOperationException>(() =>
            runtime.Initialize(TimeGuardSettings.CreateDefault(), new TimeGuardState()));
    }
}
