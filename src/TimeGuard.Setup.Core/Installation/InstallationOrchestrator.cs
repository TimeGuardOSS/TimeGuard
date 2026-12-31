using TimeGuard.Setup.Core.Installation;
using TimeGuard.Setup.Core.Logging;
using TimeGuard.Setup.Core.Security;

namespace TimeGuard.Setup.Core.Installation;

/// <summary>
/// Явный конвейер установки TimeGuard: шаги идут в порядке
/// <see cref="SetupSteps.Installation"/>, обмениваются состоянием через
/// <see cref="InstallationRun"/>, а откат созданных изменений выполняет
/// <see cref="InstallationRollback"/> при ошибке или отмене.
/// </summary>
public sealed class InstallationOrchestrator
{
    private readonly SetupPaths _paths;
    private readonly IFileInstaller _files;
    private readonly IServiceManager _services;
    private readonly ISystemIntegration _system;
    private readonly ISetupLog _log;
    private readonly IReadOnlyList<IInstallationStep> _steps;

    public InstallationOrchestrator(
        SetupPaths paths,
        IPayloadSource payloadSource,
        IPayloadExtractor extractor,
        IFileInstaller files,
        IServiceManager services,
        ISystemIntegration system,
        IInstallationProbe probe,
        IPinSetter pinSetter,
        ISetupLog log,
        PinSetupService? pinSetup = null)
    {
        _paths = paths ?? throw new ArgumentNullException(nameof(paths));
        _files = files ?? throw new ArgumentNullException(nameof(files));
        _services = services ?? throw new ArgumentNullException(nameof(services));
        _system = system ?? throw new ArgumentNullException(nameof(system));
        _log = log ?? throw new ArgumentNullException(nameof(log));
        ArgumentNullException.ThrowIfNull(payloadSource);
        ArgumentNullException.ThrowIfNull(extractor);
        ArgumentNullException.ThrowIfNull(probe);
        ArgumentNullException.ThrowIfNull(pinSetter);

        _steps =
        [
            new ExtractPayloadStep(payloadSource, extractor, files),
            new PrepareExistingStep(probe, services, system),
            new CopyFilesStep(files),
            new ApplyAclStep(system),
            new RegisterServiceStep(services),
            new StartServiceStep(services),
            new CreateShortcutsStep(system),
            new RegisterUninstallStep(system),
            new SetPinStep(pinSetter, pinSetup ?? new PinSetupService()),
        ];
    }

    public async Task<InstallResult> InstallAsync(
        InstallRequest request,
        IProgress<SetupProgressEvent>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.Version))
        {
            throw new ArgumentException("Версия установки не может быть пустой.", nameof(request));
        }

        var reporter = new InstallationProgressReporter(progress, SetupSteps.Installation);
        var workspace = Path.Combine(_paths.TempDirectory, $"workspace-{Guid.NewGuid():N}");
        var run = new InstallationRun(_paths, request, _log, workspace);

        _log.Info($"Начало установки TimeGuard версии {request.Version}.");
        _log.Info($"Каталог установки: «{_paths.InstallDirectory}».");
        _log.Info($"Каталог данных: «{_paths.DataDirectory}».");
        _log.Info($"Ярлык на рабочем столе: {(request.CreateDesktopShortcut ? "да" : "нет")}.");
        _log.Info($"Установка PIN: {(string.IsNullOrEmpty(request.Pin) ? "нет" : "да")} (значение не записывается в журнал).");

        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            foreach (var step in _steps)
            {
                cancellationToken.ThrowIfCancellationRequested();
                await step.ExecuteAsync(run, reporter, cancellationToken).ConfigureAwait(false);
            }

            _log.Info("Установка TimeGuard завершена успешно.");
            return new InstallResult(
                true,
                null,
                run.PinRequested,
                run.PinSet,
                run.PinMessage,
                RollbackAttempted: false);
        }
        catch (OperationCanceledException)
        {
            _log.Warn("Установка отменена.");
            _ = await InstallationRollback
                .RunAsync(run, _services, _system, _files)
                .ConfigureAwait(false);
            throw;
        }
        catch (Exception ex)
        {
            _log.Error("Ошибка установки TimeGuard.", ex);
            reporter.Failure(reporter.CurrentStep, ex.Message);
            var rolledBack = await InstallationRollback
                .RunAsync(run, _services, _system, _files)
                .ConfigureAwait(false);
            return new InstallResult(
                false,
                $"Установка не выполнена: {ex.Message}",
                run.PinRequested,
                false,
                run.PinMessage,
                RollbackAttempted: rolledBack);
        }
        finally
        {
            try
            {
                if (_files.DirectoryExists(workspace))
                {
                    _files.DeleteDirectory(workspace);
                }
            }
            catch (Exception ex)
            {
                _log.Warn($"Не удалось удалить временный каталог установщика: {ex.Message}");
            }

            reporter.Finish();
        }
    }
}
