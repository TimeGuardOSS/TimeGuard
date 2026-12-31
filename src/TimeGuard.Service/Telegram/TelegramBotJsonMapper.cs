using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace TimeGuard.Service.Telegram;

/// <summary>
/// Сериализация запросов и разбор ответов Telegram Bot API. Не выполняет сетевых
/// вызовов; ошибки формата преобразуются в <see cref="TelegramBotApiException"/>.
/// </summary>
internal static class TelegramBotJsonMapper
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static string SerializeRequest(object body) =>
        JsonSerializer.Serialize(body, JsonOptions);

    /// <summary>Преобразует режим разметки в значение параметра parse_mode Telegram Bot API.</summary>
    public static string? FormatParseMode(TelegramParseMode parseMode) => parseMode switch
    {
        TelegramParseMode.None => null,
        TelegramParseMode.Html => "HTML",
        _ => throw new ArgumentOutOfRangeException(
            nameof(parseMode), parseMode, "Неизвестный режим разметки Telegram."),
    };

    public static TelegramApiEnvelope? TryDeserializeEnvelope(string content)
    {
        try
        {
            return JsonSerializer.Deserialize<TelegramApiEnvelope>(content, JsonOptions);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static T DeserializeResult<T>(JsonElement result, string method)
        where T : class
    {
        try
        {
            return JsonSerializer.Deserialize<T>(result.GetRawText(), JsonOptions)
                   ?? throw MalformedResponse(method);
        }
        catch (JsonException)
        {
            throw MalformedResponse(method);
        }
    }

    public static TelegramMessage RequireMessage(TelegramMessage? message, string method)
    {
        if (message is null || message.MessageId <= 0 || message.Chat is null || message.Chat.Id == 0)
        {
            throw MalformedResponse(method);
        }

        return message;
    }

    public static TelegramInlineKeyboardMarkup? BuildMarkup(
        IReadOnlyList<IReadOnlyList<TelegramInlineButton>>? inlineKeyboard)
    {
        if (inlineKeyboard is null)
        {
            return null;
        }

        var rows = new List<List<TelegramInlineKeyboardButton>>(inlineKeyboard.Count);
        foreach (var row in inlineKeyboard)
        {
            if (row is null || row.Count == 0)
            {
                throw new ArgumentException("Строка inline-клавиатуры не может быть пустой.", nameof(inlineKeyboard));
            }

            var buttons = new List<TelegramInlineKeyboardButton>(row.Count);
            foreach (var button in row)
            {
                if (button is null)
                {
                    throw new ArgumentException("Кнопка inline-клавиатуры не может быть пустой.", nameof(inlineKeyboard));
                }

                if (string.IsNullOrWhiteSpace(button.Text))
                {
                    throw new ArgumentException("Текст кнопки не может быть пустым.", nameof(inlineKeyboard));
                }

                if (string.IsNullOrWhiteSpace(button.CallbackData))
                {
                    throw new ArgumentException("callback_data кнопки не может быть пустым.", nameof(inlineKeyboard));
                }

                if (System.Text.Encoding.UTF8.GetByteCount(button.CallbackData) > 64)
                {
                    throw new ArgumentException("callback_data кнопки не может превышать 64 байта.", nameof(inlineKeyboard));
                }

                buttons.Add(new TelegramInlineKeyboardButton
                {
                    Text = button.Text,
                    CallbackData = button.CallbackData,
                });
            }

            rows.Add(buttons);
        }

        return new TelegramInlineKeyboardMarkup { InlineKeyboard = rows };
    }

    public static TelegramBotApiException MalformedResponse(string method) =>
        new(method, null, "Некорректный ответ Telegram Bot API.");
}
