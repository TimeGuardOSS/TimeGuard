using TimeGuard.Setup.Core.Logging;

namespace TimeGuard.Setup.Core.Installation;

/// <summary>
/// Удаление TimeGuard: остановка и удаление службы, завершение процессов агента,
/// удаление ярлыков, записи деинсталляции, данных (опционально) и отложенное удаление
/// каталога установки после выхода процесса деинсталлятора.
/// </summary>
public sealed class UninstallationOrchestrator
{
    private readonly SetupPaths _paths;
    private readonly IServiceManager _services;
    private readonly ISystemIntegration _system;
    private readonly IFileInstaller _files;
    private readonly ISetupLog _log;
    private readonly string _expectedDataDirectory;

    public UninstallationOrchestrator(
        SetupPaths paths,
        IServiceManager services,
        ISystemIntegration system,
        IFileInstaller files,
        ISetupLog log,
        string? expectedDataDirectory = null)
    {
        _paths = paths ?? throw new ArgumentNullException(nameof(paths));
        _services = services ?? throw new ArgumentNullException(nameof(services));
        _system = system ?? throw new ArgumentNullException(nameof(system));
        _files = files ?? throw new ArgumentNullException(nameof(files));
        _log = log ?? throw new ArgumentNullException(nameof(log));

        var defaultExpected = Path.GetFullPath(
            Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                SetupConstants.DataDirectoryName));
        _expectedDataDirectory = Path.GetFullPath(expectedDataDirectory ?? defaultExpected);
    }

    public async Task<UninstallResult> UninstallAsync(
        UninstallRequest request,
        IProgress<SetupProgressEvent>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var reporter = new StepReporter(progress, SetupSteps.Uninstallation);

        _log.Info("Начало удаления TimeGuard.");
        _log.Info($"Каталог установки: «{_paths.InstallDirectory}».");
        _log.Info($"Данные и настройки: {(request.RemoveData ? "удалить" : "сохранить")} («{_paths.DataDirectory}»).");

        var serviceExistsAtStart = false;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();

            // 1. Остановка службы.
            reporter.Begin(SetupStepKind.StopService);
            serviceExistsAtStart = _services.Exists();
            if (!serviceExistsAtStart)
            {
                reporter.Skip(SetupStepKind.StopService, "Служба не установлена");
                _log.Info("Служба TimeGuardSvc не найдена — шаг остановки пропущен.");
            }
            else
            {
                await _services
                    .StopAsync(TimeSpan.FromSeconds(SetupConstants.DefaultServiceStopTimeoutSeconds), _log, cancellationToken)
                    .ConfigureAwait(false);
                reporter.Complete(SetupStepKind.StopService, "Служба остановлена");
                _log.Info("Служба TimeGuardSvc остановлена.");
            }

            // 2. Удаление службы из SCM.
            reporter.Begin(SetupStepKind.DeleteService);
            if (!serviceExistsAtStart)
            {
                reporter.Skip(SetupStepKind.DeleteService, "Служба не установлена");
            }
            else
            {
                await _services
                    .DeleteAsync(TimeSpan.FromSeconds(SetupConstants.DefaultServiceDeleteTimeoutSeconds), _log, cancellationToken)
                    .ConfigureAwait(false);
                reporter.Complete(SetupStepKind.DeleteService, "Служба удалена");
                _log.Info("Служба TimeGuardSvc удалена из SCM.");
            }

            // 3. Завершение процессов агента только из каталога установки.
            reporter.Begin(SetupStepKind.StopAgents);
            await _system.StopAgentProcessesAsync(_paths.InstallDirectory, _log, cancellationToken).ConfigureAwait(false);
            reporter.Complete(SetupStepKind.StopAgents, "Процессы агента завершены");
            _log.Info("Процессы агента из каталога установки завершены (если были запущены).");

            // 4. Удаление ярлыков.
            reporter.Begin(SetupStepKind.RemoveShortcuts);
            TryDeleteShortcut(_paths.StartMenuShortcutPath);
            TryDeleteShortcut(_paths.DesktopShortcutPath);
            reporter.Complete(SetupStepKind.RemoveShortcuts, "Ярлыки удалены");
            _log.Info("Ярлыки TimeGuard удалены.");

            // 5. Удаление записи из «Приложений и возможностей».
            reporter.Begin(SetupStepKind.RemoveUninstallEntry);
            await _system.UnregisterUninstallAsync(_log, cancellationToken).ConfigureAwait(false);
            reporter.Complete(SetupStepKind.RemoveUninstallEntry, "Запись удалена");
            _log.Info("Запись деинсталляции удалена из реестра.");

            // 6. Удаление данных и настроек (только при явном выборе и только точный путь ProgramData\TimeGuard).
            reporter.Begin(SetupStepKind.RemoveData);
            if (!request.RemoveData)
            {
                reporter.Skip(SetupStepKind.RemoveData, "Данные, статистика и PIN сохранены");
                _log.Info($"Данные сохранены в «{_paths.DataDirectory}».");
            }
            else
            {
                var actualDataDirectory = Path.GetFullPath(_paths.DataDirectory);
                if (!string.Equals(actualDataDirectory, _expectedDataDirectory, StringComparison.OrdinalIgnoreCase))
                {
                    throw new SetupOperationException(
                        $"Отказ удаления данных: путь «{actualDataDirectory}» не совпадает с ожидаемым «{_expectedDataDirectory}».");
                }

                _files.DeleteDirectory(actualDataDirectory);
                reporter.Complete(SetupStepKind.RemoveData, "Данные, статистика и PIN удалены");
                _log.Info($"Каталог данных удалён: «{actualDataDirectory}».");
            }

            // 7. Отложенное удаление каталога установки после выхода деинсталлятора.
            reporter.Begin(SetupStepKind.ScheduleFileCleanup);
            if (!_files.DirectoryExists(_paths.InstallDirectory))
            {
                reporter.Skip(SetupStepKind.ScheduleFileCleanup, "Каталог установки уже отсутствует");
                _log.Info("Каталог установки уже отсутствует.");
            }
            else
            {
                _system.ScheduleInstallDirectoryDeletion(_paths.InstallDirectory, _log);
                reporter.Complete(SetupStepKind.ScheduleFileCleanup, "Удаление выполнится после закрытия окна");
                _log.Info("Запланировано удаление каталога установки после выхода деинсталлятора.");
            }

            _log.Info("Удаление TimeGuard завершено успешно.");
            return new UninstallResult(true, null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Error("Ошибка удаления TimeGuard.", ex);
            reporter.Failure(reporter.CurrentStep, ex.Message);
            return new UninstallResult(false, $"Удаление не выполнено: {ex.Message}");
        }
        finally
        {
            reporter.Finish();
        }
    }

    private void TryDeleteShortcut(string path)
    {
        try
        {
            _system.DeleteShortcut(path, _log);
        }
        catch (Exception ex)
        {
            _log.Warn($"Не удалось удалить ярлык «{path}»: {ex.Message}");
        }
    }

    private sealed class StepReporter
    {
        private readonly IProgress<SetupProgressEvent>? _progress;
        private readonly IReadOnlyList<SetupStepDefinition> _steps;
        private readonly Dictionary<SetupStepKind, SetupStepStatus> _statuses = new();

        public StepReporter(IProgress<SetupProgressEvent>? progress, IReadOnlyList<SetupStepDefinition> steps)
        {
            _progress = progress;
            _steps = steps;
            foreach (var step in steps)
            {
                _statuses[step.Kind] = SetupStepStatus.Pending;
            }
        }

        public SetupStepKind CurrentStep { get; private set; }

        public void Begin(SetupStepKind step)
        {
            CurrentStep = step;
            Report(step, SetupStepStatus.Running, 0, null);
        }

        public void Complete(SetupStepKind step, string? detail) =>
            Report(step, SetupStepStatus.Succeeded, 1, detail);

        public void Skip(SetupStepKind step, string? detail) =>
            Report(step, SetupStepStatus.Skipped, 1, detail);

        public void Failure(SetupStepKind step, string? detail)
        {
            if (step == default)
            {
                return;
            }

            Report(step, SetupStepStatus.Failed, 0, detail);
        }

        private void Report(SetupStepKind step, SetupStepStatus status, double stepFraction, string? detail)
        {
            _statuses[step] = status;
            var overall = ComputeOverall();
            _progress?.Report(SetupProgressEvent.ForStep(step, status, stepFraction, overall, detail));
        }

        private double ComputeOverall()
        {
            if (_steps.Count == 0)
            {
                return 0;
            }

            var sum = 0.0;
            foreach (var step in _steps)
            {
                sum += _statuses[step.Kind] switch
                {
                    SetupStepStatus.Succeeded or SetupStepStatus.Skipped or SetupStepStatus.Warning => 1,
                    SetupStepStatus.Running => 0.5,
                    _ => 0,
                };
            }

            return Math.Clamp(sum / _steps.Count, 0, 1);
        }

        public void Finish()
        {
        }
    }
}
