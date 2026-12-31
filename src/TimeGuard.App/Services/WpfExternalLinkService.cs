using System;
using System.Diagnostics;
using TimeGuard.App.Core.Services;

namespace TimeGuard.App.Services;

/// <summary>
/// Открывает внешнюю HTTPS-ссылку системным обработчиком (браузером или Telegram).
/// Допускаются только абсолютные HTTPS-адреса; ошибки запуска возвращают false.
/// Требует проверки на Windows VM.
/// </summary>
public sealed class WpfExternalLinkService : IExternalLinkService
{
    public bool TryOpen(string url)
    {
        if (string.IsNullOrWhiteSpace(url)
            || !Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri)
            || !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        try
        {
            Process.Start(new ProcessStartInfo(uri.AbsoluteUri)
            {
                UseShellExecute = true,
            });
            return true;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(
                $"TimeGuard: не удалось открыть ссылку: {ex.Message}");
            return false;
        }
    }
}
