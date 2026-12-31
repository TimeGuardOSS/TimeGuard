using System.Text;
using TimeGuard.Setup.Core.Installation;
using TimeGuard.Setup.Core.Logging;
using TimeGuard.Setup.Core.Security;

namespace TimeGuard.Setup.Tests;

public sealed class LoggingAndPinTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"tg-log-tests-{Guid.NewGuid():N}");

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_root))
            {
                Directory.Delete(_root, recursive: true);
            }
        }
        catch (IOException)
        {
        }
    }

    [Fact]
    public void LogFile_WritesUtf8Bom_AndLines()
    {
        var path = Path.Combine(_root, "install.log");
        using (var log = new SetupLogFile(path))
        {
            log.Info("Строка 1");
            log.Warn("Строка\nвторая");
            log.Error("Ошибка");
        }

        var bytes = File.ReadAllBytes(path);
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, bytes[..3]);
        var text = Encoding.UTF8.GetString(bytes);
        Assert.Contains("[INFO] Строка 1", text);
        Assert.Contains("[WARN] Строка", text);
        Assert.Contains("[ERROR] Ошибка", text);
        Assert.Contains("вторая", text);
    }

    [Fact]
    public void LogFactory_NamesFileByKind_AndFallsBackToNextDirectory()
    {
        Directory.CreateDirectory(_root);
        var blocked = Path.Combine(_root, "blocked");
        File.WriteAllText(blocked, "not a directory");
        var fallback = Path.Combine(_root, "logs");
        var factory = new FileSetupLogFactory([blocked, fallback]);

        using var session = factory.Create(SetupLogKind.Uninstall);

        Assert.StartsWith("uninstall-", Path.GetFileName(session.FilePath));
        Assert.EndsWith(".log", session.FilePath);
        Assert.Equal(fallback, Path.GetDirectoryName(session.FilePath));
        session.Log.Info("тест");
        Assert.True(File.Exists(session.FilePath));
    }

    [Fact]
    public void PinPolicy_ValidatesDigitsAndConfirmation()
    {
        Assert.True(PinSetupPolicy.Validate("1234").IsValid);
        Assert.True(PinSetupPolicy.Validate("12345678").IsValid);
        Assert.False(PinSetupPolicy.Validate(null).IsValid);
        Assert.False(PinSetupPolicy.Validate("123").IsValid);
        Assert.False(PinSetupPolicy.Validate("123456789").IsValid);
        Assert.False(PinSetupPolicy.Validate("12a4").IsValid);
        Assert.False(PinSetupPolicy.Validate("12 4").IsValid);

        Assert.True(PinSetupPolicy.ValidateWithConfirmation("1234", "1234").IsValid);
        Assert.False(PinSetupPolicy.ValidateWithConfirmation("1234", "1235").IsValid);
    }

    [Fact]
    public void PinFileInspector_DetectsPinObjectOnly()
    {
        var dataDir = Path.Combine(_root, "data");
        Directory.CreateDirectory(dataDir);
        var path = Path.Combine(dataDir, "pin.json");

        Assert.False(PinFileInspector.IsPinSet(path));

        File.WriteAllText(path, "{\"pin\":null}");
        Assert.False(PinFileInspector.IsPinSet(path));

        File.WriteAllText(path, "{\"pin\":{\"algorithm\":\"PBKDF2\"}}");
        Assert.True(PinFileInspector.IsPinSet(path));

        File.WriteAllText(path, "{not json");
        Assert.False(PinFileInspector.IsPinSet(path));
    }

    [Fact]
    public async Task PinSetup_RetriesRetryableFailures_UntilSuccess()
    {
        var log = new FakeLog();
        var setter = new FakePinSetter(
            PinSetupResult.Failed("канал недоступен", retryable: true),
            PinSetupResult.Failed("канал недоступен", retryable: true),
            PinSetupResult.Success());
        var delays = 0;
        var service = new PinSetupService(
            maxAttempts: 5,
            retryDelay: TimeSpan.FromMilliseconds(1),
            delay: (_, _) =>
            {
                delays++;
                return Task.CompletedTask;
            });

        var result = await service.SetInitialPinAsync(setter, "2468", log);

        Assert.True(result.Succeeded);
        Assert.Equal(3, setter.Calls);
        Assert.Equal(2, delays);
        Assert.DoesNotContain("2468", log.AllText);
    }

    [Fact]
    public async Task PinSetup_StopsOnNonRetryableFailure_AndInvalidPin()
    {
        var log = new FakeLog();
        var setter = new FakePinSetter(PinSetupResult.Failed("Доступ запрещён"));
        var service = new PinSetupService(maxAttempts: 5, delay: (_, _) => Task.CompletedTask);

        var rejected = await service.SetInitialPinAsync(setter, "2468", log);
        Assert.False(rejected.Succeeded);
        Assert.Equal(1, setter.Calls);

        var invalid = await service.SetInitialPinAsync(new FakePinSetter(), "12", log);
        Assert.False(invalid.Succeeded);
    }

    [Fact]
    public async Task PinSetup_ReportsFailureAfterMaxAttempts_WithoutPinInLog()
    {
        var log = new FakeLog();
        var setter = new FakePinSetter(Enumerable.Range(0, 4)
            .Select(_ => PinSetupResult.Failed("канал недоступен", retryable: true))
            .ToArray());
        var service = new PinSetupService(maxAttempts: 3, delay: (_, _) => Task.CompletedTask);

        var result = await service.SetInitialPinAsync(setter, "13579", log);

        Assert.False(result.Succeeded);
        Assert.Equal(3, setter.Calls);
        Assert.Contains("3", result.Message);
        Assert.DoesNotContain("13579", log.AllText);
    }

    [Fact]
    public void CleanupScriptBuilder_GeneratesParamBlockAndCleanupLogic()
    {
        var script = CleanupScriptBuilder.Build();

        Assert.StartsWith("param(", script);
        Assert.Contains("$ProcessId", script);
        Assert.Contains("Remove-Item -LiteralPath $Directory -Recurse -Force", script);
        Assert.Contains("$PSCommandPath", script);
        Assert.Contains("UTF8Encoding", script);
    }

    [Fact]
    public void Arguments_ParseInstallerAndUninstaller()
    {
        Assert.True(InstallerArguments.Parse([]).Value is { Quiet: false, DesktopShortcut: false });
        Assert.True(InstallerArguments.Parse(["--quiet", "--desktop-shortcut"]).Value is { Quiet: true, DesktopShortcut: true });
        Assert.False(InstallerArguments.Parse(["--pin", "1234"]).Succeeded);

        Assert.True(UninstallerArguments.Parse(["--quiet", "--remove-data"]).Value is { Quiet: true, RemoveData: true });
        Assert.True(UninstallerArguments.Parse(["--quiet", "--keep-data"]).Value is { Quiet: true, KeepData: true });
        Assert.False(UninstallerArguments.Parse(["--quiet"]).Succeeded);
        Assert.False(UninstallerArguments.Parse(["--keep-data", "--remove-data"]).Succeeded);
        Assert.False(UninstallerArguments.Parse(["--bogus"]).Succeeded);
    }
}
