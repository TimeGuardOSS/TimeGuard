using TimeGuard.Service.Storage;

namespace TimeGuard.Service.Updates;

/// <summary>Persistent storage for update check state (update-state.json).</summary>
public interface IUpdateStateStore
{
    string FilePath { get; }

    StorageLoadResult<UpdateState> LoadOrCreate();

    void Save(UpdateState state);
}
