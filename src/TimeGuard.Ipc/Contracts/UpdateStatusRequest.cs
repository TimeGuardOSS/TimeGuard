using System.Text.Json.Serialization;

namespace TimeGuard.Ipc.Contracts;

/// <summary>Requests the current update check state. Available only to administrators.</summary>
public sealed record UpdateStatusRequest : IpcRequest
{
    [JsonIgnore]
    public override IpcAccessLevel AccessLevel => IpcAccessLevel.Administrator;

    // The update section polls this state while it is open.
    [JsonIgnore]
    public override bool LogSuccessfulExecution => false;
}
