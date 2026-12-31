using System.Globalization;
using System.Net.Http.Headers;
using System.Text;

namespace TimeGuard.Service.Telegram;

/// <summary>
/// Клиент Telegram Bot API: валидирует аргументы, собирает модели методов и
/// делегирует транспорт и JSON-маппинг отдельным классам. Токен передаётся в
/// каждом вызове и не попадает в исключения и сообщения об ошибках.
/// </summary>
public sealed class TelegramBotClient : ITelegramBotClient
{
    private readonly TelegramBotApiTransport _transport;

    public TelegramBotClient(
        HttpClient httpClient,
        string baseUrl = "https://api.telegram.org/",
        TimeSpan? requestTimeout = null)
    {
        _transport = new TelegramBotApiTransport(httpClient, baseUrl, requestTimeout);
    }

    public async Task<TelegramBotInfo> GetMeAsync(
        string token,
        CancellationToken cancellationToken = default)
    {
        var result = await _transport
            .SendJsonAsync(token, "getMe", HttpMethod.Get, body: null, longPollTimeout: null, cancellationToken)
            .ConfigureAwait(false);
        var info = TelegramBotJsonMapper.DeserializeResult<TelegramBotInfo>(result, "getMe");
        if (info.Id <= 0 || !info.IsBot || string.IsNullOrWhiteSpace(info.Username))
        {
            throw TelegramBotJsonMapper.MalformedResponse("getMe");
        }

        return info;
    }

    public async Task<IReadOnlyList<TelegramUpdate>> GetUpdatesAsync(
        string token,
        long offset,
        int timeoutSeconds,
        CancellationToken cancellationToken = default)
    {
        if (offset < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(offset), offset, "Смещение обновлений не может быть отрицательным.");
        }

        if (timeoutSeconds is < 0 or > 60)
        {
            throw new ArgumentOutOfRangeException(nameof(timeoutSeconds), timeoutSeconds, "Таймаут long polling должен быть от 0 до 60 секунд.");
        }

