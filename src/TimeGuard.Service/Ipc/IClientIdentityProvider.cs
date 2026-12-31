using System.IO.Pipes;

namespace TimeGuard.Service.Ipc;

/// <summary>Определение пользователя и прав клиента, подключившегося к именованному каналу.</summary>
public interface IClientIdentityProvider
{
    ClientIdentity Resolve(NamedPipeServerStream pipe);
}
