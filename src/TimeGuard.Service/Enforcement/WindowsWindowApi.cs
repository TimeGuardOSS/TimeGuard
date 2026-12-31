using System.Runtime.Versioning;

namespace TimeGuard.Service.Enforcement;

/// <summary>Windows-реализация доступа к окнам через user32.dll и запуска помощника в сессии. Требует проверки на VM.</summary>
[SupportedOSPlatform("windows")]
internal sealed class WindowsWindowApi : IWindowsWindowApi
{
    public IReadOnlyList<IntPtr> EnumerateTopLevelWindows() =>
        WindowsWindowNativeMethods.EnumerateTopLevelWindows();

    public int GetWindowProcessId(IntPtr window) =>
        WindowsWindowNativeMethods.GetWindowProcessId(window);

    public bool TryPostCloseMessage(IntPtr window, out int errorCode) =>
        WindowsWindowNativeMethods.TryPostCloseMessage(window, out errorCode);

    public int? GetCurrentSessionId() =>
        WindowsWindowNativeMethods.TryGetSessionId(Environment.ProcessId);

    public int? GetProcessSessionId(int processId) =>
        WindowsWindowNativeMethods.TryGetSessionId(processId);

    public bool TryLaunchCloseHelper(int sessionId, int processId, out int errorCode)
    {
        var executablePath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(executablePath))
        {
            errorCode = 2; // ERROR_FILE_NOT_FOUND
            return false;
        }

        var commandLine = WindowCloseHelper.BuildCommandLine(executablePath, processId);
        return WindowsUserProcessNativeMethods.TryLaunchProcessInUserSession(
            sessionId,
            commandLine,
            out errorCode);
    }
}
