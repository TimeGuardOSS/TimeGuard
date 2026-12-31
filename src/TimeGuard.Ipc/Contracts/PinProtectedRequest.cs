using System.Text.Json.Serialization;

namespace TimeGuard.Ipc.Contracts;

/// <summary>
/// Запрос изменения настроек или выдачи времени. Администратор может выполнить его
/// без PIN, обычному пользователю нужен корректный PIN (с учётом ограничения попыток).
/// </summary>
public abstract record PinProtectedRequest : IpcRequest
{
    public string? Pin { get; init; }

    [JsonIgnore]
    public override IpcAccessLevel AccessLevel => IpcAccessLevel.AdministratorOrPin;
}
