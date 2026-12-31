using System.Text.Json.Serialization;

namespace TimeGuard.Service.Telegram;

/// <summary>Сообщение Telegram из ответа Bot API.</summary>
public sealed class TelegramMessage
{
    [JsonPropertyName("message_id")]
    public long MessageId { get; set; }

    [JsonPropertyName("from")]
    public TelegramUser? From { get; set; }

    [JsonPropertyName("chat")]
    public TelegramChat Chat { get; set; } = new();

    [JsonPropertyName("date")]
    public long Date { get; set; }

    [JsonPropertyName("text")]
    public string? Text { get; set; }

    /// <summary>Фотографии сообщения; непустой список означает фото-карточку с подписью.</summary>
    [JsonPropertyName("photo")]
    public List<TelegramPhotoSize>? Photo { get; set; }
}
