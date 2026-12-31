using System.Text;
using TimeGuard.Setup.Core.Installation;
using TimeGuard.Setup.Core.Logging;

namespace TimeGuard.Setup.Interop;

/// <summary>Запуск отложенного скрипта удаления каталога после выхода деинсталлятора.</summary>
public interface ICleanupScriptScheduler
{
    void Schedule(string installDirectory, string logPath, int processId);
}

/// <summary>
/// Пишет временный PowerShell-скрипт (UTF-8 с BOM для Windows PowerShell 5.1) и запускает его
/// скрыто. Скрипт ждёт завершения процесса деинсталлятора, удаляет каталог установки и
/// дописывает итог в журнал. Требует проверки на Windows VM.
/// </summary>
public sealed class WindowsCleanupScriptScheduler : ICleanupScriptScheduler
{
    private readonly string _tempDirectory;
    private readonly string _powershellPath;
    private readonly IHiddenProcessLauncher _launcher;
    private readonly TimeProvider _timeProvider;

    public WindowsCleanupScriptScheduler(
        string? tempDirectory = null,
        string? powershellPath = null,
        IHiddenProcessLauncher? launcher = null,
        TimeProvider? timeProvider = null)
    {
        _tempDirectory = string.IsNullOrWhiteSpace(tempDirectory)
            ? Path.Combine(Path.GetTempPath(), SetupConstants.TempDirectoryName)
            : Path.GetFullPath(tempDirectory);
        _powershellPath = string.IsNullOrWhiteSpace(powershellPath)
            ? WindowsToolPaths.PowerShellExePath
            : powershellPath;
        _launcher = launcher ?? new ProcessRunner();
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public void Schedule(string installDirectory, string logPath, int processId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(installDirectory);
        ArgumentNullException.ThrowIfNull(logPath);

        Directory.CreateDirectory(_tempDirectory);
        var scriptName = $"{CleanupScriptBuilder.ScriptFileNamePrefix}{processId}-{Guid.NewGuid():N}.ps1";
        var scriptPath = Path.Combine(_tempDirectory, scriptName);
        File.WriteAllText(scriptPath, CleanupScriptBuilder.Build(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));

        var arguments = new List<string>
        {
            "-NoProfile",
            "-NonInteractive",
            "-ExecutionPolicy", "Bypass",
            "-WindowStyle", "Hidden",
            "-File", scriptPath,
            "-ProcessId", processId.ToString(System.Globalization.CultureInfo.InvariantCulture),
            "-Directory", Path.GetFullPath(installDirectory),
            "-LogPath", logPath,
        };

        try
        {
            _launcher.StartHidden(_powershellPath, arguments);
        }
        catch
        {
            try
            {
                File.Delete(scriptPath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                System.Diagnostics.Debug.WriteLine(
                    $"TimeGuard Setup: не удалось удалить временный скрипт очистки: {ex.Message}");
            }

            throw;
        }
    }
}
