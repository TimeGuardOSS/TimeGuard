using Microsoft.Extensions.Logging.Abstractions;
using TimeGuard.Service.Paths;
using TimeGuard.Service.Security;
using TimeGuard.Service.Storage;

namespace TimeGuard.Service.Tests.Storage;

public sealed class PinStoreTests
{
    [Fact]
    public void LoadOrCreate_CreatesEmptyPinFileWithoutBom()
    {
        using var temp = new TempDirectory();
        var paths = new TimeGuardPaths(temp.GetPath("data"));
        var store = new PinStore(paths);

        var result = store.LoadOrCreate();

        Assert.True(result.WasCreated);
        Assert.True(File.Exists(paths.PinFilePath));
        Assert.Null(result.Value.Pin);
        Assert.Equal(0, result.Value.FailedAttempts);
        Assert.Equal(PinData.CurrentVersion, result.Value.Version);
        Assert.False(HasUtf8Bom(File.ReadAllBytes(paths.PinFilePath)));
    }

    [Fact]
    public void SaveThenLoad_RoundTripsPbkdf2CredentialAndAttemptState()
    {
        using var temp = new TempDirectory();
        var paths = new TimeGuardPaths(temp.GetPath("data"));
        var store = new PinStore(paths);
        var storeDirection = store.LoadOrCreate();
        var lockedUntil = new DateTimeOffset(2026, 12, 25, 11, 0, 0, TimeSpan.Zero);
        var data = new PinData
        {
            Version = PinData.CurrentVersion,
            Pin = new PinCredential
            {
                Algorithm = "PBKDF2-HMAC-SHA256",
                Iterations = PinOptions.MinSupportedIterations,
                Salt = Convert.ToBase64String(new byte[16]),
                Hash = Convert.ToBase64String(new byte[32]),
            },
            FailedAttempts = 2,
            LockedUntilUtc = lockedUntil,
        };

        store.Save(data);
        var reloaded = new PinStore(paths).LoadOrCreate();

        Assert.False(reloaded.WasCreated);
        Assert.NotNull(reloaded.Value.Pin);
        Assert.Equal("PBKDF2-HMAC-SHA256", reloaded.Value.Pin!.Algorithm);
        Assert.Equal(PinOptions.MinSupportedIterations, reloaded.Value.Pin.Iterations);
        Assert.Equal(data.Pin.Salt, reloaded.Value.Pin.Salt);
        Assert.Equal(data.Pin.Hash, reloaded.Value.Pin.Hash);
        Assert.Equal(2, reloaded.Value.FailedAttempts);
        Assert.Equal(lockedUntil, reloaded.Value.LockedUntilUtc);
    }

    [Fact]
    public void Save_InvalidData_DoesNotOverwriteExistingFile()
    {
        using var temp = new TempDirectory();
        var paths = new TimeGuardPaths(temp.GetPath("data"));
        var store = new PinStore(paths);
        store.LoadOrCreate();
        var before = File.ReadAllText(paths.PinFilePath);

        var invalid = new PinData
        {
            Pin = new PinCredential
            {
                Algorithm = "MD5",
                Iterations = 1,
                Salt = "bad",
                Hash = "bad",
            },
        };

        Assert.Throws<InvalidDataException>(() => store.Save(invalid));
        Assert.Equal(before, File.ReadAllText(paths.PinFilePath));
    }

    [Theory]
    [InlineData("{ broken")]
    [InlineData("""{"version":2}""")]
    [InlineData("""{"pin":{"algorithm":"MD5","iterations":10000,"salt":"AAAAAAAAAAAAAAAAAAAAAA==","hash":"AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA="}}""")]
    [InlineData("""{"pin":{"algorithm":"PBKDF2-HMAC-SHA256","iterations":1,"salt":"AAAAAAAAAAAAAAAAAAAAAA==","hash":"AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA="}}""")]
    [InlineData("""{"pin":{"algorithm":"PBKDF2-HMAC-SHA256","iterations":10000,"salt":"not-base64","hash":"AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA="}}""")]
    [InlineData("""{"failedAttempts":2}""")]
    [InlineData("""{"failedAttempts":-1}""")]
    public void LoadOrCreate_InvalidPinFile_BacksUpAndResetsPin(string content)
    {
        using var temp = new TempDirectory();
        var paths = new TimeGuardPaths(temp.GetPath("data"));
        Directory.CreateDirectory(paths.DataDirectory);
        File.WriteAllText(paths.PinFilePath, content);

        var result = new PinStore(paths).LoadOrCreate();

        Assert.False(result.WasCreated);
        Assert.True(result.WasRecovered);
        Assert.Null(result.Value.Pin);
        Assert.Equal(0, result.Value.FailedAttempts);
        Assert.Null(result.Value.LockedUntilUtc);
        var recovery = Assert.IsType<StorageRecovery>(result.Recovery);
        Assert.NotNull(recovery.BackupPath);
        Assert.True(File.Exists(recovery.BackupPath));
        Assert.Equal(content, File.ReadAllText(recovery.BackupPath!));
        Assert.True(recovery.DefaultPersisted);
        Assert.Matches(
            @"^pin\.corrupt-\d{8}-\d{6}(-\d+)?\.json$",
            Path.GetFileName(recovery.BackupPath!));

        var reloaded = new PinStore(paths).LoadOrCreate();
        Assert.False(reloaded.WasRecovered);
        Assert.Null(reloaded.Value.Pin);
    }

    [Fact]
    public void PinService_SetPin_PersistsOnlyHashSaltAndIterationsInFile()
    {
        using var temp = new TempDirectory();
        var paths = new TimeGuardPaths(temp.GetPath("data"));
        var store = new PinStore(paths);
        var initial = store.LoadOrCreate();
        var service = new PinService(
            store,
            TimeProvider.System,
            new PinOptions { Iterations = PinOptions.MinSupportedIterations },
            NullLogger<PinService>.Instance);
        service.Initialize(initial.Value);

        Assert.True(service.ChangePin(null, "918273").Succeeded);

        var json = File.ReadAllText(paths.PinFilePath);
        using var document = System.Text.Json.JsonDocument.Parse(json);
        var pin = document.RootElement.GetProperty("pin");
        Assert.Equal("PBKDF2-HMAC-SHA256", pin.GetProperty("algorithm").GetString());
        Assert.Equal(PinOptions.MinSupportedIterations, pin.GetProperty("iterations").GetInt32());
        Assert.NotEqual("918273", pin.GetProperty("salt").GetString());
        Assert.NotEqual("918273", pin.GetProperty("hash").GetString());
        Assert.DoesNotContain("918273", pin.EnumerateObject().Select(item => item.Value.ToString()));

        var restarted = new PinService(
            new PinStore(paths),
            TimeProvider.System,
            new PinOptions { Iterations = PinOptions.MinSupportedIterations },
            NullLogger<PinService>.Instance);
        restarted.Initialize(new PinStore(paths).LoadOrCreate().Value);
        Assert.True(restarted.IsPinSet);
        Assert.True(restarted.Verify("918273").Succeeded);
    }

    private static bool HasUtf8Bom(byte[] bytes) =>
        bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
}
