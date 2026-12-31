using TimeGuard.Setup.Core.Logging;

namespace TimeGuard.Setup.Core.Installation;

/// <summary>
/// Откат изменений неудачной установки (best-effort): служба, ярлыки, запись
/// деинсталляции и каталог установки. PIN не затрагивается.
/// </summary>
internal static class InstallationRollback
{
    public static async Task<bool> RunAsync(
        InstallationRun run,
        IServiceManager services,
        ISystemIntegration system,
        IFileInstaller files)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(system);
        ArgumentNullException.ThrowIfNull(files);

        var log = run.Log;
        if (!run.InstallDirectoryTouched
            && run.CreatedShortcuts.Count == 0
            && !run.ServiceRegistered
            && !run.UninstallRegistered)
        {
            return false;
        }

        log.Warn("Выполняется откат изменений установки (best-effort).");
        log.Info("Откат: PIN не затрагивается.");

        if (run.ServiceStarted || run.ServiceRegistered)
        {
            try
            {
                await services
                    .StopAsync(
                        TimeSpan.FromSeconds(SetupConstants.DefaultServiceStopTimeoutSeconds),
                        log,
                        CancellationToken.None)
                    .ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                log.Warn($"Откат: не удалось остановить службу: {ex.Message}");
            }
        }

        if (run.ServiceRegistered)
        {
            try
            {
                await services
                    .DeleteAsync(
                        TimeSpan.FromSeconds(SetupConstants.DefaultServiceDeleteTimeoutSeconds),
                        log,
                        CancellationToken.None)
                    .ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                log.Warn($"Откат: не удалось удалить службу: {ex.Message}");
            }
        }

        foreach (var shortcutPath in run.CreatedShortcuts)
        {
            try
            {
                system.DeleteShortcut(shortcutPath, log);
            }
            catch (Exception ex)
            {
                log.Warn($"Откат: не удалось удалить ярлык «{shortcutPath}»: {ex.Message}");
            }
        }

        if (run.UninstallRegistered)
        {
            try
            {
                await system
                    .UnregisterUninstallAsync(log, CancellationToken.None)
                    .ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                log.Warn($"Откат: не удалось удалить запись деинсталляции: {ex.Message}");
            }
        }

        if (run.InstallDirectoryTouched)
        {
            try
            {
                files.DeleteDirectory(run.Paths.InstallDirectory);
            }
            catch (Exception ex)
            {
                log.Warn($"Откат: не удалось удалить каталог установки «{run.Paths.InstallDirectory}»: {ex.Message}");
            }
        }

        log.Warn("Откат изменений установки завершён.");
        return true;
    }
}
