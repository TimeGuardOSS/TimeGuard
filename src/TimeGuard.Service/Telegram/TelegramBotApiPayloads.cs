using System.Text.Json;
using System.Text.Json.Serialization;

namespace TimeGuard.Service.Telegram;

/// <summary>Оболочка ответа Telegram Bot API.</summary>
internal sealed class TelegramApiEnvelope
{
    [JsonPropertyName("ok")]
    public bool Ok { get; set; }

    [JsonPropertyName("result")]
    public JsonElement Result { get; set; }

    [JsonPropertyName("error_code")]
    public int? ErrorCode { get; set; }

    [JsonPropertyName("description")]
    public string? Description { get; set; }
}

internal sealed class GetUpdatesPayload
{
    [JsonPropertyName("offset")]
    public long Offset { get; set; }

    [JsonPropertyName("timeout")]
    public int Timeout { get; set; }

    [JsonPropertyName("allowed_updates")]
    public string[] AllowedUpdates { get; set; } = [];
}

internal sealed class SendMessagePayload
{
    [JsonPropertyName("chat_id")]
    public long ChatId { get; set; }

    [JsonPropertyName("text")]
    public string Text { get; set; } = string.Empty;

    [JsonPropertyName("parse_mode")]
    public string? ParseMode { get; set; }

    [JsonPropertyName("link_preview_options")]
    public TelegramLinkPreviewOptions? LinkPreviewOptions { get; set; } = new() { IsDisabled = true };

    [JsonPropertyName("disable_web_page_preview")]
    public bool? DisableWebPagePreview { get; set; } = true;

    [JsonPropertyName("reply_markup")]
    public TelegramInlineKeyboardMarkup? ReplyMarkup { get; set; }
}

internal sealed class TelegramLinkPreviewOptions
{
    [JsonPropertyName("is_disabled")]
    public bool IsDisabled { get; set; }
}

internal sealed class EditMessageTextPayload
{
    [JsonPropertyName("chat_id")]
    public long ChatId { get; set; }

    [JsonPropertyName("message_id")]
    public long MessageId { get; set; }

    [JsonPropertyName("text")]
    public string Text { get; set; } = string.Empty;

    [JsonPropertyName("parse_mode")]
    public string? ParseMode { get; set; }

    [JsonPropertyName("link_preview_options")]
    public TelegramLinkPreviewOptions? LinkPreviewOptions { get; set; } = new() { IsDisabled = true };

    [JsonPropertyName("disable_web_page_preview")]
    public bool? DisableWebPagePreview { get; set; } = true;

    [JsonPropertyName("reply_markup")]
    public TelegramInlineKeyboardMarkup? ReplyMarkup { get; set; }
}

internal sealed class SendChatActionPayload
{
    [JsonPropertyName("chat_id")]
    public long ChatId { get; set; }

    [JsonPropertyName("action")]
    public string Action { get; set; } = "typing";
}

internal sealed class InputMediaPhotoPayload
{
    [JsonPropertyName("type")]
    public string Type { get; set; } = "photo";

    [JsonPropertyName("media")]
    public string Media { get; set; } = "attach://photo";

    [JsonPropertyName("caption")]
    public string? Caption { get; set; }

    [JsonPropertyName("parse_mode")]
    public string? ParseMode { get; set; }
}

internal sealed class EditMessageCaptionPayload
{
    [JsonPropertyName("chat_id")]
    public long ChatId { get; set; }

    [JsonPropertyName("message_id")]
    public long MessageId { get; set; }

    [JsonPropertyName("caption")]
    public string Caption { get; set; } = string.Empty;

    [JsonPropertyName("parse_mode")]
    public string? ParseMode { get; set; }

    [JsonPropertyName("reply_markup")]
    public TelegramInlineKeyboardMarkup? ReplyMarkup { get; set; }
}

internal sealed class AnswerCallbackQueryPayload
{
    [JsonPropertyName("callback_query_id")]
    public string CallbackQueryId { get; set; } = string.Empty;

    [JsonPropertyName("text")]
    public string? Text { get; set; }
}

internal sealed class SetMyCommandsPayload
{
    [JsonPropertyName("commands")]
    public List<SetMyCommandsEntry> Commands { get; set; } = [];
}

internal sealed class SetMyCommandsEntry
{
    [JsonPropertyName("command")]
    public string Command { get; set; } = string.Empty;

    [JsonPropertyName("description")]
    public string Description { get; set; } = string.Empty;
}

internal sealed class SetMyDescriptionPayload
{
    [JsonPropertyName("description")]
    public string Description { get; set; } = string.Empty;
}

internal sealed class SetMyShortDescriptionPayload
{
    [JsonPropertyName("short_description")]
    public string ShortDescription { get; set; } = string.Empty;
}

internal sealed class TelegramInlineKeyboardMarkup
{
    [JsonPropertyName("inline_keyboard")]
    public List<List<TelegramInlineKeyboardButton>> InlineKeyboard { get; set; } = [];
}

internal sealed class TelegramInlineKeyboardButton
{
    [JsonPropertyName("text")]
    public string Text { get; set; } = string.Empty;

    [JsonPropertyName("callback_data")]
    public string CallbackData { get; set; } = string.Empty;
}
