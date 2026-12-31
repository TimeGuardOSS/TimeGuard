using System;
using System.Windows;
using System.Windows.Controls;
using TimeGuard.App.Core.Services;

namespace TimeGuard.App.Behaviors;

/// <summary>
/// Ограничивает ввод в поле PIN только цифрами и длиной 4–8 символов на уровне
/// элемента: отбрасывает нецифровые символы и лишние знаки при вводе и вставке.
/// Окончательную проверку длины и значения выполняет ViewModel/служба.
/// </summary>
public static class PinInputBehavior
{
    public static readonly DependencyProperty IsEnabledProperty =
        DependencyProperty.RegisterAttached(
            "IsEnabled",
            typeof(bool),
            typeof(PinInputBehavior),
            new PropertyMetadata(false, OnIsEnabledChanged));

    private static readonly DependencyProperty IsSanitizingProperty =
        DependencyProperty.RegisterAttached(
            "IsSanitizing",
            typeof(bool),
            typeof(PinInputBehavior),
            new PropertyMetadata(false));

    public static bool GetIsEnabled(DependencyObject element) =>
        (bool)element.GetValue(IsEnabledProperty);

    public static void SetIsEnabled(DependencyObject element, bool value) =>
        element.SetValue(IsEnabledProperty, value);

    private static void OnIsEnabledChanged(
        DependencyObject dependencyObject,
        DependencyPropertyChangedEventArgs e)
    {
        var enabled = (bool)e.NewValue;
        if (dependencyObject is PasswordBox passwordBox)
        {
            passwordBox.PasswordChanged -= OnPasswordChanged;
            if (enabled)
            {
                passwordBox.PasswordChanged += OnPasswordChanged;
            }
        }
        else if (dependencyObject is TextBox textBox)
        {
            textBox.TextChanged -= OnTextChanged;
            if (enabled)
            {
                textBox.TextChanged += OnTextChanged;
            }
        }
    }

    private static void OnPasswordChanged(object sender, RoutedEventArgs e)
    {
        if (sender is not PasswordBox passwordBox
            || (bool)passwordBox.GetValue(IsSanitizingProperty))
        {
            return;
        }

        var sanitized = PinRules.Sanitize(passwordBox.Password);
        if (string.Equals(passwordBox.Password, sanitized, StringComparison.Ordinal))
        {
            return;
        }

        passwordBox.SetValue(IsSanitizingProperty, true);
        try
        {
            passwordBox.Password = sanitized;
        }
        finally
        {
            passwordBox.SetValue(IsSanitizingProperty, false);
        }
    }

    private static void OnTextChanged(object sender, TextChangedEventArgs e)
    {
        if (sender is not TextBox textBox
            || (bool)textBox.GetValue(IsSanitizingProperty))
        {
            return;
        }

        var sanitized = PinRules.Sanitize(textBox.Text);
        if (string.Equals(textBox.Text, sanitized, StringComparison.Ordinal))
        {
            return;
        }

        textBox.SetValue(IsSanitizingProperty, true);
        try
        {
            textBox.Text = sanitized;
            textBox.CaretIndex = sanitized.Length;
        }
        finally
        {
            textBox.SetValue(IsSanitizingProperty, false);
        }
    }
}
