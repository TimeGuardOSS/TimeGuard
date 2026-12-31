using TimeGuard.Ipc;
using TimeGuard.Ipc.Contracts;
using TimeGuard.Service.Telegram;

namespace TimeGuard.Service.Ipc.Commands;

/// <summary>
/// Отменяет ожидающую заявку ребёнка на дополнительное время и обновляет её карточку
/// в Telegram. Доступно только создателю заявки или администратору.
/// </summary>
public sealed class CancelExtraTimeApprovalCommandHandler : IIpcCommandHandler
{
    private readonly IExtraTimeRequestService _requestService;

    public CancelExtraTimeApprovalCommandHandler(IExtraTimeRequestService requestService)
    {
        ArgumentNullException.ThrowIfNull(requestService);
        _requestService = requestService;
    }

    public Type RequestType => typeof(CancelExtraTimeApprovalRequest);

    public IpcResponse Handle(IpcRequest request, ClientIdentity identity)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(identity);

        if (!IpcAuthorization.IsAuthenticated(identity))
        {
            return IpcResponse.Error(
                IpcErrorCodes.AccessDenied,
                "Не удалось установить пользователя клиента.");
        }

        var cancel = (CancelExtraTimeApprovalRequest)request;
        if (string.IsNullOrWhiteSpace(cancel.RequestId))
        {
            return IpcResponse.Error(
                IpcErrorCodes.InvalidRequest,
                "Не указан идентификатор заявки.");
        }

        try
        {
            var snapshot = _requestService.CancelRequest(cancel.RequestId.Trim(), identity.Sid!);
            return IpcResponse.OkExtraTimeRequest(snapshot);
        }
        catch (InvalidOperationException ex)
        {
            return IpcResponse.Error(IpcErrorCodes.InvalidRequest, ex.Message);
        }
    }
}
