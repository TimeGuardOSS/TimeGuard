using TimeGuard.Ipc;
using TimeGuard.Ipc.Contracts;
using TimeGuard.Service.Security;

namespace TimeGuard.Service.Ipc.Commands;

/// <summary>
/// Проверяет PIN без выполнения защищённой команды (например, перед открытием окна
/// настроек). Пустой PIN не передаётся в <see cref="IPinService"/> и не расходует
/// попытку; число неверных попыток ограничивает служба.
/// </summary>
public sealed class VerifyPinCommandHandler : IIpcCommandHandler
{
    private readonly IPinService _pinService;

    public VerifyPinCommandHandler(IPinService pinService)
    {
        _pinService = pinService ?? throw new ArgumentNullException(nameof(pinService));
    }

    public Type RequestType => typeof(VerifyPinRequest);

    public IpcResponse Handle(IpcRequest request, ClientIdentity identity)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(identity);
        var verifyPin = (VerifyPinRequest)request;

        if (!_pinService.IsPinSet)
        {
            return IpcResponse.Error(IpcErrorCodes.PinRequired, "PIN не задан.");
        }

        if (string.IsNullOrWhiteSpace(verifyPin.Pin))
        {
            return IpcResponse.Error(IpcErrorCodes.PinRequired, "Введите PIN.");
        }

        var result = _pinService.Verify(verifyPin.Pin);
        if (result.Succeeded)
        {
            return IpcResponse.Accepted();
        }

        if (result.Status == PinVerificationStatus.LockedOut)
        {
            var retryAfterSeconds = Math.Max(1, (int)Math.Ceiling((result.RetryAfter ?? TimeSpan.Zero).TotalSeconds));
            return IpcResponse.Error(
                IpcErrorCodes.PinLocked,
                $"Слишком много неудачных попыток ввода PIN. Повторите через {retryAfterSeconds} с.");
        }

        if (result.Status == PinVerificationStatus.Invalid)
        {
            return IpcResponse.Error(
                IpcErrorCodes.PinInvalid,
                $"Неверный PIN. Осталось попыток: {result.RemainingAttempts}.");
        }

        return IpcResponse.Error(IpcErrorCodes.PinRequired, "PIN не задан.");
    }
}
