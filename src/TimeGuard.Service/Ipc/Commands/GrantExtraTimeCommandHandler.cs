using TimeGuard.Ipc.Contracts;
using TimeGuard.Service.Runtime;
using TimeGuard.Service.Telegram;

namespace TimeGuard.Service.Ipc.Commands;

/// <summary>
/// Начисляет дополнительное время на текущий логический день (15 минут по умолчанию)
/// и отменяет активную заявку, чтобы родитель не одобрил время повторно через Telegram.
/// </summary>
public sealed class GrantExtraTimeCommandHandler : IIpcCommandHandler
{
    private const int MaxMinutes = 24 * 60;

    private readonly IRuntimeState _runtimeState;
    private readonly IIpcStatusProvider _statusProvider;
    private readonly IExtraTimeRequestService _requestService;

    public GrantExtraTimeCommandHandler(
        IRuntimeState runtimeState,
        IIpcStatusProvider statusProvider,
        IExtraTimeRequestService requestService)
    {
        ArgumentNullException.ThrowIfNull(runtimeState);
        ArgumentNullException.ThrowIfNull(statusProvider);
        ArgumentNullException.ThrowIfNull(requestService);

        _runtimeState = runtimeState;
        _statusProvider = statusProvider;
        _requestService = requestService;
    }

    public Type RequestType => typeof(GrantExtraTimeRequest);

    public IpcResponse Handle(IpcRequest request, ClientIdentity identity)
    {
        ArgumentNullException.ThrowIfNull(identity);
        var grant = (GrantExtraTimeRequest)request;
        if (grant.Minutes is <= 0 or > MaxMinutes)
        {
            throw new ArgumentOutOfRangeException(
                nameof(request),
                grant.Minutes,
                $"Дополнительное время должно быть от 1 до {MaxMinutes} минут.");
        }

        // Сначала отменяем ожидающую заявку, чтобы нажатие в Telegram не успело
        // начислить дополнительное время параллельно с локальной выдачей.
        _requestService.CancelActiveRequestsForLocalGrant();
        _runtimeState.GrantExtraTime(TimeSpan.FromMinutes(grant.Minutes));
        return IpcResponse.Ok(_statusProvider.Build());
    }
}
