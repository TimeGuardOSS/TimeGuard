using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using TimeGuard.Setup.Core.Installation;
using TimeGuard.Setup.Core.Logging;
using TimeGuard.Setup.Core.ViewModels;
using TimeGuard.Setup.Interop;

namespace TimeGuard.Setup;

/// <summary>
/// Точка входа установщика: разбирает аргументы, создаёт журнал, проверяет окружение
/// и запускает мастер (или тихую установку без окна). Бизнес-логика — в Setup.Core.
/// </summary>
public partial class App : Application
{
    private SetupLogSession? _logSession;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        System.Windows.Media.RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;

        var parsed = InstallerArguments.Parse(e.Args);
        var version = SetupVersion.GetDisplayVersion(typeof(App).Assembly);

        if (!parsed.Succeeded || parsed.Value is null)
        {
            MessageBox.Show(
                parsed.ErrorMessage ?? InstallerArguments.Usage,
                "TimeGuard Setup",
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
                $"Не удалось определить пути установки: {ex.Message}",
                "TimeGuard Setup",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            Shutdown(1);
            return;
        }

        try
        {
            _logSession = new FileSetupLogFactory(paths.LogDirectoryCandidates).Create(SetupLogKind.Install);
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                $"Не удалось создать журнал установки: {ex.Message}",
                "TimeGuard Setup",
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
        InstallerArguments options,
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
            log.Error("Непредвиденная ошибка установщика.", ex);
            exitCode = 1;
        }

        Shutdown(exitCode);
    }

    private static async Task<int> RunAsync(
        InstallerArguments options,
        string version,
        SetupPaths paths,
        ISetupLog log)
    {
        log.Info("=== Запуск установщика TimeGuard ===");
        log.Info($"Версия установщика: {version}.");
        log.Info($"ОС: {RuntimeInformation.OSDescription} ({(Environment.Is64BitOperatingSystem ? "x64" : "не x64")}).");
        log.Info($"Пользователь: {Environment.UserName}.");
        log.Info($"Канал запуска: {(options.Quiet ? "тихий режим (--quiet)" : "интерактивный мастер")}; ярлык на рабочем столе: {(options.DesktopShortcut ? "да" : "нет")}.");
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
                    "TimeGuard Setup",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }

            return 1;
        }

        var runner = new ProcessRunner();
        var files = new FileSystemInstaller();
        var services = new ScServiceManager(runner, log: log);
        var system = new WindowsSystemIntegration();
        var probe = new InstallationProbe(services, files, system);
        var pinSetter = new IpcPinSetter(new PipeIpcRequestSender());
        var orchestrator = new InstallationOrchestrator(
            paths,
            new EmbeddedPayloadSource(typeof(App).Assembly),
            new ZipPayloadExtractor(),
            files,
            services,
            system,
            probe,
            pinSetter,
            log);

        if (options.Quiet)
        {
            try
            {
                var result = await orchestrator.InstallAsync(
                        new InstallRequest(version, Pin: null, options.DesktopShortcut))
                    .ConfigureAwait(true);
                if (result.Succeeded)
                {
                    log.Info("Тихая установка завершена успешно.");
                    return 0;
                }

                log.Error($"Тихая установка не выполнена: {result.ErrorMessage}");
                return 1;
            }
            catch (Exception ex)
            {
                log.Error("Непредвиденная ошибка тихой установки.", ex);
                return 1;
            }
        }

        try
        {
            var launcher = new WindowsShellLauncher();
            var viewModel = new InstallerViewModel(
                probe,
                paths,
                version,
                log,
                launcher,
                (request, progress, cancellationToken) =>
                    orchestrator.InstallAsync(request, progress, cancellationToken));
            viewModel.Initialize();

            var window = new InstallerWindow(viewModel);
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
            var exitCode = viewModel.IsErrorPage || viewModel.LastResult is { Succeeded: false } ? 1 : 0;
            log.Info($"Окно установщика закрыто, код выхода {exitCode}.");
            return exitCode;
        }
        catch (Exception ex)
        {
            log.Error("Непредвиденная ошибка интерфейса установщика.", ex);
            MessageBox.Show(
                $"Непредвиденная ошибка установщика: {ex.Message}\nПодробности в журнале: {log.FilePath}",
                "TimeGuard Setup",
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
