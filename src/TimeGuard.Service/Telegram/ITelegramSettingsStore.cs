using TimeGuard.Service.Storage;

namespace TimeGuard.Service.Telegram;

/// <summary>Файловое хранилище настроек Telegram-бота в telegram.json.</summary>
public interface ITelegramSettingsStore
{
    string FilePath { get; }

    StorageLoadResult<TelegramSettings> LoadOrCreate();

    void Save(TelegramSettings settings);
}
