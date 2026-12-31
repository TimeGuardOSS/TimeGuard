using System.Text.Json.Serialization;

namespace TimeGuard.Ipc.Contracts;

/// <summary>Enables or disables the daily automatic update check. Available only to administrators.</summary>
public sealed record SetUpdateAutoCheckRequest : IpcRequest
{
    public required bool Enabled { get; init; }

    [JsonIgnore]
    public override IpcAccessLevel AccessLevel => IpcAccessLevel.Administrator;
}
