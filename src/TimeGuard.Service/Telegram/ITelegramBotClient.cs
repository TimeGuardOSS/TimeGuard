namespace TimeGuard.Service.Telegram;

/// <summary>
/// Клиент Telegram Bot API для службы. Токен передаётся в каждом вызове, чтобы смена
/// токена не требовала пересоздавать HTTP-клиент. Методы не логируют токен и не включают
/// его в тексты исключений.
/// </summary>
public interface ITelegramBotClient
{
    Task<TelegramBotInfo> GetMeAsync(string token, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<TelegramUpdate>> GetUpdatesAsync(
        string token,
        long offset,
        int timeoutSeconds,
        CancellationToken cancellationToken = default);

    Task<TelegramMessage> SendMessageAsync(
        string token,
        long chatId,
        string text,
        IReadOnlyList<IReadOnlyList<TelegramInlineButton>>? inlineKeyboard = null,
        TelegramParseMode parseMode = TelegramParseMode.None,
        CancellationToken cancellationToken = default);

    Task<TelegramMessage> SendPhotoAsync(
        string token,
        long chatId,
        byte[] photo,
        string fileName = "photo.png",
        string? caption = null,
        IReadOnlyList<IReadOnlyList<TelegramInlineButton>>? inlineKeyboard = null,
        TelegramParseMode parseMode = TelegramParseMode.None,
        CancellationToken cancellationToken = default);

    Task SendChatActionAsync(
        string token,
        long chatId,
        string action = "typing",
        CancellationToken cancellationToken = default);

    Task<TelegramMessage> EditMessageTextAsync(
        string token,
        long chatId,
        long messageId,
        string text,
        IReadOnlyList<IReadOnlyList<TelegramInlineButton>>? inlineKeyboard = null,
        TelegramParseMode parseMode = TelegramParseMode.None,
        CancellationToken cancellationToken = default);

    Task<TelegramMessage> EditMessageMediaAsync(
        string token,
        long chatId,
        long messageId,
        byte[] photo,
        string fileName,
        string caption,
        IReadOnlyList<IReadOnlyList<TelegramInlineButton>>? inlineKeyboard = null,
        TelegramParseMode parseMode = TelegramParseMode.None,
        CancellationToken cancellationToken = default);

    Task<TelegramMessage> EditMessageCaptionAsync(
        string token,
        long chatId,
        long messageId,
        string caption,
        IReadOnlyList<IReadOnlyList<TelegramInlineButton>>? inlineKeyboard = null,
        TelegramParseMode parseMode = TelegramParseMode.None,
        CancellationToken cancellationToken = default);

    Task AnswerCallbackQueryAsync(
        string token,
        string callbackQueryId,
        string? text = null,
        CancellationToken cancellationToken = default);

    Task SetMyCommandsAsync(
        string token,
        IReadOnlyList<TelegramBotCommand> commands,
        CancellationToken cancellationToken = default);

    Task SetMyDescriptionAsync(
        string token,
        string description,
        CancellationToken cancellationToken = default);

    Task SetMyShortDescriptionAsync(
        string token,
        string shortDescription,
        CancellationToken cancellationToken = default);
}
