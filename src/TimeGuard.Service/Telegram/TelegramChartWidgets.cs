using System.Drawing;

namespace TimeGuard.Service.Telegram;

/// <summary>
/// Составные элементы графических карточек в едином мобильном стиле: заголовок,
/// статусная плашка, горизонтальный прогресс-бар, плитки 2×2, блок прогноза,
/// список приложений с долями и пустое состояние. Крупные шрифты рассчитаны на
/// масштабирование карточки шириной 720 px до экрана телефона.
/// Рисуют через <see cref="TelegramChartCanvas"/>.
/// </summary>
internal static class TelegramChartWidgets
{
    public const float ContentLeft = 44f;
    public const float ContentRight = 676f;
    public const float ContentWidth = ContentRight - ContentLeft;
    public const float TileHeight = 88f;
    public const float TileGap = 14f;
    public const float ApplicationRowHeight = 68f;
    public const float ForecastBlockHeight = 122f;
    public const float EmptyStateHeight = 160f;

    public static void DrawHeader(TelegramChartCanvas canvas, RectangleF card, string title)
    {
        canvas.FillEllipse(ContentLeft, 38, 18, 18, TelegramChartStyle.Accent);
        using var brandFont = TelegramChartStyle.CreateFont(25, FontStyle.Bold);
        canvas.DrawText(
            "TimeGuard",
            brandFont,
            TelegramChartStyle.Ink,
            new RectangleF(ContentLeft + 28, 28, 340, 36),
            StringAlignment.Near);
        using var titleFont = TelegramChartStyle.CreateFont(40, FontStyle.Bold);
        canvas.DrawText(
            title,
            titleFont,
            TelegramChartStyle.Ink,
            new RectangleF(ContentLeft, 72, ContentWidth, 52),
            StringAlignment.Near);
    }

    public static void DrawStatusPill(
        TelegramChartCanvas canvas,
        RectangleF card,
        string text,
        Color foreground,
        Color background)
    {
        using var font = TelegramChartStyle.CreateFont(25, FontStyle.Bold);
        var textSize = canvas.MeasureText(text, font);
        var width = Math.Max(176, textSize.Width + 44);
        var rect = new RectangleF(card.Right - 24 - width, 30, width, 44);
        canvas.FillRoundedRect(rect, 22, background);
        canvas.DrawText(text, font, foreground, rect, StringAlignment.Center);
    }

    public static void DrawProgressBar(
        TelegramChartCanvas canvas,
        RectangleF rect,
        double ratio,
        Color color)
    {
        var radius = rect.Height / 2f;
        canvas.FillRoundedRect(rect, radius, TelegramChartStyle.Track);
        var normalized = double.IsFinite(ratio) ? Math.Clamp(ratio, 0, 1) : 0;
        if (normalized <= 0)
        {
            return;
        }

        var width = Math.Max(rect.Height, rect.Width * (float)normalized);
        width = Math.Min(rect.Width, width);
        canvas.FillRoundedRect(new RectangleF(rect.X, rect.Y, width, rect.Height), radius, color);
    }

    /// <summary>Рисует плитки в две колонки и возвращает нижнюю границу блока.</summary>
    public static float DrawTiles(
        TelegramChartCanvas canvas,
        IReadOnlyList<(string Label, string Value)> tiles,
        float top)
    {
        var tileWidth = (ContentWidth - TileGap) / 2f;
        var rows = (tiles.Count + 1) / 2;
        for (var index = 0; index < tiles.Count; index++)
        {
            var row = index / 2;
            var column = index % 2;
            var rect = new RectangleF(
                ContentLeft + column * (tileWidth + TileGap),
                top + row * (TileHeight + TileGap),
                tileWidth,
                TileHeight);
            canvas.FillRoundedRect(rect, 16, TelegramChartStyle.TileBackground);
            canvas.StrokeRoundedRect(rect, 16, TelegramChartStyle.Border);

            using var labelFont = TelegramChartStyle.CreateFont(26);
            canvas.DrawText(
                tiles[index].Label,
                labelFont,
                TelegramChartStyle.Muted,
                new RectangleF(rect.X + 18, rect.Y + 10, rect.Width - 36, 30),
                StringAlignment.Near);
            using var valueFont = TelegramChartStyle.CreateFont(36, FontStyle.Bold);
            canvas.DrawText(
                tiles[index].Value,
                valueFont,
                TelegramChartStyle.Ink,
                new RectangleF(rect.X + 18, rect.Y + 42, rect.Width - 36, 40),
                StringAlignment.Near);
        }

        return top + rows * TileHeight + Math.Max(0, rows - 1) * TileGap;
    }

