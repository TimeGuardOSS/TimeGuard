using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;

namespace TimeGuard.Service.Telegram;

/// <summary>
/// Холст GDI+ и низкоуровневые примитивы отрисовки: bitmap, фон, скруглённые
/// прямоугольники, текст, линии, эллипсы и дуги. Не содержит разметки карточек.
/// </summary>
internal sealed class TelegramChartCanvas : IDisposable
{
    private readonly Bitmap _bitmap;
    private readonly Graphics _graphics;
    private bool _disposed;

    private TelegramChartCanvas(int width, int height)
    {
        _bitmap = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        _graphics = Graphics.FromImage(_bitmap);
        _graphics.SmoothingMode = SmoothingMode.AntiAlias;
        _graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
        _graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        _graphics.Clear(TelegramChartStyle.Background);
    }

    public static byte[] Render(int width, int height, Action<TelegramChartCanvas> draw)
    {
        ArgumentNullException.ThrowIfNull(draw);

        using var canvas = new TelegramChartCanvas(width, height);
        draw(canvas);
        return canvas.ToPng();
    }

    public void FillRoundedRect(RectangleF rect, float radius, Color color)
    {
        using var path = RoundedRect(rect, radius);
        using var brush = new SolidBrush(color);
        _graphics.FillPath(brush, path);
    }

    public void StrokeRoundedRect(RectangleF rect, float radius, Color color, float width = 1f)
    {
        using var path = RoundedRect(rect, radius);
        using var pen = new Pen(color, width);
        _graphics.DrawPath(pen, path);
    }

    public void DrawCard(RectangleF card, float radius = 28f)
    {
        FillRoundedRect(card, radius, TelegramChartStyle.Card);
        StrokeRoundedRect(card, radius, TelegramChartStyle.Border);
    }

    public void DrawText(
        string text,
        Font font,
        Color color,
        RectangleF rect,
        StringAlignment alignment)
    {
        using var brush = new SolidBrush(color);
        using var format = new StringFormat(StringFormatFlags.NoWrap)
        {
            Alignment = alignment,
            LineAlignment = StringAlignment.Center,
            Trimming = StringTrimming.EllipsisCharacter,
        };
        _graphics.DrawString(text, font, brush, rect, format);
    }

    public SizeF MeasureText(string text, Font font) =>
        _graphics.MeasureString(text, font);

    public void DrawLine(float x1, float y1, float x2, float y2, Color color, float width = 1f)
    {
        using var pen = new Pen(color, width);
        _graphics.DrawLine(pen, x1, y1, x2, y2);
    }

    public void FillEllipse(float x, float y, float width, float height, Color color)
    {
        using var brush = new SolidBrush(color);
        _graphics.FillEllipse(brush, x, y, width, height);
    }

    public void DrawEllipseOutline(RectangleF rect, Color color, float width, bool roundedCaps = false)
    {
        using var pen = CreatePen(color, width, roundedCaps);
        _graphics.DrawEllipse(pen, rect);
    }

    public void DrawArc(
        RectangleF rect,
        float startAngle,
        float sweepAngle,
        Color color,
        float width,
        bool roundedCaps = false)
    {
        using var pen = CreatePen(color, width, roundedCaps);
        _graphics.DrawArc(pen, rect, startAngle, sweepAngle);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _graphics.Dispose();
        _bitmap.Dispose();
    }

    private byte[] ToPng()
    {
        using var stream = new MemoryStream();
        _bitmap.Save(stream, ImageFormat.Png);
        return stream.ToArray();
    }

    private static Pen CreatePen(Color color, float width, bool roundedCaps)
    {
        var pen = new Pen(color, width);
        if (roundedCaps)
        {
            pen.StartCap = LineCap.Round;
            pen.EndCap = LineCap.Round;
        }

        return pen;
    }

    private static GraphicsPath RoundedRect(RectangleF rect, float radius)
    {
        var path = new GraphicsPath();
        var diameter = Math.Min(radius * 2, Math.Min(rect.Width, rect.Height));
        if (diameter <= 0)
        {
            path.AddRectangle(rect);
            return path;
        }

        path.AddArc(rect.X, rect.Y, diameter, diameter, 180, 90);
        path.AddArc(rect.Right - diameter, rect.Y, diameter, diameter, 270, 90);
        path.AddArc(rect.Right - diameter, rect.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(rect.X, rect.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        return path;
    }
}
