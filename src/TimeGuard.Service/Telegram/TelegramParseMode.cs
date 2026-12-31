namespace TimeGuard.Service.Telegram;

/// <summary>Режим разметки текста сообщения Telegram Bot API.</summary>
public enum TelegramParseMode
{
    /// <summary>Обычный текст: параметр parse_mode в запрос не добавляется.</summary>
    None = 0,

    /// <summary>HTML-разметка Telegram (подмножество HTML).</summary>
    Html = 1,
}
