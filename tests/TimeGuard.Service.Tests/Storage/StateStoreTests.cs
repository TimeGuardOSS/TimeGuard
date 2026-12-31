using TimeGuard.Core;
using TimeGuard.Service.Paths;
using TimeGuard.Service.Storage;

namespace TimeGuard.Service.Tests.Storage;

public sealed class StateStoreTests
{
    [Fact]
    public void LoadOrCreate_CreatesEmptyStateFile()
    {
        using var temp = new TempDirectory();
        var paths = new TimeGuardPaths(temp.GetPath("data"));
        var store = new StateStore(paths);

        var result = store.LoadOrCreate();

        Assert.True(result.WasCreated);
        Assert.True(File.Exists(paths.StateFilePath));
        Assert.Equal(paths.StateFilePath, store.FilePath);
        Assert.Equal(string.Empty, result.Value.LogicalDay);
        Assert.Equal(0, result.Value.SpentMs);
        Assert.Empty(result.Value.SpentByAppMs);
    }

    [Fact]
    public void SaveThenLoad_RoundTripsState()
    {
        using var temp = new TempDirectory();
        var paths = new TimeGuardPaths(temp.GetPath("data"));
        var store = new StateStore(paths);
        var state = store.LoadOrCreate().Value;
        state.LogicalDay = "2026-12-25";
        state.SpentMs = 120_000;
        state.SpentByAppMs["C:\\GAMES\\GAME.EXE"] = 90_000;
        state.SpentByAppMs["C:\\GAMES\\OTHER.EXE"] = 30_000;
        state.LastObservedLocal = new DateTime(2026, 12, 25, 10, 30, 0);
        state.ClockRollbackDetected = true;
        state.History.Add(new UsageHistoryEntry
        {
            LogicalDay = "2026-12-24",
            LimitMs = 10_800_000,
            SpentMs = 7_200_000,
            SpentByAppMs = new Dictionary<string, long> { [@"C:\GAMES\GAME.EXE"] = 7_200_000 },
        });

        store.Save(state);
        var reloaded = new StateStore(paths).LoadOrCreate();

        Assert.False(reloaded.WasCreated);
        Assert.Equal("2026-12-25", reloaded.Value.LogicalDay);
        Assert.Equal(120_000, reloaded.Value.SpentMs);
        Assert.Equal(90_000, reloaded.Value.SpentByAppMs["C:\\GAMES\\GAME.EXE"]);
        Assert.Equal(30_000, reloaded.Value.SpentByAppMs["C:\\GAMES\\OTHER.EXE"]);
        Assert.Equal(new DateTime(2026, 12, 25, 10, 30, 0), reloaded.Value.LastObservedLocal);
        Assert.True(reloaded.Value.ClockRollbackDetected);
        var history = Assert.Single(reloaded.Value.History);
        Assert.Equal("2026-12-24", history.LogicalDay);
        Assert.Equal(10_800_000, history.LimitMs);
        Assert.Equal(7_200_000, history.SpentMs);
        Assert.Equal(7_200_000, history.SpentByAppMs[@"C:\GAMES\GAME.EXE"]);
    }

    [Fact]
    public void LoadOrCreate_MigratesVersionOneStateToCurrentVersion()
    {
        using var temp = new TempDirectory();
        var paths = new TimeGuardPaths(temp.GetPath("data"));
        Directory.CreateDirectory(paths.DataDirectory);
        File.WriteAllText(
            paths.StateFilePath,
            """{"version": 1, "logicalDay": "2026-12-24", "spentMs": 60000, "spentByAppMs": {"C:\\GAMES\\GAME.EXE": 60000}}""");

        var loaded = new StateStore(paths).LoadOrCreate();

        Assert.False(loaded.WasCreated);
        Assert.Equal(TimeGuardState.CurrentVersion, loaded.Value.Version);
        Assert.Equal("2026-12-24", loaded.Value.LogicalDay);
        Assert.Equal(60_000, loaded.Value.SpentMs);
        Assert.Empty(loaded.Value.History);
    }

    [Fact]
    public void LoadOrCreate_InvalidState_BacksUpAndResetsToEmpty()
    {
        using var temp = new TempDirectory();
        var paths = new TimeGuardPaths(temp.GetPath("data"));
        Directory.CreateDirectory(paths.DataDirectory);
        const string content = "{\"version\":3}";
        File.WriteAllText(paths.StateFilePath, content);

        var result = new StateStore(paths).LoadOrCreate();

        Assert.False(result.WasCreated);
        Assert.True(result.WasRecovered);
        Assert.Equal(string.Empty, result.Value.LogicalDay);
        Assert.Equal(0, result.Value.SpentMs);
        Assert.Empty(result.Value.SpentByAppMs);
        var recovery = Assert.IsType<StorageRecovery>(result.Recovery);
        Assert.NotNull(recovery.BackupPath);
        Assert.True(File.Exists(recovery.BackupPath));
        Assert.Equal(content, File.ReadAllText(recovery.BackupPath!));
        Assert.True(recovery.DefaultPersisted);
        Assert.Matches(
            @"^state\.corrupt-\d{8}-\d{6}(-\d+)?\.json$",
            Path.GetFileName(recovery.BackupPath!));

        var reloaded = new StateStore(paths).LoadOrCreate();
        Assert.False(reloaded.WasRecovered);
        Assert.Equal(string.Empty, reloaded.Value.LogicalDay);
    }
}
