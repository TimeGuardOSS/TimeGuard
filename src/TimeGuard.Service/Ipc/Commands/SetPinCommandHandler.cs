using TimeGuard.Ipc;
using TimeGuard.Ipc.Contracts;
using TimeGuard.Service.Security;

namespace TimeGuard.Service.Ipc.Commands;

/// <summary>
/// Устанавливает PIN при первом запуске или меняет существующий PIN после проверки текущего.
/// Доступно только администратору; формат нового PIN проверяет <see cref="IPinService"/>.
/// </summary>
public sealed class SetPinCommandHandler : IIpcCommandHandler
{
    private readonly IPinService _pinService;
    private readonly IIpcStatusProvider _statusProvider;

    public SetPinCommandHandler(IPinService pinService, IIpcStatusProvider statusProvider)
    {
        ArgumentNullException.ThrowIfNull(pinService);
        ArgumentNullException.ThrowIfNull(statusProvider);

        _pinService = pinService;
        _statusProvider = statusProvider;
    }

    public Type RequestType => typeof(SetPinRequest);

    public IpcResponse Handle(IpcRequest request, ClientIdentity identity)
    {
        ArgumentNullException.ThrowIfNull(identity);
        var setPin = (SetPinRequest)request;
        var result = _pinService.ChangePin(setPin.CurrentPin, setPin.NewPin);

        if (result.Succeeded)
        {
            return IpcResponse.Ok(_statusProvider.Build());
        }

        if (result.Status == PinChangeStatus.LockedOut)
        {
            var retryAfterSeconds = Math.Max(1, (int)Math.Ceiling((result.RetryAfter ?? TimeSpan.Zero).TotalSeconds));
            return IpcResponse.Error(
                IpcErrorCodes.PinLocked,
                $"Слишком много неудачных попыток ввода PIN. Повторите через {retryAfterSeconds} с.");
        }

        return IpcResponse.Error(
            IpcErrorCodes.PinInvalid,
            $"Неверный текущий PIN. Осталось попыток: {result.RemainingAttempts}.");
    }
}
