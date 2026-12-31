using System.Runtime.Versioning;

namespace TimeGuard.Agent.Interop;

/// <summary>
/// Windows-реализация доступа к переднему окну текущей сессии.
/// Требует проверки на Windows VM.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class WindowsForegroundApplicationApi : IWindowsForegroundApplicationApi
{
    public int? GetForegroundProcessId() =>
        WindowsForegroundApplicationNativeMethods.GetForegroundProcessId();

    public string? TryGetProcessPath(int processId) =>
        WindowsForegroundApplicationNativeMethods.TryGetProcessPath(processId);
}
