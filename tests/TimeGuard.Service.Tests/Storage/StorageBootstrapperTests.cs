using Microsoft.Extensions.Logging;
using TimeGuard.Core;
using TimeGuard.Service.Paths;
using TimeGuard.Service.Storage;
using TimeGuard.Service.Telegram;
using TimeGuard.Service.Tests.Enforcement;
using TimeGuard.Service.Updates;

namespace TimeGuard.Service.Tests.Storage;

public sealed class StorageBootstrapperTests
{
    private sealed class RecordingAccessControl : IStorageAccessControl
    {
        public List<string> Calls { get; } = [];

        public void EnsureRestricted(string directory) => Calls.Add(directory);
    }

    private static StorageBootstrapper CreateBootstrapper(
        TimeGuardPaths paths,
        IStorageAccessControl accessControl,
        RecordingLogger<StorageBootstrapper>? logger = null) =>
        new(
            new SettingsStore(paths),
            new StateStore(paths),
            new PinStore(paths),
            new TelegramSettingsStore(paths),
            new ExtraTimeRequestsStore(paths),
            new TelegramNotificationStateStore(paths),
            new UpdateStateStore(paths),
            accessControl,
            paths,
            logger ?? new RecordingLogger<StorageBootstrapper>());

    [Fact]
    public void Initialize_CreatesFilesOnFirstRun_ThenLoadsExisting()
    {
        using var temp = new TempDirectory();
        var paths = new TimeGuardPaths(temp.GetPath("data"));
        var accessControl = new RecordingAccessControl();

        var first = CreateBootstrapper(paths, accessControl).Initialize();
        var second = CreateBootstrapper(paths, accessControl).Initialize();

        Assert.True(first.Settings.WasCreated);
        Assert.True(first.State.WasCreated);
        Assert.True(first.Pin.WasCreated);
        Assert.True(first.TelegramSettings.WasCreated);
        Assert.True(first.ExtraTimeRequests.WasCreated);
        Assert.True(first.TelegramNotificationState.WasCreated);
        Assert.True(first.UpdateState.WasCreated);
        Assert.False(second.Settings.WasCreated);
        Assert.False(second.State.WasCreated);
        Assert.False(second.Pin.WasCreated);
        Assert.False(second.TelegramSettings.WasCreated);
        Assert.False(second.ExtraTimeRequests.WasCreated);
        Assert.False(second.TelegramNotificationState.WasCreated);
        Assert.False(second.UpdateState.WasCreated);
        Assert.False(second.Settings.WasRecovered);
        Assert.False(second.State.WasRecovered);
        Assert.False(second.Pin.WasRecovered);
        Assert.False(second.TelegramSettings.WasRecovered);
        Assert.False(second.ExtraTimeRequests.WasRecovered);
        Assert.False(second.TelegramNotificationState.WasRecovered);
        Assert.False(second.UpdateState.WasRecovered);
        Assert.Null(second.Pin.Value.Pin);
        Assert.Null(second.TelegramSettings.Value.Token);
        Assert.Empty(second.ExtraTimeRequests.Value.Requests);
        Assert.True(File.Exists(paths.SettingsFilePath));
        Assert.True(File.Exists(paths.StateFilePath));
        Assert.True(File.Exists(paths.PinFilePath));
        Assert.True(File.Exists(paths.TelegramSettingsFilePath));
        Assert.True(File.Exists(paths.ExtraTimeRequestsFilePath));
        Assert.True(File.Exists(paths.TelegramNotificationStateFilePath));
        Assert.True(File.Exists(paths.UpdateStateFilePath));
        Assert.Equal(4, accessControl.Calls.Count);
        Assert.All(accessControl.Calls, directory => Assert.Equal(paths.DataDirectory, directory));
    }

    [Fact]
    public void Initialize_CorruptedSettings_RecoversDefaultsAndStillCreatesRemainingFiles()
    {
        using var temp = new TempDirectory();
        var paths = new TimeGuardPaths(temp.GetPath("data"));
        Directory.CreateDirectory(paths.DataDirectory);
        File.WriteAllText(paths.SettingsFilePath, "{ broken");
        var logger = new RecordingLogger<StorageBootstrapper>();

        var result = CreateBootstrapper(paths, new StorageAccessControl(), logger).Initialize();

        Assert.True(result.Settings.WasRecovered);
        Assert.Equal(TimeGuardSettings.DefaultResetHour, result.Settings.Value.ResetHour);
        var recovery = Assert.IsType<StorageRecovery>(result.Settings.Recovery);
        Assert.NotNull(recovery.BackupPath);
        Assert.True(File.Exists(recovery.BackupPath));
        Assert.Equal("{ broken", File.ReadAllText(recovery.BackupPath!));
        Assert.True(recovery.DefaultPersisted);
        Assert.True(result.State.WasCreated);
        Assert.True(File.Exists(paths.StateFilePath));
        Assert.True(File.Exists(paths.PinFilePath));
        Assert.True(File.Exists(paths.TelegramSettingsFilePath));
        Assert.True(File.Exists(paths.ExtraTimeRequestsFilePath));
        Assert.True(File.Exists(paths.UpdateStateFilePath));

        var warning = Assert.Single(logger.Entries, entry => entry.Level == LogLevel.Warning);
        Assert.Contains(paths.SettingsFilePath, warning.Message);
        Assert.Contains("резервная копия сохранена", warning.Message);
        Assert.Contains("восстановлены настройки по умолчанию", warning.Message);
        Assert.Same(recovery.Error, warning.Exception);
    }

