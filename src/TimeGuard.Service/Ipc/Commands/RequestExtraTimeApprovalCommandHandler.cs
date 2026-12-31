using TimeGuard.Ipc;
using TimeGuard.Ipc.Contracts;
using TimeGuard.Service.Telegram;

namespace TimeGuard.Service.Ipc.Commands;

/// <summary>
/// Создаёт заявку ребёнка на дополнительное время и отправляет запрос родителю
/// в привязанный чат Telegram. PIN не требуется: заявка сама время не начисляет.
/// </summary>
public sealed class RequestExtraTimeApprovalCommandHandler : IIpcCommandHandler
{
    private readonly IExtraTimeRequestService _requestService;

    public RequestExtraTimeApprovalCommandHandler(IExtraTimeRequestService requestService)
    {
        ArgumentNullException.ThrowIfNull(requestService);
        _requestService = requestService;
    }

    public Type RequestType => typeof(RequestExtraTimeApprovalRequest);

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

        var approval = (RequestExtraTimeApprovalRequest)request;
        try
        {
            var snapshot = _requestService.CreateRequest(
                identity.Sid!,
                identity.UserName,
                approval.Minutes);
            return IpcResponse.OkExtraTimeRequest(snapshot);
        }
        catch (InvalidOperationException ex)
        {
            return IpcResponse.Error(IpcErrorCodes.InvalidRequest, ex.Message);
        }
    }
}
