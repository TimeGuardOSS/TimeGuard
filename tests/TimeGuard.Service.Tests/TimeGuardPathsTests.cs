using TimeGuard.Service.Paths;

namespace TimeGuard.Service.Tests;

public sealed class TimeGuardPathsTests
{
    [Fact]
    public void Constructor_NormalizesDataDirectoryAndBuildsLogsSubdirectory()
    {
        using var temp = new TempDirectory();
        var paths = new TimeGuardPaths(temp.GetPath("data", ".", "nested"));
        var expectedData = Path.GetFullPath(temp.GetPath("data", "nested"));

        Assert.Equal(expectedData, paths.DataDirectory);
        Assert.Equal(Path.Combine(expectedData, "logs"), paths.LogsDirectory);
        Assert.Equal(Path.Combine(expectedData, "settings.json"), paths.SettingsFilePath);
        Assert.Equal(Path.Combine(expectedData, "state.json"), paths.StateFilePath);
        Assert.Equal(Path.Combine(expectedData, "pin.json"), paths.PinFilePath);
        Assert.Equal(Path.Combine(expectedData, "telegram.json"), paths.TelegramSettingsFilePath);
        Assert.Equal(Path.Combine(expectedData, "telegram-notifications.json"), paths.TelegramNotificationStateFilePath);
        Assert.Equal(Path.Combine(expectedData, "extra-time-requests.json"), paths.ExtraTimeRequestsFilePath);
        Assert.Equal(Path.Combine(expectedData, "update-state.json"), paths.UpdateStateFilePath);
        Assert.Equal("update-state.json", TimeGuardPaths.UpdateStateFileName);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Constructor_RejectsBlankDirectory(string directory)
    {
        Assert.ThrowsAny<ArgumentException>(() => new TimeGuardPaths(directory));
    }

    [Fact]
    public void CreateDefault_UsesCommonApplicationDataAndTimeGuardFolder()
    {
        var paths = TimeGuardPaths.CreateDefault();

        Assert.Equal("TimeGuard", Path.GetFileName(paths.DataDirectory));
        Assert.Equal("logs", Path.GetFileName(paths.LogsDirectory));
        Assert.Equal(paths.DataDirectory, Path.GetDirectoryName(paths.LogsDirectory));
        Assert.Equal("settings.json", Path.GetFileName(paths.SettingsFilePath));
        Assert.Equal("state.json", Path.GetFileName(paths.StateFilePath));
        Assert.Equal("pin.json", Path.GetFileName(paths.PinFilePath));
        Assert.Equal("telegram.json", Path.GetFileName(paths.TelegramSettingsFilePath));
        Assert.Equal("telegram-notifications.json", Path.GetFileName(paths.TelegramNotificationStateFilePath));
        Assert.Equal("extra-time-requests.json", Path.GetFileName(paths.ExtraTimeRequestsFilePath));
        Assert.Equal("update-state.json", Path.GetFileName(paths.UpdateStateFilePath));
        Assert.Equal(paths.DataDirectory, Path.GetDirectoryName(paths.SettingsFilePath));
        Assert.Equal(paths.DataDirectory, Path.GetDirectoryName(paths.StateFilePath));
        Assert.Equal(paths.DataDirectory, Path.GetDirectoryName(paths.PinFilePath));
        Assert.Equal(paths.DataDirectory, Path.GetDirectoryName(paths.TelegramSettingsFilePath));
        Assert.Equal(paths.DataDirectory, Path.GetDirectoryName(paths.TelegramNotificationStateFilePath));
        Assert.Equal(paths.DataDirectory, Path.GetDirectoryName(paths.ExtraTimeRequestsFilePath));
        Assert.Equal(paths.DataDirectory, Path.GetDirectoryName(paths.UpdateStateFilePath));
    }
}
