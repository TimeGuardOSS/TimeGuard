using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using TimeGuard.Setup.Core.Installation;
using TimeGuard.Setup.Core.Logging;

namespace TimeGuard.Setup.Tests;

internal sealed class FakeLog : ISetupLog
{
    public string? FilePath { get; set; } = "/tmp/test-install.log";

    public List<(SetupLogLevel Level, string Message)> Entries { get; } = [];

    public string AllText => string.Join('\n', Entries.Select(e => $"[{e.Level}] {e.Message}"));

    public void Write(SetupLogLevel level, string message) => Entries.Add((level, message));
}

internal sealed class FakePayloadSource : IPayloadSource
{
    private readonly byte[] _bytes;

    public FakePayloadSource(byte[] bytes)
    {
        _bytes = bytes;
    }

    public Stream OpenPayload() => new MemoryStream(_bytes, writable: false);
}

internal sealed class FakeServiceManager : IServiceManager
{
    public bool ServiceExists { get; set; }
    public bool FailRegister { get; set; }
    public bool FailStart { get; set; }
    public bool FailStop { get; set; }
    public ServiceRegistration? LastRegistration { get; private set; }
    public List<string> Calls { get; } = [];

    public bool Exists() => ServiceExists;

    public Task RegisterAsync(ServiceRegistration registration, ISetupLog log, CancellationToken cancellationToken = default)
    {
        Calls.Add("register");
        if (FailRegister)
        {
            throw new SetupOperationException("Не удалось зарегистрировать службу (fake).");
        }

        LastRegistration = registration;
        ServiceExists = true;
        return Task.CompletedTask;
    }

    public Task StartAsync(TimeSpan timeout, ISetupLog log, CancellationToken cancellationToken = default)
    {
        Calls.Add($"start:{timeout.TotalSeconds}");
        if (FailStart)
        {
            throw new SetupOperationException("Служба не запустилась (fake).");
        }

        return Task.CompletedTask;
    }

    public Task StopAsync(TimeSpan timeout, ISetupLog log, CancellationToken cancellationToken = default)
    {
        Calls.Add($"stop:{timeout.TotalSeconds}");
        if (FailStop)
        {
            throw new SetupOperationException("Служба не остановилась (fake).");
        }

        return Task.CompletedTask;
    }

    public Task DeleteAsync(TimeSpan timeout, ISetupLog log, CancellationToken cancellationToken = default)
    {
        Calls.Add($"delete:{timeout.TotalSeconds}");
        ServiceExists = false;
        return Task.CompletedTask;
    }
}

internal sealed class FakeSystemIntegration : ISystemIntegration
{
    public string? RegisteredVersion { get; set; }
    public List<string> AclDirectories { get; } = [];
    public List<ShortcutDefinition> Shortcuts { get; } = [];
    public List<string> DeletedShortcuts { get; } = [];
    public List<UninstallRegistrationInfo> UninstallInfo { get; } = [];
    public int UnregisterCalls { get; private set; }
    public List<string> StoppedAgentDirectories { get; } = [];
    public List<string> ScheduledDeletions { get; } = [];

    public Task ApplyInstallAclAsync(string installDirectory, ISetupLog log, CancellationToken cancellationToken = default)
    {
        AclDirectories.Add(installDirectory);
        return Task.CompletedTask;
    }

    public Task CreateShortcutAsync(ShortcutDefinition shortcut, ISetupLog log, CancellationToken cancellationToken = default)
    {
        Shortcuts.Add(shortcut);
        return Task.CompletedTask;
    }

    public void DeleteShortcut(string shortcutPath, ISetupLog log)
    {
        DeletedShortcuts.Add(shortcutPath);
        Shortcuts.RemoveAll(s => s.ShortcutPath == shortcutPath);
    }

    public Task RegisterUninstallAsync(UninstallRegistrationInfo info, ISetupLog log, CancellationToken cancellationToken = default)
    {
        UninstallInfo.Add(info);
        RegisteredVersion = info.DisplayVersion;
        return Task.CompletedTask;
    }

    public Task UnregisterUninstallAsync(ISetupLog log, CancellationToken cancellationToken = default)
    {
        UnregisterCalls++;
        RegisteredVersion = null;
        return Task.CompletedTask;
    }

