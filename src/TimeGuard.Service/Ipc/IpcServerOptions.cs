using TimeGuard.Ipc;

namespace TimeGuard.Service.Ipc;

/// <summary>Параметры сервера именованного канала службы.</summary>
public sealed class IpcServerOptions
{
    public string PipeName { get; init; } = IpcProtocol.DefaultPipeName;
}
