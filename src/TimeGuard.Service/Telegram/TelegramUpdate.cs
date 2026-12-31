using System.Text.Json.Serialization;

namespace TimeGuard.Service.Telegram;

/// <summary>Обновление Telegram из getUpdates: сообщение или нажатие inline-кнопки.</summary>
public sealed class TelegramUpdate
{
    [JsonPropertyName("update_id")]
    public long UpdateId { get; set; }

    [JsonPropertyName("message")]
    public TelegramMessage? Message { get; set; }

    [JsonPropertyName("callback_query")]
    public TelegramCallbackQuery? CallbackQuery { get; set; }
}
