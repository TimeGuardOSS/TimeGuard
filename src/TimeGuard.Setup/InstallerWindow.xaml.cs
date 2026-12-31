using System.ComponentModel;
using System.Windows;
using TimeGuard.Setup.Core.ViewModels;

namespace TimeGuard.Setup;

/// <summary>Окно мастера установки: только отображение ViewModel и защита от закрытия во время работы.</summary>
public partial class InstallerWindow : Window
{
    public InstallerWindow(InstallerViewModel viewModel)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        InitializeComponent();
        DataContext = viewModel;
        PinBox.PasswordChanged += (_, _) => viewModel.Pin = PinBox.Password;
        ConfirmPinBox.PasswordChanged += (_, _) => viewModel.ConfirmPin = ConfirmPinBox.Password;
    }

    private void OnWindowClosing(object? sender, CancelEventArgs e)
    {
        if (DataContext is InstallerViewModel viewModel && !viewModel.CanCloseWindow)
        {
            e.Cancel = true;
            MessageBox.Show(
                this,
                "Дождитесь завершения установки TimeGuard.",
                "TimeGuard Setup",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
    }
}
