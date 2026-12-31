using System;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Net.Codecrete.QrCodeGenerator;

namespace TimeGuard.App.Services;

/// <summary>
/// Рисует QR-код для текста (например, deep link Telegram) в замороженное
/// растровое изображение WPF с белым полем и чёткими чёрными модулями.
/// </summary>
public static class QrCodeBitmapFactory
{
    private const int ModulePixelSize = 5;
    private const int QuietZoneModules = 4;

    public static ImageSource? Create(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        QrCode qrCode;
        try
        {
            qrCode = QrCode.EncodeText(text, QrCode.Ecc.Medium);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(
                $"TimeGuard: не удалось построить QR-код: {ex.Message}");
            return null;
        }

        var totalModules = qrCode.Size + QuietZoneModules * 2;
        var pixelSize = totalModules * ModulePixelSize;
        var stride = pixelSize * 4;
        var pixels = new byte[stride * pixelSize];

        // Фон — белый непрозрачный (BGRA).
        for (var index = 0; index < pixels.Length; index += 4)
        {
            pixels[index] = 255;
            pixels[index + 1] = 255;
            pixels[index + 2] = 255;
            pixels[index + 3] = 255;
        }

        for (var y = 0; y < qrCode.Size; y++)
        {
            for (var x = 0; x < qrCode.Size; x++)
            {
                if (!qrCode.GetModule(x, y))
                {
                    continue;
                }

                var startX = (x + QuietZoneModules) * ModulePixelSize;
                var startY = (y + QuietZoneModules) * ModulePixelSize;
                for (var py = 0; py < ModulePixelSize; py++)
                {
                    var rowOffset = (startY + py) * stride + startX * 4;
                    for (var px = 0; px < ModulePixelSize; px++)
                    {
                        var offset = rowOffset + px * 4;
                        pixels[offset] = 0;
                        pixels[offset + 1] = 0;
                        pixels[offset + 2] = 0;
                        pixels[offset + 3] = 255;
                    }
                }
            }
        }

        var bitmap = BitmapSource.Create(
            pixelSize,
            pixelSize,
            96,
            96,
            PixelFormats.Bgra32,
            palette: null,
            pixels,
            stride);
        bitmap.Freeze();
        return bitmap;
    }
}