    public string? GetRegisteredVersion() => RegisteredVersion;

    public Task StopAgentProcessesAsync(string installDirectory, ISetupLog log, CancellationToken cancellationToken = default)
    {
        StoppedAgentDirectories.Add(installDirectory);
        return Task.CompletedTask;
    }

    public void ScheduleInstallDirectoryDeletion(string installDirectory, ISetupLog log)
    {
        ScheduledDeletions.Add(installDirectory);
    }
}

internal sealed class FakeInstallationProbe : IInstallationProbe
{
    public ExistingInstallation State { get; set; } = new(false, false, null, false);

    public ExistingInstallation Detect(SetupPaths paths) => State;
}

internal sealed class FakePinSetter : IPinSetter
{
    private readonly Queue<PinSetupResult> _results;

    public FakePinSetter(params PinSetupResult[] results)
    {
        _results = new Queue<PinSetupResult>(results);
    }

    public int Calls { get; private set; }

    public List<string> ReceivedPins { get; } = [];

    public Task<PinSetupResult> SetInitialPinAsync(string pin, ISetupLog log, CancellationToken cancellationToken = default)
    {
        Calls++;
        ReceivedPins.Add(pin);
        var result = _results.Count > 0 ? _results.Dequeue() : PinSetupResult.Success();
        return Task.FromResult(result);
    }
}

internal sealed class FakeShellLauncher : IShellLauncher
{
    public List<string> OpenedFiles { get; } = [];
    public List<(string Path, string Arguments)> StartedApps { get; } = [];

    public void OpenFile(string filePath) => OpenedFiles.Add(filePath);

    public void StartApplication(string executablePath, string arguments) =>
        StartedApps.Add((executablePath, arguments));
}

internal static class TestPayload
{
    public static byte[] BuildZip(
        string version,
        IReadOnlyDictionary<string, string> appFiles,
        Func<string, string, string>? tamperManifest = null)
    {
        var entries = appFiles
            .Select(pair => new PayloadFileEntry
            {
                Path = pair.Key,
                Size = Encoding.UTF8.GetByteCount(pair.Value),
                Sha256 = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(pair.Value))).ToLowerInvariant(),
            })
            .ToList();
        var manifest = new PayloadManifest { Version = version, Files = entries };
        var manifestJson = PayloadManifestJson.Serialize(manifest);

        using var memory = new MemoryStream();
        using (var archive = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
        {
            WriteEntry(archive, "manifest.json", manifestJson);
            foreach (var (path, content) in appFiles)
            {
                WriteEntry(archive, $"app/{path}", content);
            }
        }

        return memory.ToArray();
    }

    public static byte[] BuildCustomZip(
        string manifestJson,
        IEnumerable<(string Name, string Content)> entries)
    {
        using var memory = new MemoryStream();
        using (var archive = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
        {
            WriteEntry(archive, "manifest.json", manifestJson);
            foreach (var (name, content) in entries)
            {
                WriteEntry(archive, name, content);
            }
        }

        return memory.ToArray();
    }

    private static void WriteEntry(ZipArchive archive, string name, string content)
    {
        var entry = archive.CreateEntry(name, CompressionLevel.Fastest);
        using var stream = entry.Open();
        var bytes = Encoding.UTF8.GetBytes(content);
        stream.Write(bytes, 0, bytes.Length);
    }

    public static Dictionary<string, string> ValidAppFiles()
    {
        var files = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [SetupConstants.ServiceExeFileName] = "service",
            [SetupConstants.AppExeFileName] = "app",
            [SetupConstants.CliExeFileName] = "cli",
            [SetupConstants.UninstallerExeFileName] = "uninstall",
            ["sub/helper.txt"] = "helper",
        };
        return files;
    }

    public static SetupPaths CreatePaths(string root)
    {
        return new SetupPaths(
            Path.Combine(root, "ProgramFiles", "TimeGuard"),
            Path.Combine(root, "ProgramData", "TimeGuard"),
            Path.Combine(root, "StartMenu"),
            Path.Combine(root, "Desktop"),
            Path.Combine(root, "Temp"));
    }
}
