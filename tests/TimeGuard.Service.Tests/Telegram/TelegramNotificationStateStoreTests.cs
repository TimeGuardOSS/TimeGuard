using TimeGuard.Service.Paths;
using TimeGuard.Service.Telegram;

namespace TimeGuard.Service.Tests.Telegram;

public sealed class TelegramNotificationStateStoreTests
{
    [Fact]
    public void LoadOrCreate_CreatesEmptyStateWithoutBom()
    {
        using var temp = new TempDirectory();
        var paths = new TimeGuardPaths(temp.GetPath("data"));
        var store = new TelegramNotificationStateStore(paths);

        var result = store.LoadOrCreate();

        Assert.True(result.WasCreated);
        Assert.True(File.Exists(paths.TelegramNotificationStateFilePath));
        Assert.Equal(TelegramNotificationState.CurrentVersion, result.Value.Version);
        Assert.Equal(string.Empty, result.Value.LogicalDay);
        Assert.Empty(result.Value.SentThresholdMinutes);
        Assert.False(result.Value.LimitExhaustedSent);
        Assert.False(result.Value.DailySummarySent);
        Assert.Empty(result.Value.SentForbiddenPaths);
        var bytes = File.ReadAllBytes(paths.TelegramNotificationStateFilePath);
        Assert.False(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF);
    }

    [Fact]
    public void SaveThenLoad_RoundTripsDayMarksAndSupportsCloneAndReset()
    {
        using var temp = new TempDirectory();
        var paths = new TimeGuardPaths(temp.GetPath("data"));
        var store = new TelegramNotificationStateStore(paths);
        store.LoadOrCreate();
        var state = new TelegramNotificationState
        {
            LogicalDay = "2026-12-28",
            SentThresholdMinutes = [10, 5],
            LimitExhaustedSent = true,
            DailySummarySent = true,
            SentForbiddenPaths = [@"C:\Games\forbidden.exe"],
        };

        store.Save(state);
        var loaded = new TelegramNotificationStateStore(paths).LoadOrCreate().Value;

        Assert.Equal("2026-12-28", loaded.LogicalDay);
        Assert.Equal([10, 5], loaded.SentThresholdMinutes);
        Assert.True(loaded.LimitExhaustedSent);
        Assert.True(loaded.DailySummarySent);
        Assert.Equal([@"C:\Games\forbidden.exe"], loaded.SentForbiddenPaths);

        var clone = loaded.Clone();
        clone.SentThresholdMinutes.Add(1);
        clone.SentForbiddenPaths.Clear();
        Assert.Equal([10, 5], loaded.SentThresholdMinutes);
        Assert.Single(loaded.SentForbiddenPaths);

        Assert.False(loaded.ResetForDay("2026-12-28"));
        Assert.True(loaded.ResetForDay("2026-12-29"));
        Assert.Equal("2026-12-29", loaded.LogicalDay);
        Assert.Empty(loaded.SentThresholdMinutes);
        Assert.False(loaded.LimitExhaustedSent);
        Assert.False(loaded.DailySummarySent);
        Assert.Empty(loaded.SentForbiddenPaths);
    }

    [Theory]
    [InlineData("""{"version":2}""")]
    [InlineData("""{"version":1,"logicalDay":null}""")]
    [InlineData("""{"version":1,"sentThresholdMinutes":[0]}""")]
    [InlineData("""{"version":1,"sentForbiddenPaths":[" "]}""")]
    [InlineData("{ broken")]
    public void LoadOrCreate_InvalidState_BacksUpAndResets(string content)
    {
        using var temp = new TempDirectory();
        var paths = new TimeGuardPaths(temp.GetPath("data"));
        Directory.CreateDirectory(paths.DataDirectory);
        File.WriteAllText(paths.TelegramNotificationStateFilePath, content);

        var result = new TelegramNotificationStateStore(paths).LoadOrCreate();

        Assert.True(result.WasRecovered);
        Assert.Equal(string.Empty, result.Value.LogicalDay);
        Assert.NotNull(result.Recovery?.BackupPath);
        Assert.True(File.Exists(result.Recovery!.BackupPath!));
        Assert.Matches(
            @"^telegram-notifications\.corrupt-\d{8}-\d{6}(-\d+)?\.json$",
            Path.GetFileName(result.Recovery.BackupPath!));
    }
}
