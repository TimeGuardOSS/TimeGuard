using TimeGuard.Service.Logging;

namespace TimeGuard.Service.Tests;

public sealed class LogFileWriterTests
{
    [Fact]
    public void Write_CreatesDirectoryAndDailyFile()
    {
        using var temp = new TempDirectory();
        var logsDirectory = temp.GetPath("logs");
        var timestamp = new DateTimeOffset(2026, 12, 25, 10, 30, 0, TimeSpan.FromHours(3));
        var expectedFile = Path.Combine(logsDirectory, "timeguard-20261225.log");

        using (var writer = new LogFileWriter(logsDirectory))
        {
            Assert.Equal(expectedFile, writer.GetFilePath(timestamp));
            writer.Write(timestamp, "первая строка");
        }

        Assert.True(Directory.Exists(logsDirectory));
        Assert.Equal("первая строка" + Environment.NewLine, File.ReadAllText(expectedFile));
    }

    [Fact]
    public void Write_AppendsToExistingDailyFile()
    {
        using var temp = new TempDirectory();
        var logsDirectory = temp.GetPath("logs");
        var timestamp = new DateTimeOffset(2026, 12, 25, 10, 30, 0, TimeSpan.FromHours(3));
        var expectedFile = Path.Combine(logsDirectory, "timeguard-20261225.log");

        using (var first = new LogFileWriter(logsDirectory))
        {
            first.Write(timestamp, "раз");
        }

        using (var second = new LogFileWriter(logsDirectory))
        {
            second.Write(timestamp, "два");
        }

        Assert.Equal(
            new[] { "раз", "два" },
            File.ReadAllLines(expectedFile));
    }

