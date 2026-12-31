using System.IO.Pipes;
using System.Runtime.Versioning;
using System.Security.Principal;
using TimeGuard.Windows;

namespace TimeGuard.Service.Ipc;

/// <summary>
/// Определяет Windows-пользователя клиента по имперсонации именованного канала:
/// имя, SID, членство в Administrators и (если удалось) номер сессии.
/// Требует проверки на Windows VM под обычным пользователем и администратором.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsClientIdentityProvider : IClientIdentityProvider
{
    public ClientIdentity Resolve(NamedPipeServerStream pipe)
    {
        ArgumentNullException.ThrowIfNull(pipe);

        var userName = pipe.GetImpersonationUserName();
        string? sid = null;
        var isAdministrator = false;

        pipe.RunAsClient(() =>
        {
            using var identity = WindowsIdentity.GetCurrent();
            sid = identity.User?.Value;
            isAdministrator = WindowsTokenInspector.IsAdministrator(identity);
        });

        var sessionId = WindowsPipeNativeMethods.TryGetClientSessionId(pipe);
        return new ClientIdentity(userName, sid, sessionId, isAdministrator);
    }
}
