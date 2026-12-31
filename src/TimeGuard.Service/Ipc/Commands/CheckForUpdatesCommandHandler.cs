using TimeGuard.Ipc.Contracts;
using TimeGuard.Service.Updates;

namespace TimeGuard.Service.Ipc.Commands;

/// <summary>Starts an immediate manual update check and returns the checking status.</summary>
public sealed class CheckForUpdatesCommandHandler : IIpcCommandHandler
{
    private readonly IUpdateCheckService _updateCheckService;

    public CheckForUpdatesCommandHandler(IUpdateCheckService updateCheckService)
    {
        _updateCheckService = updateCheckService
                              ?? throw new ArgumentNullException(nameof(updateCheckService));
    }

    public Type RequestType => typeof(CheckForUpdatesRequest);

    public IpcResponse Handle(IpcRequest request, ClientIdentity identity)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(identity);
        _updateCheckService.RequestManualCheck();
        return IpcResponse.OkUpdateStatus(_updateCheckService.GetSnapshot());
    }
}
