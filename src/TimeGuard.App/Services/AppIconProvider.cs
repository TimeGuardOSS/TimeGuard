using System;
using System.Drawing;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace TimeGuard.App.Services;

/// <summary>
/// Иконка окна TimeGuard из встроенного ресурса «щит + часы»; кешируется как
/// замороженный <see cref="ImageSource"/> для заголовков всех окон приложения.
/// </summary>
public static class AppIconProvider
{
    private const string ResourceName = "TimeGuard.App.Assets.TimeGuard.ico";
    private static ImageSource? _cached;
    private static bool _loadAttempted;

    public static ImageSource? GetWindowIcon()
    {
        if (_loadAttempted)
        {
            return _cached;
        }

        _loadAttempted = true;
        try
        {
            using var stream = typeof(AppIconProvider).Assembly.GetManifestResourceStream(ResourceName);
            if (stream is null)
            {
                return null;
            }

            using var icon = new Icon(stream, 32, 32);
            var source = Imaging.CreateBitmapSourceFromHIcon(
                icon.Handle,
                Int32Rect.Empty,
                BitmapSizeOptions.FromEmptyOptions());
            source.Freeze();
            _cached = source;
            return source;
        }
        catch (Exception ex)
        {
            // Без ресурса окно откроется со стандартной иконкой WPF.
            System.Diagnostics.Debug.WriteLine(
                $"TimeGuard: не удалось загрузить иконку окна: {ex.Message}");
            return null;
        }
    }
}
