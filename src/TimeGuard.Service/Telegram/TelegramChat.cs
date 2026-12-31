using System.Text.Json.Serialization;

namespace TimeGuard.Service.Telegram;

/// <summary>Чат Telegram из ответа Bot API.</summary>
public sealed class TelegramChat
{
    [JsonPropertyName("id")]
    public long Id { get; set; }

    [JsonPropertyName("type")]
    public string? Type { get; set; }

    [JsonPropertyName("title")]
    public string? Title { get; set; }

    [JsonPropertyName("username")]
    public string? Username { get; set; }
}
