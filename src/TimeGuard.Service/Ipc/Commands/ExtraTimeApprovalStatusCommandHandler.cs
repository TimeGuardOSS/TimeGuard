using TimeGuard.Ipc;
using TimeGuard.Ipc.Contracts;
using TimeGuard.Service.Telegram;

namespace TimeGuard.Service.Ipc.Commands;

/// <summary>
/// Возвращает статус заявки на дополнительное время с ленивой проверкой срока.
/// Доступен только создателю заявки (по SID) или администратору.
/// </summary>
public sealed class ExtraTimeApprovalStatusCommandHandler : IIpcCommandHandler
{
    private readonly IExtraTimeRequestService _requestService;

    public ExtraTimeApprovalStatusCommandHandler(IExtraTimeRequestService requestService)
    {
        ArgumentNullException.ThrowIfNull(requestService);
        _requestService = requestService;
    }

    public Type RequestType => typeof(ExtraTimeApprovalStatusRequest);

    public IpcResponse Handle(IpcRequest request, ClientIdentity identity)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(identity);

        var statusRequest = (ExtraTimeApprovalStatusRequest)request;
        if (string.IsNullOrWhiteSpace(statusRequest.RequestId))
        {
            return IpcResponse.Error(
                IpcErrorCodes.InvalidRequest,
                "Не указан идентификатор заявки.");
        }

        var view = _requestService.GetRequestStatus(statusRequest.RequestId.Trim());
        if (view is null)
        {
            return IpcResponse.Error(
                IpcErrorCodes.InvalidRequest,
                "Заявка не найдена.");
        }

        if (!IpcAuthorization.CanAccessExtraTimeRequest(identity, view.RequesterSid))
        {
            return IpcResponse.Error(
                IpcErrorCodes.AccessDenied,
                "Статус заявки доступен только её создателю или администратору.");
        }

        return IpcResponse.OkExtraTimeRequest(view.Snapshot);
    }
}
