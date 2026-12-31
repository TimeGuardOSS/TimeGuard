using System;
using System.Windows;
using System.Windows.Threading;
using TimeGuard.App.Core.ViewModels;
using TimeGuard.App.Services;

namespace TimeGuard.App.Views;

/// <summary>
/// Окно предупреждения об исчерпании дневного лимита с выбором дополнительного
/// времени и встроенным вводом PIN (без вложенного модального окна).
/// </summary>
public partial class ExhaustedWindow : Window
{
    public ExhaustedWindow()
    {
        InitializeComponent();
        Icon = AppIconProvider.GetWindowIcon();
        Loaded += (_, _) => FocusMinutes();
    }

    private void OnShowPinChanged(object sender, RoutedEventArgs e)
    {
        Dispatcher.BeginInvoke(new Action(FocusPin), DispatcherPriority.Input);
    }

    private void OnCloseClick(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private void FocusMinutes()
    {
        MinutesTextBox.Focus();
        MinutesTextBox.SelectAll();
    }

    private void FocusPin()
    {
        if (DataContext is not ExhaustedWindowViewModel viewModel
            || !viewModel.Form.RequiresPin)
        {
            return;
        }

        if (viewModel.Form.ShowPin)
        {
            PinTextBox.Focus();
            PinTextBox.CaretIndex = PinTextBox.Text.Length;
            return;
        }

        PinPasswordBox.Focus();
    }
}
