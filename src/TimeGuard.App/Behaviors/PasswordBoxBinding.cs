using System;
using System.Windows;
using System.Windows.Controls;

namespace TimeGuard.App.Behaviors;

/// <summary>
/// Двусторонняя привязка <see cref="PasswordBox.Password"/> к ViewModel без хранения
/// открытого PIN или токена в XAML-ресурсах. Используется для полей ввода PIN и токена бота.
/// </summary>
public static class PasswordBoxBinding
{
    public static readonly DependencyProperty BoundPasswordProperty =
        DependencyProperty.RegisterAttached(
            "BoundPassword",
            typeof(string),
            typeof(PasswordBoxBinding),
            // Default null, а не string.Empty: иначе при первой привязке к пустому
            // PIN значение не меняется, callback не вызывается и PasswordBox
            // остаётся без подписки на PasswordChanged.
            new FrameworkPropertyMetadata(
                null,
                FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
                OnBoundPasswordChanged));

    private static readonly DependencyProperty IsUpdatingProperty =
        DependencyProperty.RegisterAttached(
            "IsUpdating",
            typeof(bool),
            typeof(PasswordBoxBinding),
            new PropertyMetadata(false));

    public static string? GetBoundPassword(DependencyObject element) =>
        element.GetValue(BoundPasswordProperty) as string;

    public static void SetBoundPassword(DependencyObject element, string value) =>
        element.SetValue(BoundPasswordProperty, value);

    private static void OnBoundPasswordChanged(
        DependencyObject dependencyObject,
        DependencyPropertyChangedEventArgs e)
    {
        if (dependencyObject is not PasswordBox passwordBox)
        {
            return;
        }

        passwordBox.PasswordChanged -= OnPasswordChanged;
        if (!(bool)passwordBox.GetValue(IsUpdatingProperty))
        {
            var newValue = e.NewValue as string ?? string.Empty;
            if (!string.Equals(passwordBox.Password, newValue, StringComparison.Ordinal))
            {
                passwordBox.Password = newValue;
            }
        }

        passwordBox.PasswordChanged += OnPasswordChanged;
    }

    private static void OnPasswordChanged(object sender, RoutedEventArgs e)
    {
        if (sender is not PasswordBox passwordBox)
        {
            return;
        }

        var expression = passwordBox.GetBindingExpression(BoundPasswordProperty);
        passwordBox.SetValue(IsUpdatingProperty, true);
        try
        {
            // SetCurrentValue сохраняет привязку (SetValue заменил бы её локальным
            // значением), а UpdateSource передаёт новый пароль в ViewModel.
            passwordBox.SetCurrentValue(BoundPasswordProperty, passwordBox.Password);
            expression?.UpdateSource();
        }
        finally
        {
            passwordBox.SetValue(IsUpdatingProperty, false);
        }
    }
}
