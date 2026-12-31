using TimeGuard.Ipc.Contracts;

namespace TimeGuard.Cli.Ipc;

/// <summary>Абстракция клиента службы TimeGuard для команд CLI и тестов.</summary>
public interface IIpcClient
{
    Task<IpcResponse> SendAsync(IpcRequest request, CancellationToken cancellationToken = default);
}
