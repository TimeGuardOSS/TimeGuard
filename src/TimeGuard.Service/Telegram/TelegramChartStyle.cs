using System.Drawing;

namespace TimeGuard.Service.Telegram;

/// <summary>
/// Палитра и шрифты графических карточек Telegram. Отделена от разметки и
/// примитивов отрисовки, чтобы цвета и типографика менялись в одном месте.
/// </summary>
internal static class TelegramChartStyle
{
    private const string FontFamilyName = "Segoe UI";

    public static readonly Color Background = Color.FromArgb(244, 246, 251);
    public static readonly Color Card = Color.White;
    public static readonly Color TileBackground = Color.FromArgb(248, 250, 252);
    public static readonly Color ForecastBackground = Color.FromArgb(239, 246, 255);
    public static readonly Color Ink = Color.FromArgb(23, 32, 51);
    public static readonly Color Muted = Color.FromArgb(100, 116, 139);
    public static readonly Color Border = Color.FromArgb(220, 227, 239);
    public static readonly Color Track = Color.FromArgb(232, 237, 245);
    public static readonly Color Accent = Color.FromArgb(37, 99, 235);
    public static readonly Color AccentSoft = Color.FromArgb(219, 234, 254);
    public static readonly Color Success = Color.FromArgb(22, 163, 74);
    public static readonly Color SuccessSoft = Color.FromArgb(220, 252, 231);
    public static readonly Color Warning = Color.FromArgb(217, 119, 6);
    public static readonly Color Danger = Color.FromArgb(220, 38, 38);
    public static readonly Color DangerSoft = Color.FromArgb(254, 226, 226);

    private static readonly Color[] BarColors =
    [
        Color.FromArgb(37, 99, 235),
        Color.FromArgb(14, 165, 233),
        Color.FromArgb(20, 184, 166),
        Color.FromArgb(139, 92, 246),
        Color.FromArgb(245, 158, 11),
        Color.FromArgb(236, 72, 153),
        Color.FromArgb(99, 102, 241),
    ];

    public static Color BarColor(int index) => BarColors[index % BarColors.Length];

    public static Font CreateFont(float sizePixels, FontStyle style = FontStyle.Regular) =>
        new(FontFamilyName, sizePixels, style, GraphicsUnit.Pixel);
}
