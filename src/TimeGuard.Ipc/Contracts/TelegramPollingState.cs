namespace TimeGuard.Ipc.Contracts;

/// <summary>Состояние фонового long polling Telegram-бота в службе.</summary>
public enum TelegramPollingState
{
    /// <summary>Polling не запущен: токен не задан или бот остановлен.</summary>
    Stopped = 0,

    /// <summary>Идёт проверка токена или ожидается первый успешный ответ getUpdates.</summary>
    Starting = 1,

    /// <summary>Long polling работает, последний запрос getUpdates завершился успешно.</summary>
    Active = 2,

    /// <summary>Очередной запрос getUpdates завершился ошибкой; служба повторяет попытку.</summary>
    Error = 3,
}
