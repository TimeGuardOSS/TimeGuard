using TimeGuard.Ipc;
using TimeGuard.Ipc.Client;
using TimeGuard.Ipc.Contracts;
using TimeGuard.Setup.Core.Installation;
using TimeGuard.Setup.Core.Logging;

namespace TimeGuard.Setup.Interop;

/// <summary>Отправка одного IPC-запроса (в тестах подменяется без именованного канала).</summary>
public interface IIpcRequestSender
{
    Task<IpcResponse> SendAsync(IpcRequest request, CancellationToken cancellationToken = default);
}

/// <summary>Отправка запроса службе через именованный канал TimeGuard.</summary>
public sealed class PipeIpcRequestSender : IIpcRequestSender
{
    private readonly IpcPipeClient _client;

    public PipeIpcRequestSender(string pipeName = IpcProtocol.DefaultPipeName, int connectTimeoutMs = 2000)
    {
        _client = new IpcPipeClient(pipeName, connectTimeoutMs);
    }

    public Task<IpcResponse> SendAsync(IpcRequest request, CancellationToken cancellationToken = default) =>
        _client.SendAsync(request, cancellationToken);
}

/// <summary>
/// Устанавливает первоначальный PIN запросом <see cref="SetPinRequest"/> (только администратор).
/// Сетевые ошибки и недоступность службы помечаются как повторяемые; отказы службы — нет.
/// Значение PIN никогда не попадает в журнал и сообщения об ошибках.
/// </summary>
public sealed class IpcPinSetter : IPinSetter
{
    private readonly IIpcRequestSender _sender;

    public IpcPinSetter(IIpcRequestSender sender)
    {
        _sender = sender ?? throw new ArgumentNullException(nameof(sender));
    }

    public async Task<PinSetupResult> SetInitialPinAsync(
        string pin,
        ISetupLog log,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(log);
        if (string.IsNullOrEmpty(pin))
        {
            return PinSetupResult.Failed("PIN не задан.");
        }

        IpcResponse response;
        try
        {
            response = await _sender
                .SendAsync(new SetPinRequest { NewPin = pin }, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is TimeoutException
                                       or IOException
                                       or UnauthorizedAccessException
                                       or InvalidOperationException
                                       or System.ComponentModel.Win32Exception)
        {
            return PinSetupResult.Failed($"Служба ещё не принимает подключения: {ex.Message}", retryable: true);
        }

        if (response.Success)
        {
            return PinSetupResult.Success();
        }

        var message = string.IsNullOrWhiteSpace(response.ErrorMessage)
            ? $"Служба вернула ошибку {(string.IsNullOrWhiteSpace(response.ErrorCode) ? "без кода" : response.ErrorCode)}."
            : response.ErrorMessage!;

        var retryable = response.ErrorCode is IpcErrorCodes.StorageError or IpcErrorCodes.InternalError;
        return PinSetupResult.Failed(message, retryable);
    }
}
