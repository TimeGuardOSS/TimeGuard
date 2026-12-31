using System.Text.Json.Serialization;

namespace TimeGuard.Service.Telegram;

/// <summary>Пользователь Telegram из ответа Bot API.</summary>
public sealed class TelegramUser
{
    [JsonPropertyName("id")]
    public long Id { get; set; }

    [JsonPropertyName("is_bot")]
    public bool IsBot { get; set; }

    [JsonPropertyName("first_name")]
    public string? FirstName { get; set; }

    [JsonPropertyName("username")]
    public string? Username { get; set; }
}
