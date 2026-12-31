using System.Text.Json;
using TimeGuard.Core;
using TimeGuard.Service.Paths;
using TimeGuard.Service.Storage;

namespace TimeGuard.Service.Telegram;

/// <summary>Загрузка и атомарное сохранение extra-time-requests.json с проверкой заявок.</summary>
public sealed class ExtraTimeRequestsStore : IExtraTimeRequestsStore
{
    private readonly JsonFileStore<ExtraTimeRequestsData> _store;

    public ExtraTimeRequestsStore(string filePath)
    {
        _store = new JsonFileStore<ExtraTimeRequestsData>(
            filePath,
            Serialize,
            Deserialize);
    }

    public ExtraTimeRequestsStore(TimeGuardPaths paths)
        : this(paths.ExtraTimeRequestsFilePath)
    {
    }

    public string FilePath => _store.FilePath;

    public StorageLoadResult<ExtraTimeRequestsData> LoadOrCreate()
    {
        return _store.LoadOrCreate(static () => new ExtraTimeRequestsData());
    }

    public void Save(ExtraTimeRequestsData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        _store.Save(data);
    }

    private static string Serialize(ExtraTimeRequestsData data)
    {
        data.Validate();
        return JsonSerializer.Serialize(data, TimeGuardJson.Options);
    }

    private static ExtraTimeRequestsData Deserialize(string json)
    {
        var data = JsonSerializer.Deserialize<ExtraTimeRequestsData>(json, TimeGuardJson.Options)
                   ?? throw new InvalidDataException("Не удалось прочитать заявки на дополнительное время: пустой JSON.");
        data.Validate();
        return data;
    }
}
