using TimeGuard.Service.Storage;

namespace TimeGuard.Service.Telegram;

/// <summary>Файловое хранилище отметок отправленных уведомлений Telegram.</summary>
public interface ITelegramNotificationStateStore
{
    string FilePath { get; }

    StorageLoadResult<TelegramNotificationState> LoadOrCreate();

    void Save(TelegramNotificationState state);
}
