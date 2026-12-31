using Microsoft.Extensions.Logging;
using TimeGuard.Ipc;
using TimeGuard.Ipc.Contracts;
using TimeGuard.Service.Security;

namespace TimeGuard.Service.Ipc;

/// <summary>
/// Проверка доступа IPC-запроса: опознан ли клиент, поддерживается ли версия
/// протокола, хватает ли прав администратора и, для защищённых команд обычного
/// пользователя, подтверждён ли PIN с ограничением попыток.
/// </summary>
internal sealed class IpcRequestAuthorizer
{
    private readonly IPinService _pinService;
    private readonly ILogger _logger;

    public IpcRequestAuthorizer(IPinService pinService, ILogger logger)
    {
        _pinService = pinService ?? throw new ArgumentNullException(nameof(pinService));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <summary>
    /// Возвращает ответ с отказом, если запрос не разрешён клиенту, или <c>null</c>,
    /// если запрос можно передавать обработчику.
    /// </summary>
    public IpcResponse? Authorize(IpcRequest request, ClientIdentity identity)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(identity);

        if (!IpcAuthorization.IsAuthenticated(identity))
        {
            _logger.LogWarning(
                "IPC-запрос {Command} отклонён: не удалось определить SID клиента (пользователь {User}).",
                request.GetType().Name,
                identity.UserName);
            return IpcResponse.Error(
                IpcErrorCodes.AccessDenied,
                "Не удалось установить пользователя клиента.");
        }

        if (request.ProtocolVersion != IpcProtocol.Version)
        {
            _logger.LogWarning(
                "IPC-запрос {Command} отклонён: версия протокола {Actual}, ожидается {Expected}.",
                request.GetType().Name,
                request.ProtocolVersion,
                IpcProtocol.Version);
            return IpcResponse.Error(
                IpcErrorCodes.ProtocolMismatch,
                $"Версия протокола IPC {request.ProtocolVersion} не поддерживается (ожидается {IpcProtocol.Version}).");
        }

        return CheckAccess(request, identity);
    }

    private IpcResponse? CheckAccess(IpcRequest request, ClientIdentity identity)
    {
        if (IpcAuthorization.CanExecute(identity, request))
        {
            return null;
        }

        if (request.AccessLevel == IpcAccessLevel.Administrator)
        {
            _logger.LogWarning(
                "IPC-команда {Command} запрещена пользователю {User} (SID {Sid}, сессия {SessionId}): " +
                "требуются права администратора.",
                request.GetType().Name,
                identity.UserName,
                identity.Sid,
                identity.SessionId);
            return IpcResponse.Error(
                IpcErrorCodes.AccessDenied,
                "Команда доступна только администратору.");
        }

        if (!_pinService.IsPinSet)
        {
            _logger.LogWarning(
                "IPC-команда {Command} запрещена пользователю {User} (SID {Sid}, сессия {SessionId}): " +
                "требуются права администратора или настроенный PIN.",
                request.GetType().Name,
                identity.UserName,
                identity.Sid,
                identity.SessionId);
            return IpcResponse.Error(
                IpcErrorCodes.AccessDenied,
                "Команда доступна администратору или требует настроенного PIN.");
        }

        var pin = (request as PinProtectedRequest)?.Pin;
        if (string.IsNullOrEmpty(pin))
        {
            _logger.LogWarning(
                "IPC-команда {Command} требует PIN: пользователь {User} (SID {Sid}, сессия {SessionId}).",
                request.GetType().Name,
                identity.UserName,
                identity.Sid,
                identity.SessionId);
            return IpcResponse.Error(
                IpcErrorCodes.PinRequired,
                "Для этой операции требуется PIN.");
        }

        var result = _pinService.Verify(pin);
        if (result.Succeeded)
        {
            _logger.LogInformation(
                "PIN подтверждён для IPC-команды {Command}: пользователь {User} (SID {Sid}, сессия {SessionId}).",
                request.GetType().Name,
                identity.UserName,
                identity.Sid,
                identity.SessionId);
            return null;
        }

        if (result.Status == PinVerificationStatus.LockedOut)
        {
            var retryAfterSeconds = Math.Max(1, (int)Math.Ceiling((result.RetryAfter ?? TimeSpan.Zero).TotalSeconds));
            _logger.LogWarning(
                "IPC-команда {Command} отклонена: PIN временно заблокирован, повтор через {RetryAfterSeconds} с; " +
                "пользователь {User} (SID {Sid}, сессия {SessionId}).",
                request.GetType().Name,
                retryAfterSeconds,
                identity.UserName,
                identity.Sid,
                identity.SessionId);
            return IpcResponse.Error(
                IpcErrorCodes.PinLocked,
                $"Слишком много неудачных попыток ввода PIN. Повторите через {retryAfterSeconds} с.");
        }

        _logger.LogWarning(
            "IPC-команда {Command} отклонена: неверный PIN, осталось попыток {RemainingAttempts}; " +
            "пользователь {User} (SID {Sid}, сессия {SessionId}).",
            request.GetType().Name,
            result.RemainingAttempts,
            identity.UserName,
            identity.Sid,
            identity.SessionId);
        return IpcResponse.Error(
            IpcErrorCodes.PinInvalid,
            $"Неверный PIN. Осталось попыток: {result.RemainingAttempts}.");
    }
}
