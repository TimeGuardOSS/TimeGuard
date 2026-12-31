using TimeGuard.Service.Paths;
using TimeGuard.Service.Storage;
using TimeGuard.Service.Telegram;

namespace TimeGuard.Service.Tests.Telegram;

public sealed class TelegramSettingsStoreTests
{
    private const string ValidToken = "123456789:ABCDEFGHIJKLMNOPQRSTUVWXYZ_abcdefghi-123";

    [Fact]
    public void LoadOrCreate_CreatesEmptyTelegramFileWithoutBom()
    {
        using var temp = new TempDirectory();
        var paths = new TimeGuardPaths(temp.GetPath("data"));
        var store = new TelegramSettingsStore(paths);

        var result = store.LoadOrCreate();

        Assert.True(result.WasCreated);
        Assert.True(File.Exists(paths.TelegramSettingsFilePath));
        Assert.Equal(TelegramSettings.CurrentVersion, result.Value.Version);
        Assert.Null(result.Value.Token);
        Assert.Null(result.Value.BotUsername);
        Assert.Null(result.Value.ChatId);
        Assert.Null(result.Value.ChatTitle);
        Assert.True(result.Value.NotifyThresholds);
        Assert.Equal([10, 5, 1], result.Value.NotificationThresholdMinutes);
        Assert.True(result.Value.NotifyLimitExhausted);
        Assert.True(result.Value.NotifyDailySummary);
        Assert.Equal(21, result.Value.DailySummaryHour);
        Assert.Equal(0, result.Value.DailySummaryMinute);
        Assert.False(result.Value.NotifyForbiddenLaunch);
        Assert.False(HasUtf8Bom(File.ReadAllBytes(paths.TelegramSettingsFilePath)));
    }

    [Fact]
    public void SaveThenLoad_RoundTripsNotificationSettings()
    {
        using var temp = new TempDirectory();
        var paths = new TimeGuardPaths(temp.GetPath("data"));
        var store = new TelegramSettingsStore(paths);
        store.LoadOrCreate();
        var settings = new TelegramSettings
        {
            NotifyThresholds = false,
            NotificationThresholdMinutes = [30, 10],
            NotifyLimitExhausted = false,
            NotifyDailySummary = false,
            DailySummaryHour = 22,
            DailySummaryMinute = 15,
            NotifyForbiddenLaunch = true,
        };

        store.Save(settings);
        var loaded = new TelegramSettingsStore(paths).LoadOrCreate().Value;

        Assert.False(loaded.NotifyThresholds);
        Assert.Equal([30, 10], loaded.NotificationThresholdMinutes);
        Assert.False(loaded.NotifyLimitExhausted);
        Assert.False(loaded.NotifyDailySummary);
        Assert.Equal(22, loaded.DailySummaryHour);
        Assert.Equal(15, loaded.DailySummaryMinute);
        Assert.True(loaded.NotifyForbiddenLaunch);
    }

    [Theory]
    [InlineData("thresholds-order")]
    [InlineData("thresholds-duplicate")]
    [InlineData("thresholds-range")]
    [InlineData("summary-hour")]
    [InlineData("summary-minute")]
    public void Save_InvalidNotificationSettings_IsRejected(string kind)
    {
        using var temp = new TempDirectory();
        var paths = new TimeGuardPaths(temp.GetPath("data"));
        var store = new TelegramSettingsStore(paths);
        store.LoadOrCreate();
        var settings = new TelegramSettings();
        switch (kind)
        {
            case "thresholds-order":
                settings.NotificationThresholdMinutes = [5, 10];
                break;
            case "thresholds-duplicate":
                settings.NotificationThresholdMinutes = [10, 10];
                break;
            case "thresholds-range":
                settings.NotificationThresholdMinutes = [0, 10];
                break;
            case "summary-hour":
                settings.DailySummaryHour = 24;
                break;
            case "summary-minute":
                settings.DailySummaryMinute = 60;
                break;
        }

        Assert.Throws<InvalidDataException>(() => store.Save(settings));
    }

    [Fact]
    public void SaveThenLoad_RoundTripsTokenBotUsernameAndLinkedChat()
    {
        using var temp = new TempDirectory();
        var paths = new TimeGuardPaths(temp.GetPath("data"));
        var store = new TelegramSettingsStore(paths);
        store.LoadOrCreate();
        var settings = new TelegramSettings
        {
            Token = ValidToken,
            BotUsername = "TimeGuard_Test_bot",
            ChatId = 987654321,
            ChatTitle = "Родитель",
        };

        store.Save(settings);
        var loaded = new TelegramSettingsStore(paths).LoadOrCreate();

        Assert.False(loaded.WasCreated);
        Assert.Equal(ValidToken, loaded.Value.Token);
        Assert.Equal("TimeGuard_Test_bot", loaded.Value.BotUsername);
        Assert.Equal(987654321, loaded.Value.ChatId);
        Assert.Equal("Родитель", loaded.Value.ChatTitle);
        Assert.True(loaded.Value.HasToken);
        Assert.True(loaded.Value.HasLinkedChat);

        var json = File.ReadAllText(paths.TelegramSettingsFilePath);
        Assert.Contains("\"token\": \"", json);
        Assert.Contains("\"botUsername\": \"TimeGuard_Test_bot\"", json);
        Assert.Contains("\"chatId\": 987654321", json);
        Assert.Contains("\"chatTitle\": \"Родитель\"", json);
    }