    [Fact]
    public void Initialize_AllFilesCorrupted_RecoversEachWithBackupAndWarning()
    {
        using var temp = new TempDirectory();
        var paths = new TimeGuardPaths(temp.GetPath("data"));
        Directory.CreateDirectory(paths.DataDirectory);
        File.WriteAllText(paths.SettingsFilePath, "{ broken settings");
        File.WriteAllText(paths.StateFilePath, "{ broken state");
        File.WriteAllText(paths.PinFilePath, "{ broken pin");
        File.WriteAllText(paths.TelegramSettingsFilePath, "{ broken telegram");
        File.WriteAllText(paths.ExtraTimeRequestsFilePath, "{ broken requests");
        File.WriteAllText(paths.TelegramNotificationStateFilePath, "{ broken notifications");
        File.WriteAllText(paths.UpdateStateFilePath, "{ broken update state");
        var logger = new RecordingLogger<StorageBootstrapper>();

        var result = CreateBootstrapper(paths, new StorageAccessControl(), logger).Initialize();

        Assert.True(result.Settings.WasRecovered);
        Assert.True(result.State.WasRecovered);
        Assert.True(result.Pin.WasRecovered);
        Assert.True(result.TelegramSettings.WasRecovered);
        Assert.True(result.ExtraTimeRequests.WasRecovered);
        Assert.True(result.TelegramNotificationState.WasRecovered);
        Assert.True(result.UpdateState.WasRecovered);
        Assert.Null(result.Pin.Value.Pin);
        Assert.Null(result.TelegramSettings.Value.Token);
        Assert.Empty(result.ExtraTimeRequests.Value.Requests);
        Assert.Equal(string.Empty, result.TelegramNotificationState.Value.LogicalDay);
        Assert.Null(result.UpdateState.Value.LastCheckedAtUtc);
        Assert.Empty(result.State.Value.SpentByAppMs);
        Assert.NotEmpty(result.Settings.Value.AppRules);

        foreach (var (filePath, pattern) in new[]
                 {
                     (paths.SettingsFilePath, "settings.corrupt-*.json"),
                     (paths.StateFilePath, "state.corrupt-*.json"),
                     (paths.PinFilePath, "pin.corrupt-*.json"),
                     (paths.TelegramSettingsFilePath, "telegram.corrupt-*.json"),
                     (paths.ExtraTimeRequestsFilePath, "extra-time-requests.corrupt-*.json"),
                     (paths.TelegramNotificationStateFilePath, "telegram-notifications.corrupt-*.json"),
                     (paths.UpdateStateFilePath, "update-state.corrupt-*.json"),
                 })
        {
            var backup = Assert.Single(Directory.GetFiles(paths.DataDirectory, pattern));
            Assert.Equal($"{{ broken {GetKind(filePath)}", File.ReadAllText(backup));
        }

        Assert.Equal(7, logger.Entries.Count(entry => entry.Level == LogLevel.Warning));
        var pinWarning = Assert.Single(
            logger.Entries,
            entry => entry.Level == LogLevel.Warning && entry.Message.Contains(paths.PinFilePath));
        Assert.Contains("PIN сброшен", pinWarning.Message);

        var reloaded = CreateBootstrapper(paths, new RecordingAccessControl()).Initialize();
        Assert.False(reloaded.Settings.WasRecovered);
        Assert.False(reloaded.State.WasRecovered);
        Assert.False(reloaded.Pin.WasRecovered);
        Assert.False(reloaded.TelegramSettings.WasRecovered);
        Assert.False(reloaded.ExtraTimeRequests.WasRecovered);
        Assert.False(reloaded.TelegramNotificationState.WasRecovered);
        Assert.False(reloaded.UpdateState.WasRecovered);

        static string GetKind(string filePath) => filePath switch
        {
            _ when filePath.EndsWith("settings.json", StringComparison.OrdinalIgnoreCase) => "settings",
            _ when filePath.EndsWith("update-state.json", StringComparison.OrdinalIgnoreCase) => "update state",
            _ when filePath.EndsWith("state.json", StringComparison.OrdinalIgnoreCase) => "state",
            _ when filePath.EndsWith("pin.json", StringComparison.OrdinalIgnoreCase) => "pin",
            _ when filePath.EndsWith("telegram.json", StringComparison.OrdinalIgnoreCase) => "telegram",
            _ when filePath.EndsWith("telegram-notifications.json", StringComparison.OrdinalIgnoreCase) => "notifications",
            _ => "requests",
        };
    }

    [Fact]
    public void Initialize_WhenSettingsCannotBeWritten_UsesDefaultsInMemoryAndWarns()
    {
        using var temp = new TempDirectory();
        var paths = new TimeGuardPaths(temp.GetPath("data"));
        Directory.CreateDirectory(paths.DataDirectory);
        // Каталог на месте файла делает атомарную замену невозможной без исключения.
        Directory.CreateDirectory(paths.SettingsFilePath);
        var logger = new RecordingLogger<StorageBootstrapper>();

        var result = CreateBootstrapper(paths, new StorageAccessControl(), logger).Initialize();

        Assert.True(result.Settings.WasRecovered);
        Assert.Equal(TimeGuardSettings.DefaultResetHour, result.Settings.Value.ResetHour);
        var recovery = Assert.IsType<StorageRecovery>(result.Settings.Recovery);
        Assert.False(recovery.DefaultPersisted);
        Assert.NotNull(recovery.PersistError);
        Assert.True(result.State.WasCreated);
        Assert.True(File.Exists(paths.StateFilePath));

        var warning = Assert.Single(logger.Entries, entry => entry.Level == LogLevel.Warning);
        Assert.Contains(paths.SettingsFilePath, warning.Message);
        Assert.Contains("используется значение по умолчанию в памяти", warning.Message);
    }
}
