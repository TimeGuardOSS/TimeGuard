using System.Text.Json;
using TimeGuard.Core;
using TimeGuard.Service.Paths;
using TimeGuard.Service.Security;

namespace TimeGuard.Service.Storage;

/// <summary>Загрузка и атомарное сохранение pin.json (PBKDF2-верификатор и счётчик попыток).</summary>
public sealed class PinStore : IPinStore
{
    private readonly JsonFileStore<PinData> _store;

    public PinStore(string filePath)
    {
        _store = new JsonFileStore<PinData>(
            filePath,
            Serialize,
            Deserialize);
    }

    public PinStore(TimeGuardPaths paths)
        : this(paths.PinFilePath)
    {
    }

    public string FilePath => _store.FilePath;

    public StorageLoadResult<PinData> LoadOrCreate()
    {
        return _store.LoadOrCreate(static () => new PinData());
    }

    public void Save(PinData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        _store.Save(data);
    }

    private static string Serialize(PinData data)
    {
        data.Validate();
        return JsonSerializer.Serialize(data, TimeGuardJson.Options);
    }

    private static PinData Deserialize(string json)
    {
        var data = JsonSerializer.Deserialize<PinData>(json, TimeGuardJson.Options)
                   ?? throw new InvalidDataException("Не удалось прочитать данные PIN TimeGuard: пустой JSON.");
        data.Validate();
        return data;
    }
}
