using TimeGuard.Core;
using TimeGuard.Service.Paths;

namespace TimeGuard.Service.Storage;

/// <summary>Файловое хранилище состояния учёта в state.json.</summary>
public sealed class StateStore : IStateStore
{
    private readonly JsonFileStore<TimeGuardState> _store;

    public StateStore(string filePath)
    {
        _store = new JsonFileStore<TimeGuardState>(
            filePath,
            TimeGuardJson.SerializeState,
            TimeGuardJson.DeserializeState);
    }

    public StateStore(TimeGuardPaths paths)
        : this(paths.StateFilePath)
    {
    }

    public string FilePath => _store.FilePath;

    public StorageLoadResult<TimeGuardState> LoadOrCreate()
    {
        return _store.LoadOrCreate(StorageDefaults.CreateState);
    }

    public void Save(TimeGuardState state)
    {
        _store.Save(state);
    }
}
