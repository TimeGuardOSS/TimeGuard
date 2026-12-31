using TimeGuard.Core;

namespace TimeGuard.Service.Storage;

/// <summary>Хранилище настроек TimeGuard (settings.json).</summary>
public interface ISettingsStore
{
    string FilePath { get; }

    StorageLoadResult<TimeGuardSettings> LoadOrCreate();

    void Save(TimeGuardSettings settings);
}
