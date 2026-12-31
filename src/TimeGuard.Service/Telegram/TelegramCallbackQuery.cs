using System.Text.Json.Serialization;

namespace TimeGuard.Service.Telegram;

/// <summary>Нажатие inline-кнопки Telegram из update.callback_query.</summary>
public sealed class TelegramCallbackQuery
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("from")]
    public TelegramUser? From { get; set; }

    [JsonPropertyName("message")]
    public TelegramMessage? Message { get; set; }

    [JsonPropertyName("data")]
    public string? Data { get; set; }
}
