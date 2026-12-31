using TimeGuard.Ipc.Contracts;
using TimeGuard.Service.Updates;

namespace TimeGuard.Service.Ipc.Commands;

/// <summary>Enables or disables the daily automatic update check.</summary>
public sealed class SetUpdateAutoCheckCommandHandler : IIpcCommandHandler
{
    private readonly IUpdateCheckService _updateCheckService;

    public SetUpdateAutoCheckCommandHandler(IUpdateCheckService updateCheckService)
    {
        _updateCheckService = updateCheckService
                              ?? throw new ArgumentNullException(nameof(updateCheckService));
    }

    public Type RequestType => typeof(SetUpdateAutoCheckRequest);

    public IpcResponse Handle(IpcRequest request, ClientIdentity identity)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(identity);
        var setAutoCheck = (SetUpdateAutoCheckRequest)request;
        var snapshot = _updateCheckService.SetAutoCheckEnabled(setAutoCheck.Enabled);
        return IpcResponse.OkUpdateStatus(snapshot);
    }
}
