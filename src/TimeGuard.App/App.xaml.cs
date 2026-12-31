using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using TimeGuard.Agent;
using TimeGuard.Agent.Interop;
using TimeGuard.App.Core.Formatting;
using TimeGuard.App.Core.Services;
using TimeGuard.App.Core.ViewModels;
using TimeGuard.App.Services;
using TimeGuard.App.Tray;

namespace TimeGuard.App;

/// <summary>
/// Приложение-агент в трее. Составные части: IPC-клиент, Windows-источники
/// Interop, цикл агента, ViewModel и WPF-оболочка (трей, окна, диалоги).
/// </summary>
public partial class App : Application
{
    private CancellationTokenSource? _loopCancellation;
    private Task? _loopTask;
    private TrayIconController? _tray;
    private SingleInstanceGuard? _instanceGuard;
    private SingleInstanceActivation? _instanceActivation;
    private PipeAgentServiceTransport? _transport;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var startup = AppStartupArguments.Parse(e.Args);

        // Один экземпляр агента на сессию Windows: второй запуск (например,
        // вручную при уже работающем супервизоре) завершается; в режиме настроек
        // он будит основной экземпляр, чтобы тот открыл настройки и восстановил
        // значок в трее, если оболочка ещё не была готова при старте агента.
        int sessionId;
        using (var currentProcess = Process.GetCurrentProcess())
        {
            sessionId = currentProcess.SessionId;
        }

        _instanceGuard = SingleInstanceGuard.TryAcquire(
            SingleInstanceGuard.GetSessionName(sessionId));
        if (_instanceGuard is null)
        {
            if (startup.Mode == AppStartupMode.Settings
                && !SingleInstanceActivation.TrySignalExistingForSession(sessionId))
            {
                MessageBox.Show(
                    "TimeGuard уже запущен в этой сессии. Откройте настройки из значка TimeGuard в трее.",
                    "TimeGuard",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }

            Shutdown(0);
            return;
        }

        var activation = SingleInstanceActivation.CreateForSession(sessionId);
        _instanceActivation = activation;

        // На Windows VM с базовым видеоадаптером аппаратный рендеринг WPF даёт пустые
        // окна; интерфейс агента небольшой, поэтому принудительный программный режим
        // надёжнее. Требует проверки на Windows VM (визуальная отрисовка окон).
        System.Windows.Media.RenderOptions.ProcessRenderMode =
            System.Windows.Interop.RenderMode.SoftwareOnly;

        try
        {
            var settingsAccess = StartAgent();
            activation.Listen(() =>
            {
                if (Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished)
                {
                    return;
                }

                try
                {
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        _tray?.EnsureTrayIcon();
                        _ = settingsAccess.OpenSettingsAsync(SettingsTab.Limits);
                    }));
                }
                catch (InvalidOperationException)
                {
                    // Приложение завершается одновременно с сигналом активации.
                }
            });

            if (startup.Mode == AppStartupMode.Settings)
            {
                Dispatcher.BeginInvoke(new Action(
                    () => _ = OpenSettingsAsync(settingsAccess)));
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                $"Не удалось запустить агент TimeGuard: {ex.Message}",
                "TimeGuard",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    private SettingsAccessService StartAgent()
    {
        var session = new WindowsSessionRoleProvider().GetCurrentSession();
        var transport = new PipeAgentServiceTransport();
        _transport = transport;
        var client = new AgentServiceClient(transport);
        var pinPrompt = new WpfPinPromptService();
        var tray = new TrayIconController();
        var notifications = new WpfUserNotificationService(tray);
        var navigation = new WpfNavigationService(
            session,
            client,
            new WpfFilePickerService(),
            new WpfApplicationIconProvider(),
            notifications,
            new WpfConfirmationService());
        var settingsAccess = new SettingsAccessService(notifications, navigation);
        var status = new AgentStatusViewModel(
            session,
            client,
            pinPrompt,
            notifications,
            navigation,
            settingsAccess);
        navigation.AttachStatus(status);
        tray.Attach(status, navigation, settingsAccess);

        status.WarningRaised += warning =>
            notifications.ShowWarning("TimeGuard", AgentFormatting.FormatWarning(warning));
        status.ExhaustedRaised += navigation.ShowExhaustedWindow;

        var loop = new AgentLoop(
            client,
            new WindowsForegroundApplicationSource(),
            new WindowsScreenLockSource());
        var host = new AgentLoopHost(loop, status, new WpfUiDispatcher());
        _loopCancellation = new CancellationTokenSource();
        _loopTask = RunAgentLoopAsync(host, _loopCancellation.Token);
        _tray = tray;
        return settingsAccess;
    }

    private static async Task RunAgentLoopAsync(AgentLoopHost host, CancellationToken cancellationToken)
    {
        try
        {
            await host.RunAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Штатная остановка при выходе агента.
        }
        catch (Exception ex)
        {
            // Фоновый цикл не должен оставлять необработанную задачу при выходе приложения.
            Debug.WriteLine($"TimeGuard: цикл агента завершился с ошибкой: {ex}");
        }
    }

    private static async Task OpenSettingsAsync(SettingsAccessService settingsAccess)
    {
        try
        {
            await settingsAccess.OpenSettingsAsync(SettingsTab.Limits).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            // SettingsAccessService сам показывает ошибку; приложение остаётся в трее.
            Debug.WriteLine($"TimeGuard: не удалось открыть настройки: {ex.GetType().Name}: {ex.Message}");
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _loopCancellation?.Cancel();
        if (_loopTask is { IsFaulted: true })
        {
            Debug.WriteLine($"TimeGuard: фоновая задача цикла агента завершилась с ошибкой: {_loopTask.Exception}");
        }

        _transport?.Dispose();
        _tray?.Dispose();
        _loopCancellation?.Dispose();
        _instanceActivation?.Dispose();
        _instanceGuard?.Dispose();
        base.OnExit(e);
    }
}
