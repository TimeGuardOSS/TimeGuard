using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Windows.Threading;
using TimeGuard.Agent;
using TimeGuard.App.Core.Services;
using TimeGuard.App.Core.ViewModels;

namespace TimeGuard.App.Tray;

/// <summary>
/// Значок агента в системном трее: остаток времени в подсказке, меню команд
/// и balloon-уведомления предупреждений. Агент может быть запущен службой
/// раньше, чем оболочка создаст панель задач; добавление значка откладывается
/// до появления <c>Shell_TrayWnd</c> и повторяется при пересоздании панели.
/// Требует проверки на Windows VM.
/// </summary>
public sealed class TrayIconController : IDisposable
{
    private const string ShellTrayWindowClass = "Shell_TrayWnd";
    private const int ShellReadyDelayTicks = 2;

    private readonly NotifyIcon _notifyIcon;
    private readonly ContextMenuStrip _menu;
    private readonly ToolStripMenuItem _statusMenuItem;
    private readonly ToolStripMenuItem _exitMenuItem;
    private readonly TrayIcons _icons;
    private readonly DispatcherTimer _shellTimer;
    private AgentStatusViewModel? _status;
    private IAppNavigation? _navigation;
    private ISettingsAccessService? _settingsAccess;
    private IntPtr _shellWindow;
    private bool _trayRegistered;
    private bool _startupNotificationShown;
    private int _pendingRegistrationTicks;
    private bool _disposed;

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr FindWindow(string? lpClassName, string? lpWindowName);

