using TimeGuard.Ipc.Contracts;
using TimeGuard.Service.Runtime;

namespace TimeGuard.Service.Ipc.Commands;

/// <summary>Выдаёт безлимит на текущий логический день и возвращает обновлённый статус.</summary>
public sealed class GrantBonusDayCommandHandler : IIpcCommandHandler
{
    private readonly IRuntimeState _runtimeState;
    private readonly IIpcStatusProvider _statusProvider;

    public GrantBonusDayCommandHandler(
        IRuntimeState runtimeState,
        IIpcStatusProvider statusProvider)
    {
        _runtimeState = runtimeState ?? throw new ArgumentNullException(nameof(runtimeState));
        _statusProvider = statusProvider ?? throw new ArgumentNullException(nameof(statusProvider));
    }

    public Type RequestType => typeof(GrantBonusDayRequest);

    public IpcResponse Handle(IpcRequest request, ClientIdentity identity)
    {
        ArgumentNullException.ThrowIfNull(identity);
        _runtimeState.GrantBonusDay();
        return IpcResponse.Ok(_statusProvider.Build());
    }
}
