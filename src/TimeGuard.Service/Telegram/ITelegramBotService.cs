using TimeGuard.Ipc.Contracts;

namespace TimeGuard.Service.Telegram;

/// <summary>
/// Служебный слой настроек Telegram-бота: безопасный снимок для IPC, смена/удаление
/// токена, создание кода привязки и отвязка чата. Сетевые вызовы сюда не входят:
/// проверку токена и long polling выполняет <see cref="TelegramBotWorker"/>.
/// </summary>
public interface ITelegramBotService
{
    /// <summary>Загружает настройки Telegram и заявки из хранилища при старте службы.</summary>
    void Initialize(TelegramSettings settings, ExtraTimeRequestsData requests);

    /// <summary>Безопасный снимок настроек без токена и chat id.</summary>
    IpcTelegramSettingsSnapshot GetSnapshot();

    /// <summary>Можно ли запрашивать дополнительное время через Telegram.</summary>
    bool IsApprovalAvailable { get; }

    /// <summary>Сохраняет новый токен и запускает асинхронную проверку; сетевых вызовов не делает.</summary>
    void SetToken(string token);

    /// <summary>Удаляет токен, сбрасывает привязку чатов и отменяет активные заявки.</summary>
    void RemoveToken();

    /// <summary>Отвязывает один чат по ключу или все привязанные чаты и отменяет активные заявки.</summary>
    void UnlinkChat(string? linkId = null);

    /// <summary>Создаёт новый одноразовый код привязки чата с выбранной ролью на 10 минут.</summary>
    IpcTelegramSettingsSnapshot CreatePairingCode(TelegramChatRole role = TelegramChatRole.Parent);

    /// <summary>Возвращает текущие настройки проактивных уведомлений Telegram.</summary>
    TelegramNotificationSettings GetNotificationSettings();

    /// <summary>Сохраняет настройки проактивных уведомлений Telegram.</summary>
    void UpdateNotificationSettings(TelegramNotificationSettings settings);
}
