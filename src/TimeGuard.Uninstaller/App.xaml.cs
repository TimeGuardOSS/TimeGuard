using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using TimeGuard.Setup.Core.Installation;
using TimeGuard.Setup.Core.Logging;
using TimeGuard.Setup.Core.ViewModels;
using TimeGuard.Setup.Interop;

namespace TimeGuard.Uninstaller;

/// <summary>
/// Точка входа деинсталлятора: разбор аргументов, журнал, проверка окружения
/// и запуск мастера удаления либо тихого режима (--quiet с --keep-data/--remove-data).
/// </summary>
public partial class App : Application
{
    private SetupLogSession? _logSession;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        System.Windows.Media.RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;

        var parsed = UninstallerArguments.Parse(e.Args);
        var version = SetupVersion.GetDisplayVersion(typeof(App).Assembly);

        if (!parsed.Succeeded || parsed.Value is null)
        {
            MessageBox.Show(
                parsed.ErrorMessage ?? UninstallerArguments.Usage,
                "Удаление TimeGuard",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            Shutdown(2);
            return;
        }

        var options = parsed.Value;
        SetupPaths paths;
        try
        {
            paths = SetupPathsFactory.CreateDefault();
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                $"Не удалось определить пути TimeGuard: {ex.Message}",
                "Удаление TimeGuard",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            Shutdown(1);
            return;
        }

        try
        {
            _logSession = new FileSetupLogFactory(paths.LogDirectoryCandidates).Create(SetupLogKind.Uninstall);
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                $"Не удалось создать журнал удаления: {ex.Message}",
                "Удаление TimeGuard",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            Shutdown(1);
            return;
        }

        var log = _logSession.Log;
        ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown;
        _ = RunAndShutdownAsync(options, version, paths, log);
    }

    private async Task RunAndShutdownAsync(
        UninstallerArguments options,
        string version,
        SetupPaths paths,
        ISetupLog log)
    {
        int exitCode;
        try
        {
            exitCode = await RunAsync(options, version, paths, log).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            log.Error("Непредвиденная ошибка деинсталлятора.", ex);
            exitCode = 1;
        }

        Shutdown(exitCode);
    }

    private static async Task<int> RunAsync(
        UninstallerArguments options,
        string version,
        SetupPaths paths,
        ISetupLog log)
    {
        log.Info("=== Запуск деинсталлятора TimeGuard ===");
        log.Info($"Версия деинсталлятора: {version}.");
        log.Info($"ОС: {RuntimeInformation.OSDescription} ({(Environment.Is64BitOperatingSystem ? "x64" : "не x64")}).");
        log.Info($"Пользователь: {Environment.UserName}.");
        log.Info($"Режим: {(options.Quiet ? "тихий (--quiet)" : "интерактивный мастер")}; данные: {(options.RemoveDataChoice switch { true => "удалить", false => "сохранить", null => "не выбрано" })}.");
        log.Info($"Каталог установки: «{paths.InstallDirectory}».");
        log.Info($"Каталог данных: «{paths.DataDirectory}».");
        log.Info($"Журнал: «{log.FilePath}».");

        try
        {
            var environment = new WindowsSetupEnvironmentProbe();
            log.Info($"Права администратора: {(environment.IsAdministrator ? "да" : "нет")}; 64-битный процесс: {(environment.Is64BitProcess ? "да" : "нет")}.");
            SetupPrerequisites.EnsureSupported(environment);
        }
        catch (Exception ex)
        {
            log.Error("Проверка условий запуска не пройдена.", ex);
            if (!options.Quiet)
            {
                MessageBox.Show(
                    ex.Message,
                    "Удаление TimeGuard",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }

            return 1;
        }

        var runner = new ProcessRunner();
        var files = new FileSystemInstaller();
        var services = new ScServiceManager(runner, log: log);
        var system = new WindowsSystemIntegration();
        var orchestrator = new UninstallationOrchestrator(
            paths,
            services,
            system,
            files,
            log,
            expectedDataDirectory: Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                SetupConstants.DataDirectoryName));

        if (options.Quiet)
        {
            try
            {
                var result = await orchestrator.UninstallAsync(
                        new UninstallRequest(options.RemoveData))
                    .ConfigureAwait(true);
                if (result.Succeeded)
                {
                    log.Info("Тихое удаление завершено успешно.");
                    return 0;
                }

                log.Error($"Тихое удаление не выполнено: {result.ErrorMessage}");
                return 1;
            }
            catch (Exception ex)
            {
                log.Error("Непредвиденная ошибка тихого удаления.", ex);
                return 1;
            }
        }

        try
        {
            var launcher = new WindowsShellLauncher();
            var viewModel = new UninstallerViewModel(
                paths,
                version,
                log,
                launcher,
                (request, progress, cancellationToken) =>
                    orchestrator.UninstallAsync(request, progress, cancellationToken));
            var window = new UninstallerWindow(viewModel);
            viewModel.CloseRequested += result =>
            {
                try
                {
                    window.DialogResult = result ?? false;
                }
                catch (InvalidOperationException)
                {
                    window.Close();
                }
            };

            window.ShowDialog();
            var exitCode = viewModel.LastResult is { Succeeded: false } ? 1 : 0;
            log.Info($"Окно деинсталлятора закрыто, код выхода {exitCode}.");
            return exitCode;
        }
        catch (Exception ex)
        {
            log.Error("Непредвиденная ошибка интерфейса деинсталлятора.", ex);
            MessageBox.Show(
                $"Непредвиденная ошибка удаления: {ex.Message}\nПодробности в журнале: {log.FilePath}",
                "Удаление TimeGuard",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            return 1;
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _logSession?.Dispose();
        base.OnExit(e);
    }
}
