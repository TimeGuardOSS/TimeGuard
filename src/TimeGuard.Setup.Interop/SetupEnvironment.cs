using System.Security.Principal;
using TimeGuard.Setup.Core.Installation;

namespace TimeGuard.Setup.Interop;

/// <summary>Проверка окружения (тестируется подменой без Windows API).</summary>
public interface ISetupEnvironmentProbe
{
    bool Is64BitOperatingSystem { get; }

    bool Is64BitProcess { get; }

    bool IsAdministrator { get; }
}

/// <summary>Реальная проверка окружения Windows (требует проверки на Windows VM).</summary>
public sealed class WindowsSetupEnvironmentProbe : ISetupEnvironmentProbe
{
    public bool Is64BitOperatingSystem => Environment.Is64BitOperatingSystem;

    public bool Is64BitProcess => Environment.Is64BitProcess;

    public bool IsAdministrator
    {
        get
        {
            using var identity = WindowsIdentity.GetCurrent();
            var principal = new WindowsPrincipal(identity);
            return principal.IsInRole(WindowsBuiltInRole.Administrator);
        }
    }
}

/// <summary>Проверка обязательных условий запуска установщика: Windows x64 и права администратора.</summary>
public static class SetupPrerequisites
{
    public static void EnsureSupported(ISetupEnvironmentProbe probe)
    {
        ArgumentNullException.ThrowIfNull(probe);

        if (!probe.Is64BitOperatingSystem || !probe.Is64BitProcess)
        {
            throw new SetupOperationException(
                "TimeGuard поддерживается только в 64-битной Windows (x64).");
        }

        if (!probe.IsAdministrator)
        {
            throw new SetupOperationException(
                "Запустите установщик от имени администратора (подтвердите запрос контроля учётных записей UAC).");
        }
    }
}

/// <summary>Стандартные пути установки и данных TimeGuard на Windows.</summary>
public static class SetupPathsFactory
{
    public static SetupPaths CreateDefault()
    {
        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        if (string.IsNullOrWhiteSpace(programFiles))
        {
            throw new SetupOperationException("Не удалось определить каталог Program Files.");
        }

        var programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        if (string.IsNullOrWhiteSpace(programData))
        {
            throw new SetupOperationException("Не удалось определить каталог ProgramData.");
        }

        var startMenu = Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu);
        var startMenuPrograms = string.IsNullOrWhiteSpace(startMenu)
            ? Path.Combine(programData, "Microsoft", "Windows", "Start Menu", "Programs")
            : Path.Combine(startMenu, "Programs");

        var desktop = Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory);
        if (string.IsNullOrWhiteSpace(desktop))
        {
            desktop = Path.Combine(
                Environment.GetEnvironmentVariable("PUBLIC")
                ?? Environment.GetFolderPath(Environment.SpecialFolder.CommonDocuments),
                "Desktop");
        }

        var temp = Path.Combine(Path.GetTempPath(), SetupConstants.TempDirectoryName);
        return new SetupPaths(
            Path.Combine(programFiles, SetupConstants.InstallDirectoryName),
            Path.Combine(programData, SetupConstants.DataDirectoryName),
            startMenuPrograms,
            desktop,
            temp);
    }
}
