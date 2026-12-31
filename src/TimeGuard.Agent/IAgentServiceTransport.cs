using TimeGuard.Ipc.Contracts;

namespace TimeGuard.Agent;

/// <summary>
/// Транспорт одного IPC-запроса к службе TimeGuard. В рабочем агенте поверх
/// именованного канала, в тестах подменяется fake-транспортом.
/// </summary>
public interface IAgentServiceTransport
{
    Task<IpcResponse> SendAsync(IpcRequest request, CancellationToken cancellationToken = default);
}
