using System;
using System.Windows;
using TimeGuard.App.Core.Services;

namespace TimeGuard.App.Services;

/// <summary>Передаёт обновления агента в UI-поток WPF.</summary>
public sealed class WpfUiDispatcher : IUiDispatcher
{
    public void Post(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        var dispatcher = Application.Current?.Dispatcher;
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
}
