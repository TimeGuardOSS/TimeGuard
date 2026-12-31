using System;
using System.Linq;
using System.Windows;
using ToolTipIcon = System.Windows.Forms.ToolTipIcon;
using TimeGuard.App.Core.Services;
using TimeGuard.App.Tray;

namespace TimeGuard.App.Services;

/// <summary>
/// Уведомления пользователю: предупреждения и информация через balloon трея,
/// ошибки — через диалог с активным окном.
/// </summary>
public sealed class WpfUserNotificationService : IUserNotificationService
{
    private readonly TrayIconController _tray;

    public WpfUserNotificationService(TrayIconController tray)
    {
        _tray = tray ?? throw new ArgumentNullException(nameof(tray));
    }

    public void ShowInfo(string title, string message) =>
        _tray.ShowBalloon(title, message, ToolTipIcon.Info);

    public void ShowWarning(string title, string message) =>
        _tray.ShowBalloon(title, message, ToolTipIcon.Warning);

    public void ShowError(string title, string message)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is not null && !dispatcher.CheckAccess())
        {
            if (!dispatcher.HasShutdownStarted)
            {
                dispatcher.BeginInvoke(new Action(() => ShowError(title, message)));
            }

            return;
        }

        var owner = Application.Current?.Windows
            .OfType<Window>()
            .FirstOrDefault(window => window.IsVisible && window.IsActive);
        if (owner is not null)
        {
            MessageBox.Show(
                owner,
                message,
                title,
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
        else
        {
            MessageBox.Show(
                message,
                title,
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }
}
