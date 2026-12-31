using Microsoft.Extensions.Logging.Abstractions;
using TimeGuard.Core;
using TimeGuard.Service.Configuration;
using TimeGuard.Service.Paths;
using TimeGuard.Service.Storage;
using TimeGuard.Service.Tests.Enforcement;
using TimeGuard.Service.Updates;

namespace TimeGuard.Service.Tests.Updates;

internal sealed class MutableUpdateTimeProvider : TimeProvider
{
    private TimeZoneInfo _localTimeZone = TimeZoneInfo.Utc;

    public DateTimeOffset Now { get; set; } =
        new(2026, 12, 28, 10, 0, 0, TimeSpan.Zero);

    public TimeZoneInfo LocalZone
    {
        get => _localTimeZone;
        set => _localTimeZone = value;
    }

    public override DateTimeOffset GetUtcNow() => Now;

    public override TimeZoneInfo LocalTimeZone => _localTimeZone;
}

internal sealed class InMemoryUpdateSettingsStore : ISettingsStore
{
    public TimeGuardSettings Stored { get; set; } = TimeGuardSettings.CreateDefault();

    public int SaveCalls { get; private set; }

    public string FilePath => "memory://settings.json";

    public StorageLoadResult<TimeGuardSettings> LoadOrCreate() =>
        new(Stored.Clone(), WasCreated: false);

    public void Save(TimeGuardSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        settings.Validate();
        Stored = settings.Clone();
        SaveCalls++;
    }
}

internal sealed class ThrowingSaveUpdateStateStore : IUpdateStateStore
{
    public int SaveCalls { get; private set; }

    public string FilePath => "memory://update-state.json";

    public StorageLoadResult<UpdateState> LoadOrCreate() =>
        new(new UpdateState(), WasCreated: false);

    public void Save(UpdateState state)
    {
        SaveCalls++;
        throw new IOException("Simulated update state storage failure.");
    }
}

internal sealed class UpdateTestHarness : IDisposable
{
    public const string CurrentVersionText = "3.0.0";

    private readonly TempDirectory _temp = new();

    public UpdateTestHarness(
        bool autoCheck = true,
        UpdateState? initialState = null,
        IUpdateStateStore? stateStore = null,
        UpdateOptions? options = null,
        SemanticVersion? currentVersion = null,
        DateTimeOffset? nowUtc = null,
        TimeZoneInfo? localTimeZone = null)
    {
        Paths = new TimeGuardPaths(_temp.GetPath("data"));
        Directory.CreateDirectory(Paths.DataDirectory);
        Time = new MutableUpdateTimeProvider
        {
            Now = nowUtc ?? new DateTimeOffset(2026, 12, 28, 10, 0, 0, TimeSpan.Zero),
        };
        if (localTimeZone is not null)
        {
            Time.LocalZone = localTimeZone;
        }

        SettingsStore = new InMemoryUpdateSettingsStore();
        Settings = new SettingsService(SettingsStore, [], NullLogger<SettingsService>.Instance);
        var settings = TimeGuardSettings.CreateDefault();
        settings.AutoCheckForUpdates = autoCheck;
        Settings.Initialize(settings);

        StateStore = stateStore ?? new UpdateStateStore(Paths);
        Client = new FakeUpdateReleaseClient();
        Logger = new RecordingLogger<UpdateCheckService>();
        Options = options ?? new UpdateOptions();
        CurrentVersion = currentVersion ?? SemanticVersion.Parse(CurrentVersionText);
        Service = new UpdateCheckService(
            Client,
            Settings,
            StateStore,
            Options,
            Time,
            Logger,
            CurrentVersion);

        var initial = initialState is not null
            ? initialState.Clone()
            : stateStore is null
                ? StateStore.LoadOrCreate().Value
                : new UpdateState();
        Service.Initialize(initial);
    }

    public TimeGuardPaths Paths { get; }

    public MutableUpdateTimeProvider Time { get; }

    public InMemoryUpdateSettingsStore SettingsStore { get; }

    public SettingsService Settings { get; }

    public IUpdateStateStore StateStore { get; }

    public FakeUpdateReleaseClient Client { get; }

    public RecordingLogger<UpdateCheckService> Logger { get; }

    public UpdateOptions Options { get; }

    public SemanticVersion CurrentVersion { get; }

    public UpdateCheckService Service { get; }

    public UpdateCheckService CreateRestartedService(
        IUpdateStateStore? stateStore = null,
        SemanticVersion? currentVersion = null)
    {
        var store = stateStore ?? new UpdateStateStore(Paths);
        var state = store is UpdateStateStore realStore
            ? realStore.LoadOrCreate().Value
            : new UpdateState();
        var service = new UpdateCheckService(
            Client,
            Settings,
            store,
            Options,
            Time,
            Logger,
            currentVersion ?? CurrentVersion);
        service.Initialize(state);
        return service;
    }

    public UpdateState LoadState() => new UpdateStateStore(Paths).LoadOrCreate().Value;

    public static SelectedUpdateRelease CreateSelected(
        string version = "3.1.0",
        bool includeChecksum = true,
        bool includeInstaller = true)
    {
        var parsed = SemanticVersion.Parse(version);
        var tag = "v" + version;
        var installerName = UpdateReleaseSelector.GetInstallerFileName(parsed);
        var installer = includeInstaller
            ? new UpdateReleaseAsset
            {
                Name = installerName,
                DownloadUrl =
                    $"https://github.com/TimeGuardOSS/TimeGuard/releases/download/{tag}/{installerName}",
                SizeBytes = 123456,
            }
            : null;
        UpdateReleaseAsset? checksum = null;
        if (includeInstaller && includeChecksum)
        {
            checksum = new UpdateReleaseAsset
            {
                Name = UpdateReleaseSelector.ChecksumFileName,
                DownloadUrl =
                    $"https://github.com/TimeGuardOSS/TimeGuard/releases/download/{tag}/{UpdateReleaseSelector.ChecksumFileName}",
                SizeBytes = 128,
            };
        }

        var assets = new List<UpdateReleaseAsset>();
        if (installer is not null)
        {
            assets.Add(installer);
        }

        if (checksum is not null)
        {
            assets.Add(checksum);
        }

        var release = new UpdateRelease
        {
            Tag = tag,
            PageUrl = $"https://github.com/TimeGuardOSS/TimeGuard/releases/tag/{tag}",
            Assets = assets,
        };
        return new SelectedUpdateRelease
        {
            Release = release,
            Version = parsed,
            Installer = installer,
            ChecksumFile = checksum,
        };
    }

    public static UpdateReleaseLookup CreateLookup(
        string version = "3.1.0",
        bool includeChecksum = true,
        string? installerSha256 =
            "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")
    {
        var selected = CreateSelected(version, includeChecksum);
        return new UpdateReleaseLookup(
            selected,
            includeChecksum ? installerSha256 : null);
    }

    public static async Task WaitUntilAsync(
        Func<bool> condition,
        string description,
        int timeoutMilliseconds = 5000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMilliseconds);
        while (!condition())
        {
            if (DateTime.UtcNow >= deadline)
            {
                throw new TimeoutException($"Timed out waiting for: {description}");
            }

            await Task.Delay(10);
        }
    }

    public void Dispose() => _temp.Dispose();
}
