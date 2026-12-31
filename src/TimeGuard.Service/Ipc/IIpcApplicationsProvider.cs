using TimeGuard.Ipc.Contracts;

namespace TimeGuard.Service.Ipc;

/// <summary>Собирает снимок недавних и наблюдаемых приложений с их статусами по правилам.</summary>
public interface IIpcApplicationsProvider
{
    IpcApplicationsSnapshot Build();
}
