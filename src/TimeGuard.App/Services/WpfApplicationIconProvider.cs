using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using TimeGuard.App.Core.Services;

namespace TimeGuard.App.Services;

/// <summary>
/// Значки приложений для списков в настройках: извлекает значок .exe через
/// оболочку Windows, замораживает <see cref="System.Windows.Media.ImageSource"/>
/// для привязки в WPF и кеширует результат по пути. Требует проверки на Windows VM.
/// </summary>
public sealed class WpfApplicationIconProvider : IApplicationIconProvider
{
    private readonly Dictionary<string, object?> _cache = new(StringComparer.OrdinalIgnoreCase);

    public object? GetIcon(string executablePath)
    {
        if (string.IsNullOrWhiteSpace(executablePath))
        {
            return null;
        }

        var path = executablePath.Trim();
        if (_cache.TryGetValue(path, out var cached))
        {
            return cached;
        }

        var icon = LoadIcon(path);
        _cache[path] = icon;
        return icon;
    }

    private static object? LoadIcon(string path)
    {
        Icon? icon = null;
        try
        {
            if (!File.Exists(path))
            {
                return CreateFallback();
            }

            icon = Icon.ExtractAssociatedIcon(path);
            if (icon is null)
            {
                return CreateFallback();
            }

            var source = Imaging.CreateBitmapSourceFromHIcon(
                icon.Handle,
                Int32Rect.Empty,
                BitmapSizeOptions.FromEmptyOptions());
            source.Freeze();
            return source;
        }
        catch (Exception ex)
        {
            // Отсутствующий файл, нет прав или не .exe — показываем общую заглушку.
            System.Diagnostics.Debug.WriteLine(
                $"TimeGuard: не удалось извлечь значок «{path}»: {ex.Message}");
            return CreateFallback();
        }
        finally
        {
            icon?.Dispose();
        }
    }

    private static object? CreateFallback()
    {
        try
        {
            var source = Imaging.CreateBitmapSourceFromHIcon(
                SystemIcons.Application.Handle,
                Int32Rect.Empty,
                BitmapSizeOptions.FromEmptyOptions());
            source.Freeze();
            return source;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(
                $"TimeGuard: не удалось создать запасной значок: {ex.Message}");
            return null;
        }
    }
}
