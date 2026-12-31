namespace TimeGuard.Setup.Core.Installation;

/// <summary>Общие имена и подписи продукта, используемые установщиком и деинсталлятором.</summary>
public static class SetupConstants
{
    public const string Publisher = "TimeGuard";

    public const string ServiceName = "TimeGuardSvc";
    public const string ServiceDisplayName = "TimeGuard Service";
    public const string ServiceDescription = "TimeGuard parental control service.";

    public const string InstallDirectoryName = "TimeGuard";
    public const string DataDirectoryName = "TimeGuard";
    public const string TempDirectoryName = "TimeGuard";

    public const string ServiceExeFileName = "TimeGuardSvc.exe";
    public const string AppExeFileName = "TimeGuard.App.exe";
    public const string CliExeFileName = "TimeGuardCli.exe";
    public const string UninstallerExeFileName = "TimeGuardUninstall.exe";

    public const string StartMenuShortcutFileName = "TimeGuard.lnk";
    public const string DesktopShortcutFileName = "TimeGuard.lnk";
    public const string ShortcutDescription = "Настройки TimeGuard";
    public const string SettingsArguments = "--settings";

    public const string UninstallRegistrySubKey =
        @"Software\Microsoft\Windows\CurrentVersion\Uninstall\TimeGuard";
    public const string UninstallEntryDisplayName = "TimeGuard";

    public const string ManifestFileName = "manifest.json";
    public const string AppDirectoryInPayload = "app";

    public const int DefaultServiceStartTimeoutSeconds = 90;
    public const int DefaultServiceStopTimeoutSeconds = 30;
    public const int DefaultServiceDeleteTimeoutSeconds = 15;

    public static IReadOnlyList<string> RequiredInstallFiles { get; } =
    [
        ServiceExeFileName,
        AppExeFileName,
        CliExeFileName,
        UninstallerExeFileName,
    ];
}
