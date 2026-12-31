using TimeGuard.Core;

namespace TimeGuard.Service.Storage;

/// <summary>Хранилище состояния учёта TimeGuard (state.json).</summary>
public interface IStateStore
{
    string FilePath { get; }

    StorageLoadResult<TimeGuardState> LoadOrCreate();

    void Save(TimeGuardState state);
}