    public TrayIconController()
    {
        _menu = new ContextMenuStrip();
        _icons = new TrayIcons();
        _statusMenuItem = new ToolStripMenuItem("Ожидание данных службы…") { Enabled = false };
        var openItem = new ToolStripMenuItem("Открыть TimeGuard");
        openItem.Click += (_, _) => RunOnUi(() => _navigation?.ShowMainWindow());
        var settingsItem = new ToolStripMenuItem("Настройки");
        settingsItem.Click += (_, _) => OpenSettings(SettingsTab.Limits);
        var statisticsItem = new ToolStripMenuItem("Статистика");
        statisticsItem.Click += (_, _) => OpenSettings(SettingsTab.Statistics);
        _exitMenuItem = new ToolStripMenuItem("Выход") { Visible = false };
        _exitMenuItem.Click += (_, _) => RunOnUi(() => _navigation?.ShutdownApp());

        _menu.Items.AddRange(new ToolStripItem[]
        {
            _statusMenuItem,
            new ToolStripSeparator(),
            openItem,
            settingsItem,
            statisticsItem,
            new ToolStripSeparator(),
            _exitMenuItem,
        });

        _notifyIcon = new NotifyIcon
        {
            Icon = _icons.For(status: null),
            Text = "TimeGuard — подключение…",
            ContextMenuStrip = _menu,
            Visible = false,
        };
        _notifyIcon.DoubleClick += (_, _) => RunOnUi(() => _navigation?.ShowMainWindow());

        _shellTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(500),
        };
        _shellTimer.Tick += OnShellTimerTick;
        _shellTimer.Start();
        EnsureTrayIcon();
    }

    /// <summary>
    /// Adds the tray icon when it is not registered yet. Activation can request a
    /// re-add even when the icon is tracked as registered, because WinForms can
    /// silently drop the initial NIM_ADD while Explorer is still starting.
    /// </summary>
    public void EnsureTrayIcon(bool forceReregister = false)
    {
        if (_disposed)
        {
            return;
        }

        RunOnUi(() =>
        {
            if (_disposed)
            {
                return;
            }

            var shellWindow = FindWindow(ShellTrayWindowClass, null);
            if (shellWindow == IntPtr.Zero)
            {
                _shellWindow = IntPtr.Zero;
                _pendingRegistrationTicks = 0;
                _trayRegistered = false;
                return;
            }

            if (shellWindow != _shellWindow)
            {
                _shellWindow = shellWindow;
                _pendingRegistrationTicks = ShellReadyDelayTicks;
                _trayRegistered = false;
            }

            if (!_trayRegistered || forceReregister)
            {
                RegisterTrayIcon();
            }
        });
    }

    public void Attach(
        AgentStatusViewModel status,
        IAppNavigation navigation,
        ISettingsAccessService settingsAccess)
    {
        ArgumentNullException.ThrowIfNull(status);
        ArgumentNullException.ThrowIfNull(navigation);
        ArgumentNullException.ThrowIfNull(settingsAccess);
        if (_status is not null)
        {
            _status.PropertyChanged -= OnStatusPropertyChanged;
        }

        _status = status;
        _navigation = navigation;
        _settingsAccess = settingsAccess;
        _status.PropertyChanged += OnStatusPropertyChanged;
        UpdateStatusText();
    }

    public void ShowBalloon(string title, string message, ToolTipIcon icon)
    {
        if (_disposed)
        {
            return;
        }

        RunOnUi(() =>
        {
            if (_disposed)
            {
                return;
            }

            try
            {
                _notifyIcon.BalloonTipTitle = Truncate(title, 63);
                _notifyIcon.BalloonTipText = Truncate(message, 250);
                _notifyIcon.BalloonTipIcon = icon;
                _notifyIcon.ShowBalloonTip(5_000);
            }
            catch (Exception ex)
            {
                // Уведомление трея не должно ронять агент (например, при смене оболочки).
                System.Diagnostics.Debug.WriteLine(
                    $"TimeGuard: ошибка уведомления трея: {ex.Message}");
            }
        });
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _shellTimer.Stop();
        _shellTimer.Tick -= OnShellTimerTick;
        if (_status is not null)
        {
            _status.PropertyChanged -= OnStatusPropertyChanged;
        }

        _trayRegistered = false;
        _shellWindow = IntPtr.Zero;
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _menu.Dispose();
        _icons.Dispose();
    }

    private void OnShellTimerTick(object? sender, EventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        var shellWindow = FindWindow(ShellTrayWindowClass, null);
        if (shellWindow == IntPtr.Zero)
        {
            _shellWindow = IntPtr.Zero;
            _pendingRegistrationTicks = 0;
            _trayRegistered = false;
            return;
        }

        if (shellWindow != _shellWindow)
        {
            _shellWindow = shellWindow;
            _pendingRegistrationTicks = 0;
            _trayRegistered = false;
            return;
        }

        if (_trayRegistered)
        {
            return;
        }

        if (_pendingRegistrationTicks < ShellReadyDelayTicks)
        {
            _pendingRegistrationTicks++;
            return;
        }

        RegisterTrayIcon();
    }

    private void RegisterTrayIcon()
    {
        if (_disposed)
        {
            return;
        }

        _trayRegistered = true;
        _pendingRegistrationTicks = ShellReadyDelayTicks;

        // Повторная установка Visible=false→true заставляет WinForms заново
        // вызвать Shell_NotifyIcon(NIM_ADD), даже если первая попытка при
        // запуске агента до готовности панели задач не удалась.
        var wasVisible = _notifyIcon.Visible;
        if (wasVisible)
        {
            _notifyIcon.Visible = false;
        }

        _notifyIcon.Visible = true;
        ShowStartupNotificationIfNeeded();
    }

    private void ShowStartupNotificationIfNeeded()
    {
        if (_startupNotificationShown || _disposed)
        {
            return;
        }

        _startupNotificationShown = true;
        ShowBalloon(
            "TimeGuard работает",
            "Учёт времени идёт. Остаток времени и настройки — в значке TimeGuard в трее.",
            ToolTipIcon.Info);
    }

    private void OnStatusPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        UpdateStatusText();
    }

    private void UpdateStatusText()
    {
        if (_disposed)
        {
            return;
        }

        RunOnUi(() =>
        {
            if (_disposed)
            {
                return;
            }

            var status = _status;
            string tooltip;
            string menuText;
            if (status is null || !status.HasStatus)
            {
                tooltip = "TimeGuard — подключение к службе…";
                menuText = "Ожидание данных службы…";
            }
            else if (status.IsExhausted)
            {
                tooltip = "TimeGuard — время вышло";
                menuText = "Время вышло — лимит исчерпан";
            }
            else
            {
                tooltip = $"TimeGuard — осталось {status.RemainingText}";
                menuText = $"Осталось: {status.RemainingText}";
            }

            if (status is { HasStatus: true, IsServiceAvailable: false })
            {
                menuText = $"Служба недоступна · {menuText}";
            }

            _notifyIcon.Text = Truncate(tooltip, 63);
            _statusMenuItem.Text = menuText;
            _notifyIcon.Icon = _icons.For(status);
            _exitMenuItem.Visible = status?.IsAdministrator == true;
        });
    }

    private void OpenSettings(SettingsTab tab)
    {
        var settingsAccess = _settingsAccess;
        if (settingsAccess is null)
        {
            return;
        }

        _ = OpenSettingsSafelyAsync(settingsAccess, tab);
    }

    private static async Task OpenSettingsSafelyAsync(
        ISettingsAccessService settingsAccess,
        SettingsTab tab)
    {
        try
        {
            await settingsAccess.OpenSettingsAsync(tab).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            // SettingsAccessService сам показывает ошибку; защита от неожиданных сбоев.
            System.Diagnostics.Debug.WriteLine(
                $"TimeGuard: не удалось открыть настройки из трея: {ex.Message}");
        }
    }

    private static void RunOnUi(Action action)
    {
        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess())
        {
            action();
            return;
        }

        if (!dispatcher.HasShutdownStarted)
        {
            dispatcher.BeginInvoke(action);
        }
    }

    private static string Truncate(string? value, int maxLength)
    {
        var text = string.IsNullOrWhiteSpace(value) ? "TimeGuard" : value;
        return text.Length <= maxLength ? text : text[..maxLength];
    }
}
