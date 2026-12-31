using TimeGuard.Ipc;
using TimeGuard.Ipc.Client;
using TimeGuard.Ipc.Contracts;

namespace TimeGuard.Cli.Ipc;

/// <summary>Клиент именованного канала службы TimeGuard на базе общего <see cref="IpcPipeClient"/>.</summary>
public sealed class PipeIpcClient : IIpcClient
{
    private readonly IpcPipeClient _client;

    public PipeIpcClient(IpcPipeClient client)
    {
        ArgumentNullException.ThrowIfNull(client);
        _client = client;
    }

    public PipeIpcClient(
        string pipeName = IpcProtocol.DefaultPipeName,
        int connectTimeoutMs = 5000)
    {
        _client = new IpcPipeClient(pipeName, connectTimeoutMs);
    }

    public Task<IpcResponse> SendAsync(
        IpcRequest request,
        CancellationToken cancellationToken = default) =>
        _client.SendAsync(request, cancellationToken);
}
