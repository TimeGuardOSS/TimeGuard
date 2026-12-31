using System;
using System.Windows;
using TimeGuard.App.Core.Services;

namespace TimeGuard.App.Views;

/// <summary>
/// Модальный диалог ввода PIN: только цифры 4–8 знаков, переключатель
/// «Показать PIN» и локальная проверка формата до возврата значения.
/// </summary>
public partial class PinPromptWindow : Window
{
    public PinPromptWindow(PinPromptRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        InitializeComponent();
        DataContext = request;
        Icon = Services.AppIconProvider.GetWindowIcon();
        Title = request.Title;
        ShowError(request.ErrorMessage);
        Loaded += (_, _) => FocusActiveInput();
    }

    public string? EnteredPin { get; private set; }

    private void OnShowPinChanged(object sender, RoutedEventArgs e)
    {
        var show = ShowPinCheck.IsChecked == true;
        if (show)
        {
            PinVisibleInput.Text = PinInput.Password;
        }
        else
        {
            PinInput.Password = PinRules.Sanitize(PinVisibleInput.Text);
        }

        PinInput.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
        PinVisibleInput.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        FocusActiveInput();
    }

    private void OnOkClick(object sender, RoutedEventArgs e)
    {
        var pin = PinRules.Sanitize(
            ShowPinCheck.IsChecked == true ? PinVisibleInput.Text : PinInput.Password);
        if (!PinRules.IsValid(pin))
        {
            ShowError("PIN должен содержать 4–8 цифр.");
            FocusActiveInput();
            return;
        }

        ShowError(null);
        EnteredPin = pin;
        DialogResult = true;
    }

    private void ShowError(string? message)
    {
        ErrorText.Text = message ?? string.Empty;
        ErrorPanel.Visibility = string.IsNullOrWhiteSpace(message)
            ? Visibility.Collapsed
            : Visibility.Visible;
    }

    private void FocusActiveInput()
    {
        if (ShowPinCheck.IsChecked == true)
        {
            PinVisibleInput.Focus();
            PinVisibleInput.CaretIndex = PinVisibleInput.Text.Length;
            return;
        }

        PinInput.Focus();
    }
}
