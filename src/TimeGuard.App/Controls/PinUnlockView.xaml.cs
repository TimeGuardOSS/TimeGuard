using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using TimeGuard.App.Core.ViewModels;

namespace TimeGuard.App.Controls;

/// <summary>
/// Общий inline-блок разблокировки защищённых разделов PIN-кодом. При появлении
/// или переключении «Показать PIN» передаёт фокус активному полю ввода.
/// </summary>
public partial class PinUnlockView : UserControl
{
    public PinUnlockView()
    {
        InitializeComponent();
        IsVisibleChanged += OnVisibleChanged;
    }

    private void OnVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (IsVisible)
        {
            FocusActiveInput();
        }
    }

    private void OnShowPinChanged(object sender, RoutedEventArgs e)
    {
        if (!IsVisible)
        {
            return;
        }

        Dispatcher.BeginInvoke(new Action(FocusActiveInput), DispatcherPriority.Input);
    }

    private void FocusActiveInput()
    {
        if (DataContext is PinUnlockViewModel { ShowPin: true })
        {
            PinTextBox.Focus();
            PinTextBox.CaretIndex = PinTextBox.Text.Length;
            return;
        }

        PinPasswordBox.Focus();
    }
}
