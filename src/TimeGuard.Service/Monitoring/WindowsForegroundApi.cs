using System.Runtime.Versioning;
using TimeGuard.Windows;

namespace TimeGuard.Service.Monitoring;

/// <summary>
/// Windows-реализация доступа к переднему окну. Работает только в сессии текущего
/// процесса (агент в сессии ребёнка); из сессии 0 службы вернёт null.
/// Требует проверки на Windows VM.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class WindowsForegroundApi : IWindowsForegroundApi
{
    public int CurrentSessionId =>
        WindowsSessionNativeMethods.TryProcessIdToSessionId(Environment.ProcessId, out var sessionId)
            ? sessionId
            : -1;

    public int? GetForegroundProcessId() => WindowsForegroundNativeMethods.GetForegroundProcessId();

    public string? TryGetProcessPath(int processId) =>
        WindowsProcessDetailsNativeMethods.TryGetProcessPath(processId);
}
