using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using TimeGuard.App.Core.Services;
using TimeGuard.App.Views;

namespace TimeGuard.App.Services;

/// <summary>Показывает модальное окно ввода PIN в UI-потоке.</summary>
public sealed class WpfPinPromptService : IPinPromptService
{
    public async Task<string?> RequestPinAsync(
        PinPromptRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (cancellationToken.IsCancellationRequested)
        {
            return null;
        }

        var application = Application.Current;
        if (application is null)
        {
            return null;
        }

        if (application.Dispatcher.CheckAccess())
        {
            return ShowDialog(request);
        }

        return await application.Dispatcher
            .InvokeAsync(() => ShowDialog(request))
            .Task
            .ConfigureAwait(true);
    }

    private static string? ShowDialog(PinPromptRequest request)
    {
        var window = new PinPromptWindow(request);
        var owner = Application.Current?.Windows
            .OfType<Window>()
            .FirstOrDefault(candidate => candidate.IsVisible && candidate.IsActive);
        if (owner is not null)
        {
            window.Owner = owner;
        }

        return window.ShowDialog() == true ? window.EnteredPin : null;
    }
}
