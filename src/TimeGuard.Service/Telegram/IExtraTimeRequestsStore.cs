using TimeGuard.Service.Storage;

namespace TimeGuard.Service.Telegram;

/// <summary>Файловое хранилище активных и недавних заявок в extra-time-requests.json.</summary>
public interface IExtraTimeRequestsStore
{
    string FilePath { get; }

    StorageLoadResult<ExtraTimeRequestsData> LoadOrCreate();

    void Save(ExtraTimeRequestsData data);
}
