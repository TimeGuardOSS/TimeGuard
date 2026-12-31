namespace TimeGuard.Ipc.Contracts;

/// <summary>Состояние Telegram-бота в службе.</summary>
public enum TelegramBotStatus
{
    /// <summary>Токен не задан.</summary>
    NotConfigured = 0,

    /// <summary>Токен сохранён, идёт проверка через Telegram Bot API.</summary>
    Checking = 1,

    /// <summary>Токен проверен, бот готов к работе.</summary>
    Ready = 2,

    /// <summary>Токен не прошёл проверку или бот потерял соединение.</summary>
    Error = 3,
}