    [Fact]
    public void Save_InvalidSettings_DoesNotOverwriteExistingFile()
    {
        using var temp = new TempDirectory();
        var paths = new TimeGuardPaths(temp.GetPath("data"));
        var store = new TelegramSettingsStore(paths);
        store.LoadOrCreate();
        var before = File.ReadAllText(paths.TelegramSettingsFilePath);

        var invalid = new TelegramSettings { Token = "not-a-token" };

        Assert.Throws<InvalidDataException>(() => store.Save(invalid));
        Assert.Equal(before, File.ReadAllText(paths.TelegramSettingsFilePath));
    }

    [Theory]
    [InlineData("""{"version":2,"token":null}""")]
    [InlineData("""{"token":"not-a-token"}""")]
    [InlineData("""{"token":"0:abc"}""")]
    [InlineData("""{"botUsername":"Bot"}""")]
    [InlineData("""{"chatId":123}""")]
    [InlineData("""{"token":"123456789:ABCDEFGHIJKLMNOPQRSTUVWXYZ_abcdefghi-123","chatId":0}""")]
    [InlineData("""{"token":"123456789:ABCDEFGHIJKLMNOPQRSTUVWXYZ_abcdefghi-123","chatId":123,"chatTitle":"  "}""")]
    [InlineData("""{"token":"123456789:ABCDEFGHIJKLMNOPQRSTUVWXYZ_abcdefghi-123","botUsername":"@bad"}""")]
    [InlineData("""{"chatTitle":"Родитель"}""")]
    public void Save_InvalidSettings_IsRejected(string json)
    {
        using var temp = new TempDirectory();
        var paths = new TimeGuardPaths(temp.GetPath("data"));
        Directory.CreateDirectory(paths.DataDirectory);
        var document = System.Text.Json.JsonDocument.Parse(json);
        var settings = new TelegramSettings
        {
            Version = document.RootElement.TryGetProperty("version", out var version) ? version.GetInt32() : 1,
            Token = document.RootElement.TryGetProperty("token", out var token) && token.ValueKind != System.Text.Json.JsonValueKind.Null
                ? token.GetString()
                : null,
            BotUsername = document.RootElement.TryGetProperty("botUsername", out var username) ? username.GetString() : null,
            ChatId = document.RootElement.TryGetProperty("chatId", out var chatId) ? chatId.GetInt64() : null,
            ChatTitle = document.RootElement.TryGetProperty("chatTitle", out var chatTitle) ? chatTitle.GetString() : null,
        };

        var store = new TelegramSettingsStore(paths);
        Assert.Throws<InvalidDataException>(() => store.Save(settings));
        Assert.False(File.Exists(paths.TelegramSettingsFilePath));
    }

    [Theory]
    [InlineData("{ broken")]
    [InlineData("""{"version":2}""")]
    [InlineData("""{"token":"bad"}""")]
    [InlineData("""{"chatId":123}""")]
    [InlineData("""{"token":"123456789:ABCDEFGHIJKLMNOPQRSTUVWXYZ_abcdefghi-123","chatId":0}""")]
    [InlineData("""{"token":"123456789:ABCDEFGHIJKLMNOPQRSTUVWXYZ_abcdefghi-123","chatTitle":"Чат"}""")]
    public void LoadOrCreate_InvalidTelegramFile_BacksUpAndResetsSettings(string content)
    {
        using var temp = new TempDirectory();
        var paths = new TimeGuardPaths(temp.GetPath("data"));
        Directory.CreateDirectory(paths.DataDirectory);
        File.WriteAllText(paths.TelegramSettingsFilePath, content);

        var result = new TelegramSettingsStore(paths).LoadOrCreate();

        Assert.False(result.WasCreated);
        Assert.True(result.WasRecovered);
        Assert.Equal(TelegramSettings.CurrentVersion, result.Value.Version);
        Assert.Null(result.Value.Token);
        Assert.Null(result.Value.ChatId);
        var recovery = Assert.IsType<StorageRecovery>(result.Recovery);
        Assert.NotNull(recovery.BackupPath);
        Assert.True(File.Exists(recovery.BackupPath));
        Assert.Equal(content, File.ReadAllText(recovery.BackupPath!));
        Assert.True(recovery.DefaultPersisted);
        Assert.Matches(
            @"^telegram\.corrupt-\d{8}-\d{6}(-\d+)?\.json$",
            Path.GetFileName(recovery.BackupPath!));

        var reloaded = new TelegramSettingsStore(paths).LoadOrCreate();
        Assert.False(reloaded.WasRecovered);
        Assert.Null(reloaded.Value.Token);
    }

    private static bool HasUtf8Bom(byte[] bytes) =>
        bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
}
