using System.ComponentModel;
using System.Runtime.Versioning;
using System.Security;
using System.Security.Principal;
using TimeGuard.Windows;

namespace TimeGuard.Agent.Interop;

/// <summary>
/// Windows-реализация определения текущей сессии и прав пользователя через
/// ProcessIdToSessionId и WindowsIdentity. Требует проверки на Windows VM.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class WindowsSessionRoleApi : IWindowsSessionRoleApi
{
    public int? GetCurrentSessionId() => WindowsSessionNativeMethods.GetCurrentSessionId();

    public WindowsAccountInfo? GetCurrentAccount()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            var userName = identity.Name;
            if (string.IsNullOrWhiteSpace(userName))
            {
                return null;
            }

            return new WindowsAccountInfo(
                userName,
                identity.User?.Value,
                WindowsTokenInspector.IsAdministrator(identity));
        }
        catch (Exception ex) when (ex is ArgumentException
                                       or InvalidOperationException
                                       or SecurityException
                                       or UnauthorizedAccessException
                                       or Win32Exception
                                       or PlatformNotSupportedException)
        {
            return null;
        }
    }
}
