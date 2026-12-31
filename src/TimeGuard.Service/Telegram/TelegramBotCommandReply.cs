namespace TimeGuard.Service.Telegram;

/// <summary>
/// Ответ Telegram-бота на текстовую команду или навигационную кнопку: HTML-текст
/// (подпись фото-карточки), inline-клавиатура и PNG-карточка, отправляемая одним
/// фото-сообщением.
/// </summary>
internal sealed record TelegramBotCommandReply(
    string Text,
    byte[]? ChartPng = null,
    string? ChartFileName = null,
    IReadOnlyList<IReadOnlyList<TelegramInlineButton>>? InlineKeyboard = null);
