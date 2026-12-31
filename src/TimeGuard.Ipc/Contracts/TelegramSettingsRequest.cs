using System.Text.Json.Serialization;

namespace TimeGuard.Ipc.Contracts;

/// <summary>Получить безопасный снимок настроек Telegram. Доступно администратору или по PIN.</summary>
public sealed record TelegramSettingsRequest : PinProtectedRequest
{
    // Снимок периодически опрашивается приложением, пока раздел Telegram открыт.
    [JsonIgnore]
    public override bool LogSuccessfulExecution => false;
}
