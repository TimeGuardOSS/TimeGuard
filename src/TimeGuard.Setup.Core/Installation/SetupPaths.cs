namespace TimeGuard.Setup.Core.Installation;

/// <summary>
/// Пути установки, данных, ярлыков и временных файлов. Класс только вычисляет пути
/// и не обращается к файловой системе.
/// </summary>
public sealed class SetupPaths
{
    public const string LogsDirectoryName = "logs";

    public SetupPaths(
        string installDirectory,
        string dataDirectory,
        string startMenuProgramsDirectory,
        string publicDesktopDirectory,
        string tempDirectory)
    {
        InstallDirectory = RequireFullPath(installDirectory, nameof(installDirectory));
        DataDirectory = RequireFullPath(dataDirectory, nameof(dataDirectory));
        StartMenuProgramsDirectory = RequireFullPath(startMenuProgramsDirectory, nameof(startMenuProgramsDirectory));
        PublicDesktopDirectory = RequireFullPath(publicDesktopDirectory, nameof(publicDesktopDirectory));
        TempDirectory = RequireFullPath(tempDirectory, nameof(tempDirectory));
    }

    public string InstallDirectory { get; }

    public string DataDirectory { get; }

    public string StartMenuProgramsDirectory { get; }

    public string PublicDesktopDirectory { get; }

    /// <summary>Каталог для временных файлов установщика и журналов установки/удаления.</summary>
    public string TempDirectory { get; }

    public string StartMenuShortcutPath =>
        Path.Combine(StartMenuProgramsDirectory, SetupConstants.StartMenuShortcutFileName);

    public string DesktopShortcutPath =>
        Path.Combine(PublicDesktopDirectory, SetupConstants.DesktopShortcutFileName);

    public string ServiceExePath =>
        Path.Combine(InstallDirectory, SetupConstants.ServiceExeFileName);

    public string AppExePath =>
        Path.Combine(InstallDirectory, SetupConstants.AppExeFileName);

    public string UninstallerExePath =>
        Path.Combine(InstallDirectory, SetupConstants.UninstallerExeFileName);

    public string DataLogsDirectory => Path.Combine(DataDirectory, LogsDirectoryName);

    public string PinFilePath => Path.Combine(DataDirectory, "pin.json");

    public string SettingsFilePath => Path.Combine(DataDirectory, "settings.json");

    public string StateFilePath => Path.Combine(DataDirectory, "state.json");

    /// <summary>Каталоги-кандидаты для журналов установщика: сначала TEMP, затем ProgramData.</summary>
    public IReadOnlyList<string> LogDirectoryCandidates => [TempDirectory, DataLogsDirectory];

    private static string RequireFullPath(string path, string parameterName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path, parameterName);
        return Path.GetFullPath(path);
    }
}
