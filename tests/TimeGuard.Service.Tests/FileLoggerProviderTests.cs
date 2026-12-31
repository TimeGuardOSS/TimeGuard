using Microsoft.Extensions.Logging;
using TimeGuard.Service.Logging;

namespace TimeGuard.Service.Tests;

public sealed class FileLoggerProviderTests
{
    [Fact]
    public void Provider_CreatesDirectoryAndWritesToDailyFile()
    {
        using var temp = new TempDirectory();
        var logsDirectory = temp.GetPath("logs");

        using (var provider = new FileLoggerProvider(logsDirectory))
        {
            Assert.True(Directory.Exists(logsDirectory));

            var logger = provider.CreateLogger("TimeGuard.Service.Tests");
            logger.LogInformation("Значение {Value}", 42);
        }

        var logFile = SingleLogFile(logsDirectory);
        var content = File.ReadAllText(logFile);
        Assert.Matches(
            @"^\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2}\.\d{3} [+-]\d{2}:\d{2} \[Information\]",
            content);
        Assert.Contains("TimeGuard.Service.Tests: Значение 42", content);
    }

    [Fact]
    public void Provider_RespectsMinimumLevel()
    {
        using var temp = new TempDirectory();
        var logsDirectory = temp.GetPath("logs");
        using (var provider = new FileLoggerProvider(logsDirectory, minLevel: LogLevel.Warning))
        {
            var logger = provider.CreateLogger("Категория");

            Assert.False(logger.IsEnabled(LogLevel.Information));
            Assert.True(logger.IsEnabled(LogLevel.Warning));
            Assert.False(logger.IsEnabled(LogLevel.None));

            logger.LogInformation("скрыто");
            logger.LogWarning("видно");
        }

        var content = File.ReadAllText(SingleLogFile(logsDirectory));
        Assert.DoesNotContain("скрыто", content);
        Assert.Contains("[Warning] Категория: видно", content);
    }

    [Fact]
    public void Provider_WritesExceptionDetails()
    {
        using var temp = new TempDirectory();
        var logsDirectory = temp.GetPath("logs");
        using (var provider = new FileLoggerProvider(logsDirectory))
        {
            var logger = provider.CreateLogger("Категория");

            logger.LogError(new InvalidOperationException("бум"), "Ошибка запуска");
        }

        var content = File.ReadAllText(SingleLogFile(logsDirectory));
        Assert.Contains("[Error] Категория: Ошибка запуска", content);
        Assert.Contains("System.InvalidOperationException: бум", content);
    }

    [Fact]
    public void Provider_AfterDispose_IgnoresWriteAndRejectsCreateLogger()
    {
        using var temp = new TempDirectory();
        var logsDirectory = temp.GetPath("logs");
        var provider = new FileLoggerProvider(logsDirectory);
        var logger = provider.CreateLogger("Категория");

        logger.LogInformation("до остановки");
        provider.Dispose();
        provider.Dispose();

        logger.LogWarning("после остановки");
        Assert.Throws<ObjectDisposedException>(() => provider.CreateLogger("Категория"));
    }

    [Fact]
    public void Provider_CleansLogsOlderThanRetention()
    {
        using var temp = new TempDirectory();
        var logsDirectory = temp.GetPath("logs");
        Directory.CreateDirectory(logsDirectory);
        var oldDate = DateOnly.FromDateTime(DateTime.Now).AddDays(-30);
        var oldFile = Path.Combine(logsDirectory, $"timeguard-{oldDate:yyyyMMdd}.log");
        File.WriteAllText(oldFile, "старый журнал");

        using var provider = new FileLoggerProvider(logsDirectory, retentionDays: 7);
        var logger = provider.CreateLogger("Категория");
        logger.LogInformation("новая запись");

        Assert.False(File.Exists(oldFile));
        Assert.Single(Directory.GetFiles(logsDirectory, "timeguard-*.log"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Constructor_RejectsBlankDirectory(string directory)
    {
        Assert.ThrowsAny<ArgumentException>(() => new FileLoggerProvider(directory));
    }

    private static string SingleLogFile(string logsDirectory) =>
        Assert.Single(Directory.GetFiles(logsDirectory, "timeguard-*.log"));
}
