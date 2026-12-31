using System.Text.Json.Serialization;

namespace TimeGuard.Ipc.Contracts;

/// <summary>
/// Установить PIN (если он ещё не задан) или сменить существующий.
/// Смена существующего PIN требует корректного текущего PIN; команда доступна только администратору.
/// </summary>
public sealed record SetPinRequest : IpcRequest
{
    public string? CurrentPin { get; init; }

    public required string NewPin { get; init; }

    [JsonIgnore]
    public override IpcAccessLevel AccessLevel => IpcAccessLevel.Administrator;
}
