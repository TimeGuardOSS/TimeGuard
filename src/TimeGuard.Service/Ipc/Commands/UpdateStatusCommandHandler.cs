using TimeGuard.Ipc.Contracts;
using TimeGuard.Service.Updates;

namespace TimeGuard.Service.Ipc.Commands;

/// <summary>Returns the current update check status to an administrator.</summary>
public sealed class UpdateStatusCommandHandler : IIpcCommandHandler
{
    private readonly IUpdateCheckService _updateCheckService;

    public UpdateStatusCommandHandler(IUpdateCheckService updateCheckService)
    {
        _updateCheckService = updateCheckService
                              ?? throw new ArgumentNullException(nameof(updateCheckService));
    }

    public Type RequestType => typeof(UpdateStatusRequest);

    public IpcResponse Handle(IpcRequest request, ClientIdentity identity)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(identity);
        return IpcResponse.OkUpdateStatus(_updateCheckService.GetSnapshot());
    }
}
