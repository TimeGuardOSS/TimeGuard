using System;
using System.Linq;
using System.Windows;
using TimeGuard.App.Core.Services;

namespace TimeGuard.App.Services;

/// <summary>Подтверждение действия стандартным диалогом WPF.</summary>
public sealed class WpfConfirmationService : IConfirmationService
{
    public bool Confirm(string title, string message)
    {
        var owner = Application.Current?.Windows
            .OfType<Window>()
            .FirstOrDefault(candidate => candidate.IsActive)
            ?? Application.Current?.MainWindow;
        var result = owner is null
            ? MessageBox.Show(
                message,
                title,
                MessageBoxButton.YesNo,
                MessageBoxImage.Question)
            : MessageBox.Show(
                owner,
                message,
                title,
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);
        return result == MessageBoxResult.Yes;
    }
}
