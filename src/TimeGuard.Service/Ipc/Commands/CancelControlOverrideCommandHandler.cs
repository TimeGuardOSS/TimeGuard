using TimeGuard.Ipc.Contracts;
using TimeGuard.Service.Runtime;

namespace TimeGuard.Service.Ipc.Commands;

/// <summary>Досрочно снимает безлимит на сегодня или паузу контроля и возвращает статус.</summary>
public sealed class CancelControlOverrideCommandHandler : IIpcCommandHandler
{
    private readonly IRuntimeState _runtimeState;
    private readonly IIpcStatusProvider _statusProvider;

    public CancelControlOverrideCommandHandler(
        IRuntimeState runtimeState,
        IIpcStatusProvider statusProvider)
    {
        _runtimeState = runtimeState ?? throw new ArgumentNullException(nameof(runtimeState));
        _statusProvider = statusProvider ?? throw new ArgumentNullException(nameof(statusProvider));
    }

    public Type RequestType => typeof(CancelControlOverrideRequest);

    public IpcResponse Handle(IpcRequest request, ClientIdentity identity)
    {
        ArgumentNullException.ThrowIfNull(identity);
        _runtimeState.CancelControlOverride();
        return IpcResponse.Ok(_statusProvider.Build());
    }
}