    [Fact]
    public void Write_UsesUtf8BomAtStartAndDoesNotDuplicateItOnReopen()
    {
        using var temp = new TempDirectory();
        var logsDirectory = temp.GetPath("logs");
        var timestamp = new DateTimeOffset(2026, 12, 25, 10, 30, 0, TimeSpan.FromHours(3));
        var expectedFile = Path.Combine(logsDirectory, "timeguard-20261225.log");

        using (var first = new LogFileWriter(logsDirectory))
        {
            first.Write(timestamp, "раз");
        }

        using (var second = new LogFileWriter(logsDirectory))
        {
            second.Write(timestamp, "два");
        }

        var bytes = File.ReadAllBytes(expectedFile);
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, bytes.Take(3).ToArray());
        Assert.Equal("раз" + Environment.NewLine + "два" + Environment.NewLine, File.ReadAllText(expectedFile));
    }

    [Fact]
    public void Write_SwitchesFilesWhenDateChangesAndUsesPrefix()
    {
        using var temp = new TempDirectory();
        var logsDirectory = temp.GetPath("logs");
        var dayOne = new DateTimeOffset(2026, 12, 25, 23, 59, 59, TimeSpan.Zero);
        var dayTwo = new DateTimeOffset(2026, 12, 26, 0, 0, 1, TimeSpan.Zero);

        using (var writer = new LogFileWriter(logsDirectory, "svc"))
        {
            writer.Write(dayOne, "день 1");
            writer.Write(dayTwo, "день 2");
        }

        Assert.Equal(
            new[] { "день 1" },
            File.ReadAllLines(Path.Combine(logsDirectory, "svc-20261225.log")));
        Assert.Equal(
            new[] { "день 2" },
            File.ReadAllLines(Path.Combine(logsDirectory, "svc-20261226.log")));
    }

    [Fact]
    public void Write_BuffersLinesAndFlushesAfterInterval()
    {
        using var temp = new TempDirectory();
        var logsDirectory = temp.GetPath("logs");
        var timestamp = new DateTimeOffset(2026, 12, 25, 10, 0, 0, TimeSpan.Zero);

        using var writer = new LogFileWriter(logsDirectory, flushInterval: TimeSpan.FromSeconds(2));
        writer.Write(timestamp, "первая");
        writer.Write(timestamp.AddSeconds(1), "вторая");

        var file = writer.GetFilePath(timestamp);
        Assert.Contains("первая", ReadAllTextShared(file));
        Assert.DoesNotContain("вторая", ReadAllTextShared(file));

        writer.Write(timestamp.AddSeconds(2), "третья");

        var content = ReadAllTextShared(file);
        Assert.Contains("вторая", content);
        Assert.Contains("третья", content);
    }

    private static string ReadAllTextShared(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    [Fact]
    public void Cleanup_DeletesLogsOlderThanRetention()
    {
        using var temp = new TempDirectory();
        var logsDirectory = temp.GetPath("logs");
        Directory.CreateDirectory(logsDirectory);
        var timestamp = new DateTimeOffset(2026, 12, 25, 10, 0, 0, TimeSpan.Zero);
        var oldFile = Path.Combine(logsDirectory, "timeguard-20261210.log");
        var borderlineFile = Path.Combine(logsDirectory, "timeguard-20261211.log");
        var foreignFile = Path.Combine(logsDirectory, "other-20261210.log");
        File.WriteAllText(oldFile, "старый");
        File.WriteAllText(borderlineFile, "на границе");
        File.WriteAllText(foreignFile, "чужой");

        using (var writer = new LogFileWriter(logsDirectory, retentionDays: 14))
        {
            writer.Write(timestamp, "новая строка");
        }

        Assert.False(File.Exists(oldFile));
        Assert.True(File.Exists(borderlineFile));
        Assert.True(File.Exists(foreignFile));
        Assert.True(File.Exists(Path.Combine(logsDirectory, "timeguard-20261225.log")));
    }

    [Fact]
    public void Cleanup_DeletesOldestLogsWhenTotalSizeExceedsLimit()
    {
        using var temp = new TempDirectory();
        var logsDirectory = temp.GetPath("logs");
        Directory.CreateDirectory(logsDirectory);
        var timestamp = new DateTimeOffset(2026, 12, 25, 10, 0, 0, TimeSpan.Zero);
        var oldest = Path.Combine(logsDirectory, "timeguard-20261222.log");
        var middle = Path.Combine(logsDirectory, "timeguard-20261223.log");
        var newest = Path.Combine(logsDirectory, "timeguard-20261224.log");
        File.WriteAllBytes(oldest, new byte[100]);
        File.WriteAllBytes(middle, new byte[100]);
        File.WriteAllBytes(newest, new byte[100]);

        using (var writer = new LogFileWriter(
                   logsDirectory,
                   retentionDays: 14,
                   maxTotalBytes: 250))
        {
            writer.Write(timestamp, "новая строка");
        }

        Assert.False(File.Exists(oldest));
        Assert.True(File.Exists(middle));
        Assert.True(File.Exists(newest));
    }

    [Theory]
    [InlineData(0, 14, 1000)]
    [InlineData(1000, 0, 1000)]
    [InlineData(1000, 14, 0)]
    public void Constructor_RejectsNonPositiveLimits(int flushMs, int retentionDays, long maxBytes)
    {
        using var temp = new TempDirectory();
        Assert.Throws<ArgumentOutOfRangeException>(() => new LogFileWriter(
            temp.GetPath("logs"),
            flushInterval: TimeSpan.FromMilliseconds(flushMs),
            retentionDays: retentionDays,
            maxTotalBytes: maxBytes));
    }

    [Fact]
    public async Task Write_IsThreadSafe()
    {
        using var temp = new TempDirectory();
        var logsDirectory = temp.GetPath("logs");
        var timestamp = new DateTimeOffset(2026, 12, 25, 12, 0, 0, TimeSpan.Zero);
        const int workerCount = 8;
        const int linesPerWorker = 50;

        using (var writer = new LogFileWriter(logsDirectory))
        {
            var tasks = Enumerable.Range(0, workerCount)
                .Select(worker => Task.Run(() =>
                {
                    for (var line = 0; line < linesPerWorker; line++)
                    {
                        writer.Write(timestamp, $"строка-{worker}-{line}");
                    }
                }))
                .ToArray();

            await Task.WhenAll(tasks);
        }

        var written = File.ReadAllLines(Path.Combine(logsDirectory, "timeguard-20261225.log"));
        Assert.Equal(workerCount * linesPerWorker, written.Length);
        Assert.Equal(workerCount * linesPerWorker, written.Distinct().Count());
    }

    [Fact]
    public void Write_AfterDispose_ThrowsObjectDisposedException()
    {
        using var temp = new TempDirectory();
        var writer = new LogFileWriter(temp.GetPath("logs"));
        writer.Dispose();

        Assert.Throws<ObjectDisposedException>(() => writer.Write(DateTimeOffset.Now, "строка"));
    }

    [Theory]
    [InlineData("", "timeguard")]
    [InlineData("   ", "timeguard")]
    [InlineData("/tmp/logs", "")]
    [InlineData("/tmp/logs", "   ")]
    public void Constructor_RejectsBlankArguments(string directory, string prefix)
    {
        Assert.ThrowsAny<ArgumentException>(() => new LogFileWriter(directory, prefix));
    }
}
