using System.IO.Pipes;

namespace TimeGuard.Service.Ipc;

/// <summary>
/// Заглушка для не-Windows платформ: в рабочей среде служба работает только на Windows,
/// а тесты на Linux подменяют провайдер идентичности.
/// </summary>
public sealed class UnsupportedClientIdentityProvider : IClientIdentityProvider
{
    public ClientIdentity Resolve(NamedPipeServerStream pipe)
    {
        throw new PlatformNotSupportedException(
            "Определение клиента именованного канала поддерживается только на Windows.");
    }
}
