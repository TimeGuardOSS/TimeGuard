using System.Text.Json;
using TimeGuard.Core;
using TimeGuard.Service.Paths;
using TimeGuard.Service.Storage;

namespace TimeGuard.Service.Telegram;

/// <summary>Загрузка и атомарное сохранение состояния дедупликации уведомлений Telegram.</summary>
public sealed class TelegramNotificationStateStore : ITelegramNotificationStateStore
{
    private readonly JsonFileStore<TelegramNotificationState> _store;

    public TelegramNotificationStateStore(string filePath)
    {
        _store = new JsonFileStore<TelegramNotificationState>(
            filePath,
            Serialize,
            Deserialize);
    }

    public TelegramNotificationStateStore(TimeGuardPaths paths)
        : this(paths.TelegramNotificationStateFilePath)
    {
    }

    public string FilePath => _store.FilePath;

    public StorageLoadResult<TelegramNotificationState> LoadOrCreate()
    {
        return _store.LoadOrCreate(static () => new TelegramNotificationState());
    }

    public void Save(TelegramNotificationState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        _store.Save(state);
    }

    private static string Serialize(TelegramNotificationState state)
    {
        state.Validate();
        return JsonSerializer.Serialize(state, TimeGuardJson.Options);
    }

    private static TelegramNotificationState Deserialize(string json)
    {
        var state = JsonSerializer.Deserialize<TelegramNotificationState>(json, TimeGuardJson.Options)
                    ?? throw new InvalidDataException("Не удалось прочитать состояние уведомлений Telegram: пустой JSON.");
        state.Validate();
        return state;
    }
}