        var body = new GetUpdatesPayload
        {
            Offset = offset,
            Timeout = timeoutSeconds,
            AllowedUpdates = ["message", "callback_query"],
        };
        var result = await _transport
            .SendJsonAsync(
                token,
                "getUpdates",
                HttpMethod.Post,
                body,
                TimeSpan.FromSeconds(timeoutSeconds),
                cancellationToken)
            .ConfigureAwait(false);
        return TelegramBotJsonMapper.DeserializeResult<List<TelegramUpdate>>(result, "getUpdates");
    }

    public async Task<TelegramMessage> SendMessageAsync(
        string token,
        long chatId,
        string text,
        IReadOnlyList<IReadOnlyList<TelegramInlineButton>>? inlineKeyboard = null,
        TelegramParseMode parseMode = TelegramParseMode.None,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        ValidateTextLength(text, nameof(text));
        ValidateChatId(chatId);
        var body = new SendMessagePayload
        {
            ChatId = chatId,
            Text = text,
            ParseMode = TelegramBotJsonMapper.FormatParseMode(parseMode),
            ReplyMarkup = TelegramBotJsonMapper.BuildMarkup(inlineKeyboard),
        };
        var result = await _transport
            .SendJsonAsync(token, "sendMessage", HttpMethod.Post, body, longPollTimeout: null, cancellationToken)
            .ConfigureAwait(false);
        return TelegramBotJsonMapper.RequireMessage(
            TelegramBotJsonMapper.DeserializeResult<TelegramMessage>(result, "sendMessage"),
            "sendMessage");
    }

    public async Task<TelegramMessage> SendPhotoAsync(
        string token,
        long chatId,
        byte[] photo,
        string fileName = "photo.png",
        string? caption = null,
        IReadOnlyList<IReadOnlyList<TelegramInlineButton>>? inlineKeyboard = null,
        TelegramParseMode parseMode = TelegramParseMode.None,
        CancellationToken cancellationToken = default)
    {
        ValidatePhoto(photo, fileName);
        ValidateChatId(chatId);
        ValidateCaption(caption);
        var parseModeValue = TelegramBotJsonMapper.FormatParseMode(parseMode);
        using var form = new MultipartFormDataContent();
        form.Add(
            new StringContent(chatId.ToString(CultureInfo.InvariantCulture)),
            "chat_id");
        if (!string.IsNullOrWhiteSpace(caption))
        {
            form.Add(new StringContent(caption, Encoding.UTF8), "caption");
            if (parseModeValue is not null)
            {
                form.Add(new StringContent(parseModeValue, Encoding.UTF8), "parse_mode");
            }
        }

        AddReplyMarkup(form, inlineKeyboard);
        AddPhoto(form, photo, fileName);

        var result = await _transport
            .SendContentAsync(
                token,
                "sendPhoto",
                HttpMethod.Post,
                form,
                longPollTimeout: null,
                cancellationToken)
            .ConfigureAwait(false);
        return TelegramBotJsonMapper.RequireMessage(
            TelegramBotJsonMapper.DeserializeResult<TelegramMessage>(result, "sendPhoto"),
            "sendPhoto");
    }

    public async Task SendChatActionAsync(
        string token,
        long chatId,
        string action = "typing",
        CancellationToken cancellationToken = default)
    {
        ValidateChatId(chatId);
        ArgumentException.ThrowIfNullOrWhiteSpace(action);
        var body = new SendChatActionPayload
        {
            ChatId = chatId,
            Action = action.Trim(),
        };
        var result = await _transport
            .SendJsonAsync(token, "sendChatAction", HttpMethod.Post, body, longPollTimeout: null, cancellationToken)
            .ConfigureAwait(false);
        RequireTrue(result, "sendChatAction");
    }

    public async Task<TelegramMessage> EditMessageTextAsync(
        string token,
        long chatId,
        long messageId,
        string text,
        IReadOnlyList<IReadOnlyList<TelegramInlineButton>>? inlineKeyboard = null,
        TelegramParseMode parseMode = TelegramParseMode.None,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        ValidateTextLength(text, nameof(text));
        ValidateChatId(chatId);
        if (messageId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(messageId), messageId, "Идентификатор сообщения должен быть положительным.");
        }

        var body = new EditMessageTextPayload
        {
            ChatId = chatId,
            MessageId = messageId,
            Text = text,
            ParseMode = TelegramBotJsonMapper.FormatParseMode(parseMode),
            ReplyMarkup = TelegramBotJsonMapper.BuildMarkup(inlineKeyboard),
        };
        var result = await _transport
            .SendJsonAsync(token, "editMessageText", HttpMethod.Post, body, longPollTimeout: null, cancellationToken)
            .ConfigureAwait(false);
        return TelegramBotJsonMapper.RequireMessage(
            TelegramBotJsonMapper.DeserializeResult<TelegramMessage>(result, "editMessageText"),
            "editMessageText");
    }

    public async Task<TelegramMessage> EditMessageMediaAsync(
        string token,
        long chatId,
        long messageId,
        byte[] photo,
        string fileName,
        string caption,
        IReadOnlyList<IReadOnlyList<TelegramInlineButton>>? inlineKeyboard = null,
        TelegramParseMode parseMode = TelegramParseMode.None,
        CancellationToken cancellationToken = default)
    {
        ValidatePhoto(photo, fileName);
        ValidateChatId(chatId);
        ValidateMessageId(messageId);
        ArgumentNullException.ThrowIfNull(caption);
        ValidateCaption(caption);
        var parseModeValue = TelegramBotJsonMapper.FormatParseMode(parseMode);
        var media = new InputMediaPhotoPayload
        {
            Caption = caption,
            ParseMode = parseModeValue,
        };
        using var form = new MultipartFormDataContent();
        form.Add(
            new StringContent(chatId.ToString(CultureInfo.InvariantCulture)),
            "chat_id");
        form.Add(
            new StringContent(messageId.ToString(CultureInfo.InvariantCulture)),
            "message_id");
        form.Add(
            new StringContent(TelegramBotJsonMapper.SerializeRequest(media), Encoding.UTF8, "application/json"),
            "media");
        AddReplyMarkup(form, inlineKeyboard);
        AddPhoto(form, photo, fileName);

        var result = await _transport
            .SendContentAsync(
                token,
                "editMessageMedia",
                HttpMethod.Post,
                form,
                longPollTimeout: null,
                cancellationToken)
            .ConfigureAwait(false);
        return TelegramBotJsonMapper.RequireMessage(
            TelegramBotJsonMapper.DeserializeResult<TelegramMessage>(result, "editMessageMedia"),
            "editMessageMedia");
    }

    public async Task<TelegramMessage> EditMessageCaptionAsync(
        string token,
        long chatId,
        long messageId,
        string caption,
        IReadOnlyList<IReadOnlyList<TelegramInlineButton>>? inlineKeyboard = null,
        TelegramParseMode parseMode = TelegramParseMode.None,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(caption);
        ValidateCaption(caption);
        ValidateChatId(chatId);
        ValidateMessageId(messageId);
        var body = new EditMessageCaptionPayload
        {
            ChatId = chatId,
            MessageId = messageId,
            Caption = caption,
            ParseMode = TelegramBotJsonMapper.FormatParseMode(parseMode),
            ReplyMarkup = TelegramBotJsonMapper.BuildMarkup(inlineKeyboard),
        };
        var result = await _transport
            .SendJsonAsync(token, "editMessageCaption", HttpMethod.Post, body, longPollTimeout: null, cancellationToken)
            .ConfigureAwait(false);
        return TelegramBotJsonMapper.RequireMessage(
            TelegramBotJsonMapper.DeserializeResult<TelegramMessage>(result, "editMessageCaption"),
            "editMessageCaption");
    }

    public async Task AnswerCallbackQueryAsync(
        string token,
        string callbackQueryId,
        string? text = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(callbackQueryId);
        var body = new AnswerCallbackQueryPayload
        {
            CallbackQueryId = callbackQueryId,
            Text = text,
        };
        var result = await _transport
            .SendJsonAsync(
                token,
                "answerCallbackQuery",
                HttpMethod.Post,
                body,
                longPollTimeout: null,
                cancellationToken)
            .ConfigureAwait(false);
        if (result.ValueKind != System.Text.Json.JsonValueKind.True)
        {
            throw TelegramBotJsonMapper.MalformedResponse("answerCallbackQuery");
        }
    }

    public async Task SetMyCommandsAsync(
        string token,
        IReadOnlyList<TelegramBotCommand> commands,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(commands);
        if (commands.Count == 0)
        {
            throw new ArgumentException("Список команд Telegram-бота не может быть пустым.", nameof(commands));
        }

        var entries = new List<SetMyCommandsEntry>(commands.Count);
        foreach (var command in commands)
        {
            if (command is null)
            {
                throw new ArgumentException("Список команд Telegram-бота содержит пустую команду.", nameof(commands));
            }

            if (!IsValidCommandName(command.Command))
            {
                throw new ArgumentException(
                    "Команда Telegram-бота должна состоять из 1–32 латинских букв, цифр или «_» и не содержать «/».",
                    nameof(commands));
            }

            if (string.IsNullOrWhiteSpace(command.Description) || command.Description.Length > 256)
            {
                throw new ArgumentException(
                    "Описание команды Telegram-бота должно быть непустым и не длиннее 256 символов.",
                    nameof(commands));
            }

            entries.Add(new SetMyCommandsEntry
            {
                Command = command.Command,
                Description = command.Description.Trim(),
            });
        }

        var body = new SetMyCommandsPayload { Commands = entries };
        var result = await _transport
            .SendJsonAsync(token, "setMyCommands", HttpMethod.Post, body, longPollTimeout: null, cancellationToken)
            .ConfigureAwait(false);
        RequireTrue(result, "setMyCommands");
    }

    public async Task SetMyDescriptionAsync(
        string token,
        string description,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(description);
        if (description.Length > 512)
        {
            throw new ArgumentException(
                "Описание Telegram-бота не должно превышать 512 символов.",
                nameof(description));
        }

        var body = new SetMyDescriptionPayload { Description = description };
        var result = await _transport
            .SendJsonAsync(token, "setMyDescription", HttpMethod.Post, body, longPollTimeout: null, cancellationToken)
            .ConfigureAwait(false);
        RequireTrue(result, "setMyDescription");
    }

    public async Task SetMyShortDescriptionAsync(
        string token,
        string shortDescription,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(shortDescription);
        if (shortDescription.Length > 120)
        {
            throw new ArgumentException(
                "Короткое описание Telegram-бота не должно превышать 120 символов.",
                nameof(shortDescription));
        }

        var body = new SetMyShortDescriptionPayload { ShortDescription = shortDescription };
        var result = await _transport
            .SendJsonAsync(token, "setMyShortDescription", HttpMethod.Post, body, longPollTimeout: null, cancellationToken)
            .ConfigureAwait(false);
        RequireTrue(result, "setMyShortDescription");
    }

    private static void RequireTrue(System.Text.Json.JsonElement result, string method)
    {
        if (result.ValueKind != System.Text.Json.JsonValueKind.True)
        {
            throw TelegramBotJsonMapper.MalformedResponse(method);
        }
    }

    private static bool IsValidCommandName(string? command)
    {
        if (string.IsNullOrEmpty(command) || command.Length > 32)
        {
            return false;
        }

        foreach (var symbol in command)
        {
            if (!char.IsAsciiLetterLower(symbol) && !char.IsAsciiDigit(symbol) && symbol != '_')
            {
                return false;
            }
        }

        return true;
    }

    private static void ValidateChatId(long chatId)
    {
        if (chatId == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(chatId), chatId, "Идентификатор чата не может быть нулевым.");
        }
    }

    private static void ValidateMessageId(long messageId)
    {
        if (messageId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(messageId), messageId, "Идентификатор сообщения должен быть положительным.");
        }
    }

    private static void ValidatePhoto(byte[] photo, string fileName)
    {
        ArgumentNullException.ThrowIfNull(photo);
        if (photo.Length == 0)
        {
            throw new ArgumentException("Изображение не может быть пустым.", nameof(photo));
        }

        if (string.IsNullOrWhiteSpace(fileName))
        {
            throw new ArgumentException("Имя файла изображения не может быть пустым.", nameof(fileName));
        }
    }

    private static void ValidateCaption(string? caption)
    {
        if (caption is not null && caption.Length > TelegramMessageFormatter.MaxCaptionLength)
        {
            throw new ArgumentException(
                $"Подпись к изображению не должна превышать {TelegramMessageFormatter.MaxCaptionLength} символов.",
                nameof(caption));
        }
    }

    private static void ValidateTextLength(string text, string paramName)
    {
        if (text.Length > TelegramMessageFormatter.MaxTextLength)
        {
            throw new ArgumentException(
                $"Текст сообщения не должен превышать {TelegramMessageFormatter.MaxTextLength} символов.",
                paramName);
        }
    }

    private static void AddReplyMarkup(
        MultipartFormDataContent form,
        IReadOnlyList<IReadOnlyList<TelegramInlineButton>>? inlineKeyboard)
    {
        var markup = TelegramBotJsonMapper.BuildMarkup(inlineKeyboard);
        if (markup is not null)
        {
            form.Add(
                new StringContent(TelegramBotJsonMapper.SerializeRequest(markup), Encoding.UTF8, "application/json"),
                "reply_markup");
        }
    }

    private static void AddPhoto(MultipartFormDataContent form, byte[] photo, string fileName)
    {
        var photoContent = new ByteArrayContent(photo);
        photoContent.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        form.Add(photoContent, "photo", fileName.Trim());
    }
}
