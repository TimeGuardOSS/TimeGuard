using TimeGuard.Core;
using TimeGuard.Service.Paths;

namespace TimeGuard.Service.Storage;

/// <summary>Файловое хранилище настроек в settings.json.</summary>
public sealed class SettingsStore : ISettingsStore
{
    private readonly JsonFileStore<TimeGuardSettings> _store;

    public SettingsStore(string filePath)
    {
        _store = new JsonFileStore<TimeGuardSettings>(
            filePath,
            TimeGuardJson.SerializeSettings,
            TimeGuardJson.DeserializeSettings);
    }

    public SettingsStore(TimeGuardPaths paths)
        : this(paths.SettingsFilePath)
    {
    }

    public string FilePath => _store.FilePath;

    public StorageLoadResult<TimeGuardSettings> LoadOrCreate()
    {
        return _store.LoadOrCreate(StorageDefaults.CreateSettings);
    }

    public void Save(TimeGuardSettings settings)
    {
        _store.Save(settings);
    }
}
