using TimeGuard.Service.Paths;
using TimeGuard.Service.Storage;
using TimeGuard.Service.Updates;

namespace TimeGuard.Service.Tests.Storage;

public sealed class UpdateStateStoreTests
{
    private const string Sha256 =
        "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";

    [Fact]
    public void LoadOrCreate_CreatesDefaultUpdateStateFile()
    {
        using var temp = new TempDirectory();
        var paths = new TimeGuardPaths(temp.GetPath("data"));
        var store = new UpdateStateStore(paths);

        var result = store.LoadOrCreate();

        Assert.True(result.WasCreated);
        Assert.False(result.WasRecovered);
        Assert.True(File.Exists(paths.UpdateStateFilePath));
        Assert.Equal(paths.UpdateStateFilePath, store.FilePath);
        Assert.Null(result.Value.LastCheckedAtUtc);
        Assert.Null(result.Value.LastSuccessfulCheckAtUtc);
        Assert.Null(result.Value.LastErrorAtUtc);
        Assert.Null(result.Value.LatestVersion);
        Assert.Null(result.Value.InstallerUrl);
        Assert.Null(result.Value.InstallerSizeBytes);
        Assert.Null(result.Value.InstallerSha256);
        Assert.Null(result.Value.ReleasePageUrl);
        Assert.Null(result.Value.LastError);
    }

    [Fact]
    public void SaveThenLoad_RoundTripsUpdateState()
    {
        using var temp = new TempDirectory();
        var paths = new TimeGuardPaths(temp.GetPath("data"));
        var store = new UpdateStateStore(paths);
        var checkedAt = new DateTimeOffset(2026, 12, 28, 10, 0, 0, TimeSpan.Zero);
        var successAt = new DateTimeOffset(2026, 12, 28, 9, 0, 0, TimeSpan.Zero);
        var errorAt = new DateTimeOffset(2026, 12, 28, 9, 30, 0, TimeSpan.Zero);
        var state = new UpdateState
        {
            LastCheckedAtUtc = checkedAt,
            LastSuccessfulCheckAtUtc = successAt,
            LastErrorAtUtc = errorAt,
            LatestVersion = "3.1.0",
            InstallerUrl = "https://github.com/TimeGuardOSS/TimeGuard/releases/download/v3.1.0/TimeGuard-Setup-3.1.0-win-x64.exe",
            InstallerSizeBytes = 123456,
            InstallerSha256 = Sha256,
            ReleasePageUrl = "https://github.com/TimeGuardOSS/TimeGuard/releases/tag/v3.1.0",
            LastError = "The update check timed out.",
        };

        store.Save(state);
        var reloaded = new UpdateStateStore(paths).LoadOrCreate();

        Assert.False(reloaded.WasCreated);
        Assert.False(reloaded.WasRecovered);
        var actual = reloaded.Value;
        Assert.Equal(checkedAt, actual.LastCheckedAtUtc);
        Assert.Equal(successAt, actual.LastSuccessfulCheckAtUtc);
        Assert.Equal(errorAt, actual.LastErrorAtUtc);
        Assert.Equal("3.1.0", actual.LatestVersion);
        Assert.Equal(state.InstallerUrl, actual.InstallerUrl);
        Assert.Equal(123456, actual.InstallerSizeBytes);
        Assert.Equal(Sha256, actual.InstallerSha256);
        Assert.Equal(state.ReleasePageUrl, actual.ReleasePageUrl);
        Assert.Equal("The update check timed out.", actual.LastError);
    }

    [Theory]
    [InlineData("{ broken")]
    [InlineData("{\"latestVersion\":\"not-a-version\"}")]
    [InlineData("{\"installerSha256\":\"abc\"}")]
    [InlineData("{\"installerSizeBytes\":-1}")]
    [InlineData("{\"installerUrl\":\"http://example.com/file.exe\"}")]
    [InlineData("{\"releasePageUrl\":\"not-a-url\"}")]
    [InlineData("{\"lastError\":\"\"}")]
    [InlineData("{\"lastError\":\"1025 characters\"}")]
    public void LoadOrCreate_CorruptUpdateState_BacksUpAndResetsToDefault(string invalidContent)
    {
        if (invalidContent.Contains("1025 characters", StringComparison.Ordinal))
        {
            invalidContent = "{\"lastError\":\"" + new string('x', UpdateState.MaxLastErrorLength + 1) + "\"}";
        }

        using var temp = new TempDirectory();
        var paths = new TimeGuardPaths(temp.GetPath("data"));
        Directory.CreateDirectory(paths.DataDirectory);
        File.WriteAllText(paths.UpdateStateFilePath, invalidContent);
        var store = new UpdateStateStore(paths);

        var result = store.LoadOrCreate();

        Assert.False(result.WasCreated);
        Assert.True(result.WasRecovered);
        Assert.Null(result.Value.LastCheckedAtUtc);
        Assert.Null(result.Value.LatestVersion);
        var recovery = Assert.IsType<StorageRecovery>(result.Recovery);
        Assert.NotNull(recovery.BackupPath);
        Assert.True(File.Exists(recovery.BackupPath));
        Assert.Equal(invalidContent, File.ReadAllText(recovery.BackupPath!));
        Assert.True(recovery.DefaultPersisted);
        Assert.Matches(
            @"^update-state\.corrupt-\d{8}-\d{6}(-\d+)?\.json$",
            Path.GetFileName(recovery.BackupPath!));

        var reloaded = new UpdateStateStore(paths).LoadOrCreate();
        Assert.False(reloaded.WasRecovered);
        Assert.Null(reloaded.Value.LatestVersion);
    }

    [Fact]
    public void Save_InvalidState_ThrowsWithoutReplacingExistingFile()
    {
        using var temp = new TempDirectory();
        var paths = new TimeGuardPaths(temp.GetPath("data"));
        var store = new UpdateStateStore(paths);
        var initial = store.LoadOrCreate().Value;
        initial.LatestVersion = "3.1.0";
        store.Save(initial);
        var originalJson = File.ReadAllText(paths.UpdateStateFilePath);

        var invalid = new UpdateState { LatestVersion = "bad" };

        Assert.Throws<InvalidDataException>(() => store.Save(invalid));
        Assert.Equal(originalJson, File.ReadAllText(paths.UpdateStateFilePath));
    }
}
