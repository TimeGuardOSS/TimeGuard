using System.Text.Json;
using TimeGuard.Core;
using TimeGuard.Service.Paths;
using TimeGuard.Service.Storage;

namespace TimeGuard.Service.Telegram;

/// <summary>Загрузка и атомарное сохранение telegram.json с проверкой токена и привязки чата.</summary>
public sealed class TelegramSettingsStore : ITelegramSettingsStore
{
    private readonly JsonFileStore<TelegramSettings> _store;

    public TelegramSettingsStore(string filePath)
    {
        _store = new JsonFileStore<TelegramSettings>(
            filePath,
            Serialize,
            Deserialize);
    }

    public TelegramSettingsStore(TimeGuardPaths paths)
        : this(paths.TelegramSettingsFilePath)
    {
    }

    public string FilePath => _store.FilePath;

    public StorageLoadResult<TelegramSettings> LoadOrCreate()
    {
        return _store.LoadOrCreate(static () => new TelegramSettings());
    }

    public void Save(TelegramSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _store.Save(settings);
    }

    private static string Serialize(TelegramSettings settings)
    {
        settings.Validate();
        return JsonSerializer.Serialize(settings, TimeGuardJson.Options);
    }

    private static TelegramSettings Deserialize(string json)
    {
        var settings = JsonSerializer.Deserialize<TelegramSettings>(json, TimeGuardJson.Options)
                       ?? throw new InvalidDataException("Не удалось прочитать настройки Telegram: пустой JSON.");
        settings.Validate();
        return settings;
    }
}
