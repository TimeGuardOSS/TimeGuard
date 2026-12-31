using System.Text.Json.Serialization;

namespace TimeGuard.Ipc.Contracts;

/// <summary>Запрос недавних и наблюдаемых приложений с их текущими статусами.</summary>
public sealed record ApplicationsRequest : IpcRequest
{
    [JsonIgnore]
    public override IpcAccessLevel AccessLevel => IpcAccessLevel.Authenticated;
}
