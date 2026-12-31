using TimeGuard.Service.Security;

namespace TimeGuard.Service.Storage;

/// <summary>Файловое хранилище данных PIN в pin.json.</summary>
public interface IPinStore
{
    string FilePath { get; }

    StorageLoadResult<PinData> LoadOrCreate();

    void Save(PinData data);
}
