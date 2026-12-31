using System.Text.Json.Serialization;

namespace TimeGuard.Ipc.Contracts;

/// <summary>
/// Проверяет PIN без выполнения защищённой команды (например, перед открытием
/// окна настроек). Доступно любому опознанному локальному пользователю;
/// число попыток ограничивает служба.
/// </summary>
public sealed record VerifyPinRequest : IpcRequest
{
    public string? Pin { get; init; }

    [JsonIgnore]
    public override IpcAccessLevel AccessLevel => IpcAccessLevel.Authenticated;
}
