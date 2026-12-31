namespace TimeGuard.Setup.Core.Installation;

/// <summary>Параметры создаваемого ярлыка.</summary>
public sealed record ShortcutDefinition(
    string ShortcutPath,
    string TargetPath,
    string Arguments,
    string WorkingDirectory,
    string Description);

/// <summary>Данные записи TimeGuard в «Приложения и возможности» Windows.</summary>
public sealed record UninstallRegistrationInfo(
    string DisplayName,
    string DisplayVersion,
    string Publisher,
    string InstallLocation,
    string DisplayIconPath,
    string UninstallerPath);

/// <summary>
/// Интеграция с системой, специфичная для Windows: ACL, ярлыки, запись деинсталляции,
/// процессы агента и отложенное удаление каталога установки. Реализация — в Interop.
/// </summary>
public interface ISystemIntegration
{
    Task ApplyInstallAclAsync(
        string installDirectory,
        Logging.ISetupLog log,
        CancellationToken cancellationToken = default);

    Task CreateShortcutAsync(
        ShortcutDefinition shortcut,
        Logging.ISetupLog log,
        CancellationToken cancellationToken = default);

    void DeleteShortcut(string shortcutPath, Logging.ISetupLog log);

    Task RegisterUninstallAsync(
        UninstallRegistrationInfo info,
        Logging.ISetupLog log,
        CancellationToken cancellationToken = default);

    Task UnregisterUninstallAsync(
        Logging.ISetupLog log,
        CancellationToken cancellationToken = default);

    string? GetRegisteredVersion();

    Task StopAgentProcessesAsync(
        string installDirectory,
        Logging.ISetupLog log,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Планирует удаление каталога установки после выхода процесса деинсталлятора
    /// (файлы запущенного деинсталлятора в этот момент ещё заняты).
    /// </summary>
    void ScheduleInstallDirectoryDeletion(
        string installDirectory,
        Logging.ISetupLog log);
}
