using System.Runtime.Versioning;

namespace TimeGuard.Service.Monitoring;

/// <summary>
/// Windows-реализация источника сведений о процессе поверх
/// <see cref="WindowsProcessDetailsNativeMethods"/>. Требует проверки на Windows VM.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class WindowsProcessDetailsSource : IWindowsProcessDetailsSource
{
    public WindowsProcessDetails ResolveProcessDetails(int processId) =>
        WindowsProcessDetailsNativeMethods.ResolveProcessDetails(processId);

    public DateTimeOffset? TryGetStartTime(int processId) =>
        WindowsProcessDetailsNativeMethods.TryGetStartTime(processId);
}
