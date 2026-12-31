using System;
using System.Globalization;
using System.Windows.Data;

namespace TimeGuard.App.Services;

/// <summary>
/// WPF-конвертер текста (deep link) в изображение QR-кода для привязки в XAML.
/// Для пустого или некорректного значения возвращает null.
/// </summary>
public sealed class QrCodeImageConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        QrCodeBitmapFactory.Create(value as string);

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
