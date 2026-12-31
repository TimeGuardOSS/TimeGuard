using TimeGuard.Ipc.Contracts;

namespace TimeGuard.Service.Ipc.Commands;

/// <summary>Возвращает текущие настройки и статус учёта.</summary>
public sealed class StatusCommandHandler : IIpcCommandHandler
{
    private readonly IIpcStatusProvider _statusProvider;

    public StatusCommandHandler(IIpcStatusProvider statusProvider)
    {
        ArgumentNullException.ThrowIfNull(statusProvider);
        _statusProvider = statusProvider;
    }

    public Type RequestType => typeof(StatusRequest);

    public IpcResponse Handle(IpcRequest request, ClientIdentity identity)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(identity);
        return IpcResponse.Ok(_statusProvider.Build());
    }
}
