using System.Text.Json.Serialization;

namespace TimeGuard.Service.Telegram;

/// <summary>Размер фотографии в сообщении Telegram; наличие photo означает фото-сообщение.</summary>
public sealed class TelegramPhotoSize
{
    [JsonPropertyName("file_id")]
    public string FileId { get; set; } = string.Empty;

    [JsonPropertyName("file_unique_id")]
    public string FileUniqueId { get; set; } = string.Empty;

    [JsonPropertyName("width")]
    public int Width { get; set; }

    [JsonPropertyName("height")]
    public int Height { get; set; }

    [JsonPropertyName("file_size")]
    public int? FileSize { get; set; }
}
