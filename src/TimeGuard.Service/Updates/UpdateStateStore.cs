using System.Text.Json;
using TimeGuard.Core;
using TimeGuard.Service.Paths;
using TimeGuard.Service.Storage;

namespace TimeGuard.Service.Updates;

/// <summary>Loads and atomically saves update check state in update-state.json.</summary>
public sealed class UpdateStateStore : IUpdateStateStore
{
    private readonly JsonFileStore<UpdateState> _store;

    public UpdateStateStore(string filePath)
    {
        _store = new JsonFileStore<UpdateState>(
            filePath,
            Serialize,
            Deserialize);
    }

    public UpdateStateStore(TimeGuardPaths paths)
        : this(paths.UpdateStateFilePath)
    {
    }

    public string FilePath => _store.FilePath;

    public StorageLoadResult<UpdateState> LoadOrCreate()
    {
        return _store.LoadOrCreate(static () => new UpdateState());
    }

    public void Save(UpdateState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        _store.Save(state);
    }

    private static string Serialize(UpdateState state)
    {
        state.Validate();
        return JsonSerializer.Serialize(state, TimeGuardJson.Options);
    }

    private static UpdateState Deserialize(string json)
    {
        var state = JsonSerializer.Deserialize<UpdateState>(json, TimeGuardJson.Options)
                    ?? throw new InvalidDataException("Could not read update state: empty JSON.");
        state.Validate();
        return state;
    }
}
