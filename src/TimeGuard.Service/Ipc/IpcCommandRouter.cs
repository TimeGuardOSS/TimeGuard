using Microsoft.Extensions.Logging;
using TimeGuard.Ipc;
using TimeGuard.Ipc.Contracts;
using TimeGuard.Service.Security;

namespace TimeGuard.Service.Ipc;

/// <summary>
/// Маршрутизация IPC-запросов по обработчикам: проверка доступа через
/// <see cref="IpcRequestAuthorizer"/>, вызов нужного обработчика, логирование результата
/// и преобразование ошибок в коды <see cref="IpcErrorCodes"/>.
/// </summary>
public sealed class IpcCommandRouter
{
    private readonly Dictionary<Type, IIpcCommandHandler> _handlers;
    private readonly IpcRequestAuthorizer _authorizer;
    private readonly ILogger<IpcCommandRouter> _logger;

    public IpcCommandRouter(
        IEnumerable<IIpcCommandHandler> handlers,
        IPinService pinService,
        ILogger<IpcCommandRouter> logger)
    {
        ArgumentNullException.ThrowIfNull(handlers);
        ArgumentNullException.ThrowIfNull(pinService);
        ArgumentNullException.ThrowIfNull(logger);

        _handlers = new Dictionary<Type, IIpcCommandHandler>();
        foreach (var handler in handlers)
        {
            ArgumentNullException.ThrowIfNull(handler);
            if (!_handlers.TryAdd(handler.RequestType, handler))
            {
                throw new InvalidOperationException(
                    $"Для типа запроса {handler.RequestType.FullName} зарегистрировано несколько обработчиков.");
            }
        }

        _authorizer = new IpcRequestAuthorizer(pinService, logger);
        _logger = logger;
    }

    public IpcResponse Handle(IpcRequest request, ClientIdentity identity)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(identity);

        var accessDenied = _authorizer.Authorize(request, identity);
        if (accessDenied is not null)
        {
            return accessDenied;
        }

        if (!_handlers.TryGetValue(request.GetType(), out var handler))
        {
            _logger.LogWarning(
                "Для IPC-запроса {Command} нет обработчика.",
                request.GetType().Name);
            return IpcResponse.Error(
                IpcErrorCodes.InvalidRequest,
                "Неизвестная команда.");
        }

        try
        {
            var response = handler.Handle(request, identity);
            if (response.Success)
            {
                if (request.LogSuccessfulExecution)
                {
                    _logger.LogInformation(
                        "IPC-команда {Command} выполнена: пользователь {User} (SID {Sid}, сессия {SessionId}).",
                        request.GetType().Name,
                        identity.UserName,
                        identity.Sid,
                        identity.SessionId);
                }
                else
                {
                    _logger.LogDebug(
                        "IPC-команда {Command} выполнена: пользователь {User} (SID {Sid}, сессия {SessionId}).",
                        request.GetType().Name,
                        identity.UserName,
                        identity.Sid,
                        identity.SessionId);
                }
            }
            else
            {
                _logger.LogWarning(
                    "IPC-команда {Command} вернула ошибку {ErrorCode}: пользователь {User} (SID {Sid}).",
                    request.GetType().Name,
                    response.ErrorCode,
                    identity.UserName,
                    identity.Sid);
            }

            return response;
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException or InvalidDataException)
        {
            _logger.LogWarning(
                "Некорректный IPC-запрос {Command} от пользователя {User} (SID {Sid}): {Reason}",
                request.GetType().Name,
                identity.UserName,
                identity.Sid,
                ex.Message);
            return IpcResponse.Error(IpcErrorCodes.InvalidRequest, ex.Message);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogError(
                ex,
                "Ошибка хранилища при выполнении IPC-команды {Command}.",
                request.GetType().Name);
            return IpcResponse.Error(
                IpcErrorCodes.StorageError,
                "Не удалось сохранить изменения на диск.");
        }
        catch (Exception ex)
        {
            _logger.LogError(
                ex,
                "Внутренняя ошибка при выполнении IPC-команды {Command}.",
                request.GetType().Name);
            return IpcResponse.Error(
                IpcErrorCodes.InternalError,
                "Внутренняя ошибка службы.");
        }
    }
}
