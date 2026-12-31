using TimeGuard.Setup.Core.Installation;
using TimeGuard.Setup.Core.Logging;

namespace TimeGuard.Setup.Interop;

/// <summary>
/// Windows-интеграция установщика: icacls, ярлыки, запись деинсталляции в реестр,
/// завершение процессов агента и отложенное удаление каталога установки. Все операции
/// с Windows API спрятаны за seam-интерфейсами; реальные вызовы требуют проверки на Windows VM.
/// </summary>
public sealed class WindowsSystemIntegration : ISystemIntegration
{
    private readonly IProcessRunner _processes;
    private readonly IShortcutWriter _shortcuts;
    private readonly IUninstallRegistry _registry;
    private readonly AgentProcessStopper _agentStopper;
    private readonly ICleanupScriptScheduler _cleanupScheduler;
    private readonly string _icaclsPath;

    public WindowsSystemIntegration()
        : this(
            new ProcessRunner(),
            new ShellLinkShortcutWriter(),
            new WindowsUninstallRegistry(new WindowsRegistryOperations()),
            new AgentProcessStopper(new WindowsAgentProcessApi()),
            new WindowsCleanupScriptScheduler(),
            WindowsToolPaths.IcaclsExePath)
    {
    }

    public WindowsSystemIntegration(
        IProcessRunner processes,
        IShortcutWriter shortcuts,
        IUninstallRegistry registry,
        AgentProcessStopper agentStopper,
        ICleanupScriptScheduler cleanupScheduler,
        string? icaclsPath = null)
    {
        _processes = processes ?? throw new ArgumentNullException(nameof(processes));
        _shortcuts = shortcuts ?? throw new ArgumentNullException(nameof(shortcuts));
        _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        _agentStopper = agentStopper ?? throw new ArgumentNullException(nameof(agentStopper));
        _cleanupScheduler = cleanupScheduler ?? throw new ArgumentNullException(nameof(cleanupScheduler));
        _icaclsPath = string.IsNullOrWhiteSpace(icaclsPath) ? WindowsToolPaths.IcaclsExePath : icaclsPath;
    }

    public async Task ApplyInstallAclAsync(
        string installDirectory,
        ISetupLog log,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(installDirectory);
        ArgumentNullException.ThrowIfNull(log);

        if (OperatingSystem.IsWindows() && !File.Exists(_icaclsPath))
        {
            throw new SetupOperationException($"icacls.exe не найден: {_icaclsPath}");
        }

        log.Info($"Настройка ACL каталога «{installDirectory}» через icacls.");
        await RunIcaclsCheckedAsync(
                [
                    installDirectory,
                    "/inheritance:r",
                    "/grant:r",
                    "*S-1-5-18:(OI)(CI)F",
                    "*S-1-5-32-544:(OI)(CI)F",
                    "*S-1-5-32-545:(OI)(CI)RX",
                ],
                "icacls (каталог установки)",
                cancellationToken)
            .ConfigureAwait(false);

        await RunIcaclsCheckedAsync(
                [
                    Path.Combine(installDirectory, "*"),
                    "/reset",
                    "/T",
                    "/C",
                ],
                "icacls (файлы каталога установки)",
                cancellationToken)
            .ConfigureAwait(false);
    }

    public Task CreateShortcutAsync(
        ShortcutDefinition shortcut,
        ISetupLog log,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(shortcut);
        ArgumentNullException.ThrowIfNull(log);
        cancellationToken.ThrowIfCancellationRequested();

        _shortcuts.Create(shortcut);
        log.Info($"Создан ярлык «{shortcut.ShortcutPath}» -> «{shortcut.TargetPath} {shortcut.Arguments}».");
        return Task.CompletedTask;
    }

    public void DeleteShortcut(string shortcutPath, ISetupLog log)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(shortcutPath);
        ArgumentNullException.ThrowIfNull(log);

        if (!File.Exists(shortcutPath))
        {
            log.Info($"Ярлык отсутствует: «{shortcutPath}».");
            return;
        }

        File.Delete(shortcutPath);
        log.Info($"Ярлык удалён: «{shortcutPath}».");
    }

    public Task RegisterUninstallAsync(
        UninstallRegistrationInfo info,
        ISetupLog log,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(info);
        ArgumentNullException.ThrowIfNull(log);
        cancellationToken.ThrowIfCancellationRequested();

        _registry.Register(info);
        log.Info($"Запись деинсталляции зарегистрирована: версия {info.DisplayVersion}.");
        return Task.CompletedTask;
    }

    public Task UnregisterUninstallAsync(ISetupLog log, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(log);
        cancellationToken.ThrowIfCancellationRequested();

        _registry.Unregister();
        log.Info("Запись деинсталляции удалена из реестра.");
        return Task.CompletedTask;
    }

    public string? GetRegisteredVersion() => _registry.GetRegisteredVersion();

    public Task StopAgentProcessesAsync(
        string installDirectory,
        ISetupLog log,
        CancellationToken cancellationToken = default) =>
        _agentStopper.StopAsync(installDirectory, log, cancellationToken);

    public void ScheduleInstallDirectoryDeletion(string installDirectory, ISetupLog log)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(installDirectory);
        ArgumentNullException.ThrowIfNull(log);

        _cleanupScheduler.Schedule(installDirectory, log.FilePath ?? string.Empty, Environment.ProcessId);
        log.Info("Запущен отложенный скрипт удаления каталога установки после закрытия деинсталлятора.");
    }

    private async Task RunIcaclsCheckedAsync(
        IReadOnlyList<string> arguments,
        string operation,
        CancellationToken cancellationToken)
    {
        var result = await _processes
            .RunAsync(_icaclsPath, arguments, TimeSpan.FromSeconds(60), cancellationToken)
            .ConfigureAwait(false);
        if (result.ExitCode != 0)
        {
            var details = (string.IsNullOrWhiteSpace(result.StandardError) ? result.StandardOutput : result.StandardError).Trim();
            var suffix = string.IsNullOrEmpty(details) ? string.Empty : $": {details}";
            throw new SetupOperationException($"{operation} завершился с кодом {result.ExitCode}{suffix}");
        }
    }
}
