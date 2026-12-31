using System.IO.Pipes;
using Microsoft.Extensions.Logging;
using TimeGuard.Ipc;
using TimeGuard.Ipc.Contracts;
using TimeGuard.Ipc.Framing;
using TimeGuard.Ipc.Serialization;

namespace TimeGuard.Service.Ipc;

/// <summary>
/// Обработка одного подключения именованного канала: чтение кадрированных запросов,
/// однократное определение пользователя после первого кадра, вызов маршрутизатора
/// и отправка ответов. Запросы одного соединения обрабатываются последовательно.
/// </summary>
internal sealed class IpcClientConnection
{
    private readonly IpcCommandRouter _router;
    private readonly IClientIdentityProvider _identityProvider;
    private readonly ILogger _logger;

    public IpcClientConnection(
        IpcCommandRouter router,
        IClientIdentityProvider identityProvider,
        ILogger logger)
    {
        _router = router ?? throw new ArgumentNullException(nameof(router));
        _identityProvider = identityProvider ?? throw new ArgumentNullException(nameof(identityProvider));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public async Task HandleAsync(NamedPipeServerStream pipe, CancellationToken stoppingToken)
    {
        ArgumentNullException.ThrowIfNull(pipe);

        using (pipe)
        {
            try
            {
                ClientIdentity? identity = null;

                while (!stoppingToken.IsCancellationRequested)
                {
                    byte[]? payload;
                    try
                    {
                        payload = await PipeMessageFraming.ReadAsync(
                                pipe,
                                IpcProtocol.MaxMessageBytes,
                                stoppingToken)
                            .ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                    {
                        break;
                    }
                    catch (EndOfStreamException)
                    {
                        break;
                    }
                    catch (InvalidDataException ex)
                    {
                        _logger.LogWarning(ex, "Некорректный кадр IPC-сообщения.");
                        await TryWriteAsync(
                                pipe,
                                IpcResponse.Error(IpcErrorCodes.InvalidRequest, "Некорректный формат IPC-сообщения."),
                                stoppingToken)
                            .ConfigureAwait(false);
                        break;
                    }

                    if (payload is null)
                    {
                        break;
                    }

                    if (identity is null)
                    {
                        // На Windows имперсонация клиента возможна только после чтения
                        // данных из канала, поэтому определяем пользователя после
                        // получения первого запроса (до его обработки).
                        try
                        {
                            identity = _identityProvider.Resolve(pipe);
                        }
                        catch (Exception ex) when (ex is not OperationCanceledException)
                        {
                            _logger.LogError(ex, "Не удалось определить пользователя IPC-клиента.");
                            await TryWriteAsync(
                                    pipe,
                                    IpcResponse.Error(
                                        IpcErrorCodes.AccessDenied,
                                        "Не удалось установить пользователя клиента."),
                                    stoppingToken)
                                .ConfigureAwait(false);
                            break;
                        }
                    }

                    var response = HandlePayload(payload, identity);
                    if (!await TryWriteAsync(pipe, response, stoppingToken).ConfigureAwait(false))
                    {
                        break;
                    }
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                // Штатная остановка службы.
            }
            catch (IOException)
            {
                // Клиент разорвал соединение — это штатная ситуация.
            }
            catch (ObjectDisposedException) when (stoppingToken.IsCancellationRequested)
            {
                // Канал закрыт при остановке службы.
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Ошибка обработки IPC-клиента.");
            }
        }
    }

    private IpcResponse HandlePayload(byte[] payload, ClientIdentity identity)
    {
        try
        {
            var request = IpcMessageSerializer.DeserializeRequest(payload);
            return _router.Handle(request, identity);
        }
        catch (System.Text.Json.JsonException ex)
        {
            _logger.LogWarning(ex, "Некорректный IPC-запрос.");
            return IpcResponse.Error(IpcErrorCodes.InvalidRequest, "Некорректный IPC-запрос.");
        }
    }

    private static async Task<bool> TryWriteAsync(
        NamedPipeServerStream pipe,
        IpcResponse response,
        CancellationToken stoppingToken)
    {
        try
        {
            var bytes = IpcMessageSerializer.SerializeResponse(response);
            await PipeMessageFraming.WriteAsync(pipe, bytes, stoppingToken).ConfigureAwait(false);
            return true;
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            return false;
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
            return false;
        }
    }
}
