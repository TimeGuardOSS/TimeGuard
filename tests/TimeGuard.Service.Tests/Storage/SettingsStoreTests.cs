using TimeGuard.Core;
using TimeGuard.Service.Paths;
using TimeGuard.Service.Storage;

namespace TimeGuard.Service.Tests.Storage;

public sealed class SettingsStoreTests
{
    [Fact]
    public void LoadOrCreate_CreatesDefaultSettingsFileWithoutBom()
    {
        using var temp = new TempDirectory();
        var paths = new TimeGuardPaths(temp.GetPath("data"));
        var store = new SettingsStore(paths);

        var result = store.LoadOrCreate();

        Assert.True(result.WasCreated);
        Assert.True(File.Exists(paths.SettingsFilePath));
        Assert.Equal(paths.SettingsFilePath, store.FilePath);
        Assert.Equal(TimeGuardSettings.DefaultResetHour, result.Value.ResetHour);
        Assert.NotEmpty(result.Value.AppRules);
        Assert.False(HasUtf8Bom(File.ReadAllBytes(paths.SettingsFilePath)));
    }

    [Fact]
    public void SaveThenLoad_RoundTripsChangedSettings()
    {
        using var temp = new TempDirectory();
        var paths = new TimeGuardPaths(temp.GetPath("data"));
        var store = new SettingsStore(paths);
        var settings = store.LoadOrCreate().Value;
        settings.ResetHour = 6;
        settings.SetLimit(DayOfWeek.Monday, 90);
        settings.AppRules.Add(AppRule.CreateHash(new string('a', 64), AppStatus.Forbidden));
        var expectedRuleCount = settings.AppRules.Count;

        store.Save(settings);
        var reloaded = new SettingsStore(paths).LoadOrCreate();

        Assert.False(reloaded.WasCreated);
        Assert.Equal(6, reloaded.Value.ResetHour);
        Assert.Equal(90, reloaded.Value.GetLimitMinutes(DayOfWeek.Monday));
        Assert.Equal(TimeGuardSettings.DefaultDailyLimitMinutes, reloaded.Value.GetLimitMinutes(DayOfWeek.Tuesday));
        Assert.Equal(expectedRuleCount, reloaded.Value.AppRules.Count);
        Assert.Contains(reloaded.Value.AppRules, rule =>
            rule.Sha256 == new string('a', 64) && rule.Status == AppStatus.Forbidden);
    }

    [Theory]
    [InlineData("{ broken")]
    [InlineData("{\"resetHour\":99}")]
    public void LoadOrCreate_InvalidSettings_BacksUpAndRestoresDefaults(string content)
    {
        using var temp = new TempDirectory();
        var paths = new TimeGuardPaths(temp.GetPath("data"));
        Directory.CreateDirectory(paths.DataDirectory);
        File.WriteAllText(paths.SettingsFilePath, content);

        var result = new SettingsStore(paths).LoadOrCreate();

        Assert.False(result.WasCreated);
        Assert.True(result.WasRecovered);
        Assert.Equal(TimeGuardSettings.DefaultResetHour, result.Value.ResetHour);
        Assert.NotEmpty(result.Value.AppRules);
        var recovery = Assert.IsType<StorageRecovery>(result.Recovery);
        Assert.NotNull(recovery.BackupPath);
        Assert.True(File.Exists(recovery.BackupPath));
        Assert.Equal(content, File.ReadAllText(recovery.BackupPath!));
        Assert.True(recovery.DefaultPersisted);
        Assert.Matches(
            @"^settings\.corrupt-\d{8}-\d{6}(-\d+)?\.json$",
            Path.GetFileName(recovery.BackupPath!));

        var reloaded = new SettingsStore(paths).LoadOrCreate();
        Assert.False(reloaded.WasRecovered);
        Assert.Equal(TimeGuardSettings.DefaultResetHour, reloaded.Value.ResetHour);
    }

    [Fact]
    public void LoadOrCreate_LegacySettingsWithoutAutoCheckField_DefaultsToTrueAndRoundTripsFalse()
    {
        using var temp = new TempDirectory();
        var paths = new TimeGuardPaths(temp.GetPath("data"));
        Directory.CreateDirectory(paths.DataDirectory);
        File.WriteAllText(paths.SettingsFilePath, """{ "resetHour": 5 }""");

        var store = new SettingsStore(paths);
        var loaded = store.LoadOrCreate();

        Assert.False(loaded.WasRecovered);
        Assert.Equal(5, loaded.Value.ResetHour);
        Assert.True(loaded.Value.AutoCheckForUpdates);

        loaded.Value.AutoCheckForUpdates = false;
        store.Save(loaded.Value);
        var reloaded = new SettingsStore(paths).LoadOrCreate();

        Assert.False(reloaded.Value.AutoCheckForUpdates);
    }

    private static bool HasUtf8Bom(byte[] bytes) =>
        bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
}
