using System.Text.Json;
using TimeGuard.Service.Storage;

namespace TimeGuard.Service.Tests.Storage;

public sealed class JsonFileStoreTests
{
    private sealed class Payload
    {
        public int Value { get; set; }
    }

    private static JsonFileStore<Payload> CreateStore(string filePath) =>
        new(
            filePath,
            payload => JsonSerializer.Serialize(Validate(payload)),
            json =>
            {
                var payload = JsonSerializer.Deserialize<Payload>(json)
                              ?? throw new InvalidDataException("Пустой JSON.");
                return Validate(payload);
            });

    private static Payload Validate(Payload payload)
    {
        if (payload.Value < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(Payload.Value), payload.Value, "Отрицательное значение.");
        }

        return payload;
    }

    [Fact]
    public void LoadOrCreate_CreatesDefaultWhenMissing_ThenLoadsSavedValue()
    {
        using var temp = new TempDirectory();
        var path = temp.GetPath("data", "payload.json");
        var store = CreateStore(path);

        var created = store.LoadOrCreate(() => new Payload { Value = 1 });
        store.Save(new Payload { Value = 42 });
        var loaded = store.LoadOrCreate(() => new Payload { Value = 1 });

        Assert.True(created.WasCreated);
        Assert.False(created.WasRecovered);
        Assert.Equal(1, created.Value.Value);
        Assert.False(loaded.WasCreated);
        Assert.False(loaded.WasRecovered);
        Assert.Equal(42, loaded.Value.Value);
    }

    [Fact]
    public void LoadOrCreate_CorruptJson_BacksUpFileAndReturnsDefault()
    {
        using var temp = new TempDirectory();
        var path = temp.GetPath("payload.json");
        const string corrupt = "{ not-json";
        Directory.CreateDirectory(temp.Root);
        File.WriteAllText(path, corrupt);
        var store = CreateStore(path);

        var result = store.LoadOrCreate(() => new Payload { Value = 7 });

        Assert.False(result.WasCreated);
        Assert.True(result.WasRecovered);
        Assert.Equal(7, result.Value.Value);
        var recovery = Assert.IsType<StorageRecovery>(result.Recovery);
        Assert.Equal(path, recovery.FilePath);
        Assert.NotNull(recovery.BackupPath);
        Assert.True(File.Exists(recovery.BackupPath));
        Assert.Equal(corrupt, File.ReadAllText(recovery.BackupPath!));
        Assert.IsType<JsonException>(recovery.Error);
        Assert.True(recovery.DefaultPersisted);
        Assert.Null(recovery.PersistError);

        var reloaded = store.LoadOrCreate(() => new Payload { Value = -1 });
        Assert.False(reloaded.WasRecovered);
        Assert.Equal(7, reloaded.Value.Value);
    }

    [Fact]
    public void LoadOrCreate_InvalidValue_BacksUpFileAndReturnsDefault()
    {
        using var temp = new TempDirectory();
        var path = temp.GetPath("payload.json");
        Directory.CreateDirectory(temp.Root);
        File.WriteAllText(path, "{\"Value\":-5}");
        var store = CreateStore(path);

        var result = store.LoadOrCreate(() => new Payload { Value = 3 });

        Assert.True(result.WasRecovered);
        Assert.Equal(3, result.Value.Value);
        var recovery = Assert.IsType<StorageRecovery>(result.Recovery);
        Assert.NotNull(recovery.BackupPath);
        Assert.True(File.Exists(recovery.BackupPath));
        Assert.IsType<ArgumentOutOfRangeException>(recovery.Error);
        Assert.True(recovery.DefaultPersisted);
    }

    [Fact]
    public void LoadOrCreate_RepeatedCorruption_CreatesUniqueBackups()
    {
        using var temp = new TempDirectory();
        var path = temp.GetPath("payload.json");
        Directory.CreateDirectory(temp.Root);
        File.WriteAllText(path, "{ broken");
        var store = CreateStore(path);

        var first = store.LoadOrCreate(() => new Payload { Value = 1 });
        File.WriteAllText(path, "{ broken again");
        var second = store.LoadOrCreate(() => new Payload { Value = 2 });

        var firstBackup = Assert.IsType<string>(first.Recovery?.BackupPath);
        var secondBackup = Assert.IsType<string>(second.Recovery?.BackupPath);
        Assert.NotEqual(firstBackup, secondBackup);
        Assert.True(File.Exists(firstBackup));
        Assert.True(File.Exists(secondBackup));
        Assert.Equal("{ broken", File.ReadAllText(firstBackup));
        Assert.Equal("{ broken again", File.ReadAllText(secondBackup));
        Assert.Equal(2, second.Value.Value);
    }

    [Fact]
    public void LoadOrCreate_WhenFileCannotBeWrittenOnCreate_ReturnsDefaultInMemoryAndRecordsFailure()
    {
        using var temp = new TempDirectory();
        var blocker = temp.GetPath("blocker");
        Directory.CreateDirectory(temp.Root);
        File.WriteAllText(blocker, "not a directory");
        var path = Path.Combine(blocker, "payload.json");
        var store = CreateStore(path);

        var result = store.LoadOrCreate(() => new Payload { Value = 9 });

        Assert.True(result.WasCreated);
        Assert.True(result.WasRecovered);
        Assert.Equal(9, result.Value.Value);
        var recovery = Assert.IsType<StorageRecovery>(result.Recovery);
        Assert.Null(recovery.BackupPath);
        Assert.False(recovery.DefaultPersisted);
        Assert.NotNull(recovery.PersistError);
        Assert.True(recovery.Error is IOException or UnauthorizedAccessException);
        Assert.True(recovery.PersistError is IOException or UnauthorizedAccessException);
    }

    [Fact]
    public void LoadOrCreate_WhenExistingFileIsLocked_ReturnsDefaultAndRecordsReadFailure()
    {
        if (!OperatingSystem.IsWindows())
        {
            // Блокировку с FileShare.None на Linux файловая система не прерывает.
            return;
        }

        using var temp = new TempDirectory();
        var path = temp.GetPath("payload.json");
        Directory.CreateDirectory(temp.Root);
        const string original = "{\"Value\":5}";
        File.WriteAllText(path, original);
        var store = CreateStore(path);

        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var result = store.LoadOrCreate(() => new Payload { Value = 11 });

            Assert.False(result.WasCreated);
            Assert.True(result.WasRecovered);
            Assert.Equal(11, result.Value.Value);
            var recovery = Assert.IsType<StorageRecovery>(result.Recovery);
            Assert.Null(recovery.BackupPath);
            Assert.False(recovery.DefaultPersisted);
            Assert.Null(recovery.PersistError);
            Assert.True(recovery.Error is IOException or UnauthorizedAccessException);
        }

        Assert.Equal(original, File.ReadAllText(path));
    }

    [Fact]
    public void Save_WhenValidationFails_DoesNotModifyExistingFile()
    {
        using var temp = new TempDirectory();
        var path = temp.GetPath("payload.json");
        var store = CreateStore(path);
        store.Save(new Payload { Value = 7 });
        var original = File.ReadAllText(path);

        Assert.Throws<ArgumentOutOfRangeException>(() => store.Save(new Payload { Value = -1 }));

        Assert.Equal(original, File.ReadAllText(path));
        Assert.Empty(FindTempFiles(temp.Root));
    }

    [Fact]
    public async Task Save_ConcurrentThreads_ProducesValidFileWithoutTempFiles()
    {
        using var temp = new TempDirectory();
        var path = temp.GetPath("payload.json");
        var store = CreateStore(path);
        store.Save(new Payload { Value = 0 });

        var tasks = Enumerable.Range(0, 16).Select(index => Task.Run(() =>
        {
            for (var iteration = 0; iteration < 10; iteration++)
            {
                store.Save(new Payload { Value = index * 100 + iteration });
            }
        }));

        await Task.WhenAll(tasks);

        var loaded = store.LoadOrCreate(() => new Payload { Value = -1 });
        Assert.False(loaded.WasCreated);
        Assert.False(loaded.WasRecovered);
        Assert.InRange(loaded.Value.Value, 0, 15 * 100 + 9);
        Assert.Empty(FindTempFiles(temp.Root));
    }

    private static string[] FindTempFiles(string directory) =>
        Directory.GetFiles(directory, "*", SearchOption.AllDirectories)
            .Where(path => path.EndsWith(".tmp", StringComparison.Ordinal))
            .ToArray();
}
