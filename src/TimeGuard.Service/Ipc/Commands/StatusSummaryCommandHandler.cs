using TimeGuard.Ipc.Contracts;

namespace TimeGuard.Service.Ipc.Commands;

/// <summary>Возвращает облегчённый статус учёта для периодического опроса агентом.</summary>
public sealed class StatusSummaryCommandHandler : IIpcCommandHandler
{
    private readonly IIpcStatusProvider _statusProvider;

    public StatusSummaryCommandHandler(IIpcStatusProvider statusProvider)
    {
        ArgumentNullException.ThrowIfNull(statusProvider);
        _statusProvider = statusProvider;
    }

    public Type RequestType => typeof(StatusSummaryRequest);

    public IpcResponse Handle(IpcRequest request, ClientIdentity identity)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(identity);
        return IpcResponse.OkSummary(_statusProvider.BuildSummary());
    }
}
