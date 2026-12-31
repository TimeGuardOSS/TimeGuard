using TimeGuard.Ipc;
using TimeGuard.Ipc.Client;
using TimeGuard.Ipc.Contracts;

namespace TimeGuard.Agent;

/// <summary>
/// Транспорт агента через постоянное именованное соединение со службой TimeGuard:
/// переиспользует один канал для телеметрии, статуса и команд и переподключается
/// с экспоненциальной задержкой при недоступной службе.
/// </summary>
public sealed class PipeAgentServiceTransport : IAgentServiceTransport, IDisposable, IAsyncDisposable
{
    private readonly IpcPersistentClient _client;

    public PipeAgentServiceTransport(IpcPersistentClient client)
    {
        _client = client ?? throw new ArgumentNullException(nameof(client));
    }

    public PipeAgentServiceTransport(
        string pipeName = IpcProtocol.DefaultPipeName,
        int connectTimeoutMs = 5000)
        : this(new IpcPersistentClient(
            pipeName,
            new IpcPersistentClientOptions { ConnectTimeoutMs = connectTimeoutMs }))
    {
    }

    public Task<IpcResponse> SendAsync(
        IpcRequest request,
        CancellationToken cancellationToken = default) =>
        _client.SendAsync(request, cancellationToken);

    public void Dispose() => _client.Dispose();

    public ValueTask DisposeAsync() => _client.DisposeAsync();
}
