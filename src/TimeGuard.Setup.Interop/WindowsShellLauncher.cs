using System.ComponentModel;
using System.Diagnostics;
using TimeGuard.Setup.Core.Installation;

namespace TimeGuard.Setup.Interop;

/// <summary>Открывает журнал и запускает приложение настроек через оболочку Windows.</summary>
public sealed class WindowsShellLauncher : IShellLauncher
{
    public void OpenFile(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        Start(new ProcessStartInfo(filePath) { UseShellExecute = true });
    }

    public void StartApplication(string executablePath, string arguments)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(executablePath);
        var startInfo = new ProcessStartInfo(executablePath)
        {
            UseShellExecute = true,
            Arguments = arguments ?? string.Empty,
            WorkingDirectory = Path.GetDirectoryName(executablePath) ?? string.Empty,
        };
        Start(startInfo);
    }

    private static void Start(ProcessStartInfo startInfo)
    {
        try
        {
            using var process = Process.Start(startInfo);
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            throw new SetupOperationException($"Не удалось запустить «{startInfo.FileName}»: {ex.Message}", ex);
        }
    }
}