    public static void DrawForecastBlock(
        TelegramChartCanvas canvas,
        RectangleF rect,
        string? forecastLine,
        string? comparisonLine)
    {
        canvas.FillRoundedRect(rect, 18, TelegramChartStyle.ForecastBackground);
        canvas.StrokeRoundedRect(rect, 18, TelegramChartStyle.Border);
        canvas.FillRoundedRect(
            new RectangleF(rect.X, rect.Y + 16, 6, rect.Height - 32),
            3,
            TelegramChartStyle.Accent);

        using var labelFont = TelegramChartStyle.CreateFont(25, FontStyle.Bold);
        canvas.DrawText(
            "ПРОГНОЗ",
            labelFont,
            TelegramChartStyle.Accent,
            new RectangleF(rect.X + 22, rect.Y + 10, rect.Width - 44, 30),
            StringAlignment.Near);

        using var lineFont = TelegramChartStyle.CreateFont(27, FontStyle.Bold);
        var firstLine = string.IsNullOrWhiteSpace(forecastLine)
            ? "Прогноз пока недоступен"
            : forecastLine;
        canvas.DrawText(
            firstLine,
            lineFont,
            TelegramChartStyle.Ink,
            new RectangleF(rect.X + 22, rect.Y + 40, rect.Width - 44, 36),
            StringAlignment.Near);

        if (!string.IsNullOrWhiteSpace(comparisonLine))
        {
            using var secondLineFont = TelegramChartStyle.CreateFont(25);
            canvas.DrawText(
                comparisonLine,
                secondLineFont,
                TelegramChartStyle.Muted,
                new RectangleF(rect.X + 22, rect.Y + 78, rect.Width - 44, 34),
                StringAlignment.Near);
        }
    }

    /// <summary>
    /// Рисует список приложений с полосой доли от общего расхода, процентом и
    /// длительностью. Возвращает нижнюю границу блока.
    /// </summary>
    public static float DrawApplicationList(
        TelegramChartCanvas canvas,
        float top,
        IReadOnlyList<(string Name, long SpentMs)> applications,
        long totalMs,
        int maxRows)
    {
        var count = Math.Min(applications.Count, maxRows);
        for (var index = 0; index < count; index++)
        {
            var item = applications[index];
            var rowY = top + index * ApplicationRowHeight;
            var spentMs = Math.Max(0L, item.SpentMs);
            var name = string.IsNullOrWhiteSpace(item.Name)
                ? "Неизвестное приложение"
                : item.Name;
            using var nameFont = TelegramChartStyle.CreateFont(28, FontStyle.Bold);
            canvas.DrawText(
                name,
                nameFont,
                TelegramChartStyle.Ink,
                new RectangleF(ContentLeft, rowY, 370, 36),
                StringAlignment.Near);

            var percent = totalMs > 0
                ? (int)Math.Clamp(
                    Math.Round(spentMs / (double)totalMs * 100, MidpointRounding.AwayFromZero),
                    0,
                    100)
                : 0;
            var valueText =
                $"{TelegramMessageFormatter.FormatDuration(TimeSpan.FromMilliseconds(spentMs))} · {percent}%";
            using var valueFont = TelegramChartStyle.CreateFont(26, FontStyle.Bold);
            canvas.DrawText(
                valueText,
                valueFont,
                TelegramChartStyle.Ink,
                new RectangleF(ContentLeft + 370, rowY, ContentWidth - 370, 36),
                StringAlignment.Far);

            var trackRect = new RectangleF(ContentLeft, rowY + 40, ContentWidth, 18);
            var share = totalMs > 0 ? spentMs / (double)totalMs : 0;
            DrawProgressBar(canvas, trackRect, share, TelegramChartStyle.BarColor(index));
        }

        return top + count * ApplicationRowHeight;
    }

    public static void DrawEmptyState(
        TelegramChartCanvas canvas,
        RectangleF rect,
        string title,
        string hint)
    {
        canvas.FillRoundedRect(rect, 18, TelegramChartStyle.TileBackground);
        canvas.StrokeRoundedRect(rect, 18, TelegramChartStyle.Border);

        using var titleFont = TelegramChartStyle.CreateFont(29, FontStyle.Bold);
        canvas.DrawText(
            title,
            titleFont,
            TelegramChartStyle.Ink,
            new RectangleF(rect.X + 20, rect.Y + 32, rect.Width - 40, 40),
            StringAlignment.Center);
        using var hintFont = TelegramChartStyle.CreateFont(26);
        canvas.DrawText(
            hint,
            hintFont,
            TelegramChartStyle.Muted,
            new RectangleF(rect.X + 20, rect.Y + 80, rect.Width - 40, 34),
            StringAlignment.Center);
    }
}
