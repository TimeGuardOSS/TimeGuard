using System.Globalization;
using System.Runtime.Versioning;

namespace TimeGuard.Service.Enforcement;

/// <summary>
/// Одноразовый режим запуска TimeGuardSvc.exe в интерактивной сессии пользователя:
/// <c>--close-windows &lt;pid&gt;</c>. В отличие от службы в сессии 0 помощник видит
/// окна рабочего стола пользователя и отправляет им WM_CLOSE. Не запускает хост службы.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class WindowCloseHelper
{
    public const string Argument = "--close-windows";

    public static bool TryRun(string[] args, out int exitCode) =>
        TryRun(args, CloseWindowsInCurrentSession, out exitCode);

    internal static bool TryRun(
        string[] args,
        Func<int, WindowCloseResult> closeWindows,
        out int exitCode)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(closeWindows);

        if (args.Length == 0 || !string.Equals(args[0], Argument, StringComparison.Ordinal))
        {
            exitCode = 0;
            return false;
        }

        if (args.Length != 2
            || !int.TryParse(args[1], NumberStyles.None, CultureInfo.InvariantCulture, out var processId)
            || processId <= 0)
        {
            exitCode = 2;
            return true;
        }

        try
        {
            closeWindows(processId);
            exitCode = 0;
        }
        catch
        {
            exitCode = 1;
        }

        return true;
    }

    public static string BuildCommandLine(string executablePath, int processId)
    {
        if (string.IsNullOrWhiteSpace(executablePath))
        {
            throw new ArgumentException("Путь к исполняемому файлу не может быть пустым.", nameof(executablePath));
        }

        if (processId <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(processId), processId, "Идентификатор процесса должен быть положительным.");
        }

        return $"\"{executablePath}\" {Argument} {processId.ToString(CultureInfo.InvariantCulture)}";
    }

    private static WindowCloseResult CloseWindowsInCurrentSession(int processId) =>
        new WindowsWindowCloser().CloseWindows(processId);
}
