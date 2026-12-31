using System.Text.Json.Serialization;

namespace TimeGuard.Ipc.Contracts;

/// <summary>Starts an immediate update check. Available only to administrators.</summary>
public sealed record CheckForUpdatesRequest : IpcRequest
{
    [JsonIgnore]
    public override IpcAccessLevel AccessLevel => IpcAccessLevel.Administrator;
}
