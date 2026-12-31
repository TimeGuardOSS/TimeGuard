using System.IO.Pipes;
using TimeGuard.Ipc.Contracts;

namespace TimeGuard.Ipc.Client;

/// <summary>
/// Клиент именованного канала службы TimeGuard для одиночных запросов (CLI, установщик).
/// Для длительной работы агента используется <see cref="IpcPersistentClient"/>.
/// </summary>
public sealed class IpcPipeClient
{
    private readonly string _pipeName;
    private readonly int _connectTimeoutMs;

    public IpcPipeClient(string pipeName = IpcProtocol.DefaultPipeName, int connectTimeoutMs = 5000)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pipeName);
        if (connectTimeoutMs <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(connectTimeoutMs), connectTimeoutMs, "Таймаут должен быть положительным.");
        }

        _pipeName = pipeName;
        _connectTimeoutMs = connectTimeoutMs;
    }

    public string PipeName => _pipeName;

    /// <summary>Отправляет один запрос и читает ответ службы.</summary>
    public async Task<IpcResponse> SendAsync(
        IpcRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        await using var pipe = new NamedPipeClientStream(
            ".",
            _pipeName,
            PipeDirection.InOut,
            PipeOptions.Asynchronous);

        await pipe.ConnectAsync(_connectTimeoutMs, cancellationToken).ConfigureAwait(false);

        return await IpcStreamExchange.ExchangeAsync(pipe, request, cancellationToken).ConfigureAwait(false);
    }
}
