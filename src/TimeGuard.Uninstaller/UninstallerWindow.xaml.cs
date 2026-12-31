using System.ComponentModel;
using System.Windows;
using TimeGuard.Setup.Core.ViewModels;

namespace TimeGuard.Uninstaller;

/// <summary>Окно деинсталлятора: отображение ViewModel и защита от закрытия во время удаления.</summary>
public partial class UninstallerWindow : Window
{
    public UninstallerWindow(UninstallerViewModel viewModel)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        InitializeComponent();
        DataContext = viewModel;
    }

    private void OnWindowClosing(object? sender, CancelEventArgs e)
    {
        if (DataContext is UninstallerViewModel viewModel && !viewModel.CanCloseWindow)
        {
            e.Cancel = true;
            MessageBox.Show(
                this,
                "Дождитесь завершения удаления TimeGuard.",
                "Удаление TimeGuard",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
    }
}
