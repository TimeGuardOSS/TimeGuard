using System.Drawing;
using TimeGuard.Core;

namespace TimeGuard.Service.Telegram;

/// <summary>
/// Рисует PNG-карточки статистики Telegram в едином мобильном стиле: крупная
/// типографика, горизонтальные прогресс-бары с процентами, плитки 2×2, блок
/// прогноза, диаграмма дней с линией лимита и списки приложений с долями.
/// Карточки имеют ширину 720 px и читаются на экране телефона без увеличения.
/// Использует только GDI+ (System.Drawing) и не требует WPF/окна.
/// </summary>
internal static class TelegramStatsChartRenderer
{
    internal const int CanvasWidth = 720;
    private const int StatusCanvasHeight = 768;
    private const int EmptyWeekCanvasHeight = 502;
    private const int MaxTodayApplications = 5;
    private const int MaxWeekApplications = 5;
    private const int MaxChartApplications = 8;
    private const float CardMargin = 16f;
    private const float CardRadius = 24f;
    private const float StatusSummaryTop = 132f;
    private const float StatusTilesTop = 312f;
    private const float StatusForecastTop = 520f;
    private const float TodaySectionTop = 656f;
    private const float TodayApplicationsTop = 700f;
    private const float WeekTilesTop = 140f;
    private const float WeekForecastTop = 832f;
    private const float WeekSectionTop = 968f;
    private const float WeekApplicationsTop = 1012f;
    private const float ApplicationsForecastTop = 254f;
    private const float ApplicationsSectionTop = 390f;
    private const float ApplicationsListTop = 434f;
    private const float BottomPadding = 40f;

    public static byte[] RenderStatus(
        TimeGuardStatus status,
        IReadOnlyList<string> activeRequests,
        string? forecastLine = null,
        string? comparisonLine = null)
    {
        ArgumentNullException.ThrowIfNull(status);
        ArgumentNullException.ThrowIfNull(activeRequests);
        return TelegramChartCanvas.Render(
            CanvasWidth,
            StatusCanvasHeight,
            canvas => DrawStatus(canvas, status, activeRequests, forecastLine, comparisonLine));
    }

    public static byte[] RenderToday(
        TimeGuardStatus status,
        IReadOnlyList<(string Name, long SpentMs)> applications,
        string? forecastLine = null,
        string? comparisonLine = null)
    {
        ArgumentNullException.ThrowIfNull(status);
        ArgumentNullException.ThrowIfNull(applications);
        var visibleCount = Math.Min(applications.Count, MaxTodayApplications);
        var contentHeight = visibleCount == 0
            ? TelegramChartWidgets.EmptyStateHeight
            : visibleCount * TelegramChartWidgets.ApplicationRowHeight;
        var height = (int)(TodayApplicationsTop + contentHeight + BottomPadding);
        return TelegramChartCanvas.Render(
            CanvasWidth,
            height,
            canvas => DrawToday(canvas, height, status, applications, forecastLine, comparisonLine));
    }

    public static byte[] RenderWeek(
        IReadOnlyList<UsageDaySummary> days,
        string? forecastLine = null,
        string? comparisonLine = null)
    {
        ArgumentNullException.ThrowIfNull(days);
        if (days.Count == 0)
        {
            return TelegramChartCanvas.Render(
                CanvasWidth,
                EmptyWeekCanvasHeight,
                canvas => DrawEmptyWeek(canvas, forecastLine, comparisonLine));
        }

        var applications = AggregateWeekApplications(days);
        var visibleCount = Math.Min(applications.Count, MaxWeekApplications);
        var contentHeight = visibleCount == 0
            ? TelegramChartWidgets.EmptyStateHeight
            : visibleCount * TelegramChartWidgets.ApplicationRowHeight;
        var height = (int)(WeekApplicationsTop + contentHeight + BottomPadding);
        return TelegramChartCanvas.Render(
            CanvasWidth,
            height,
            canvas => DrawWeek(
                canvas,
                height,
                days,
                applications,
                visibleCount,
                forecastLine,
                comparisonLine));
    }

    public static byte[] RenderApplications(
        IReadOnlyList<(string Name, long SpentMs)> applications,
        string? forecastLine = null,
        string? comparisonLine = null)
    {
        ArgumentNullException.ThrowIfNull(applications);
        var visibleCount = Math.Min(applications.Count, MaxChartApplications);
        var contentHeight = visibleCount == 0
            ? TelegramChartWidgets.EmptyStateHeight
            : visibleCount * TelegramChartWidgets.ApplicationRowHeight;
        var height = (int)(ApplicationsListTop + contentHeight + BottomPadding);
        return TelegramChartCanvas.Render(
            CanvasWidth,
            height,
            canvas => DrawApplications(canvas, height, applications, forecastLine, comparisonLine));
    }

    private static RectangleF CardFor(float height) =>
        new(CardMargin, CardMargin, CanvasWidth - CardMargin * 2, height - CardMargin * 2);

    private static void DrawStatus(
        TelegramChartCanvas canvas,
        TimeGuardStatus status,
        IReadOnlyList<string> activeRequests,
        string? forecastLine,
        string? comparisonLine)
    {
        var card = CardFor(StatusCanvasHeight);
        canvas.DrawCard(card, CardRadius);
        TelegramChartWidgets.DrawHeader(
            canvas,
            card,
            $"Статус на {LogicalDay.FormatKey(status.LogicalDay)}");

        var remainingRatio = TelegramMessageFormatter.GetRemainingRatio(status);
        var remainingPercent = TelegramMessageFormatter.GetRemainingPercent(status);
        var statusColor = status.IsExhausted
            ? TelegramChartStyle.Danger
            : remainingRatio <= 0.2
                ? TelegramChartStyle.Warning
                : TelegramChartStyle.Accent;
        TelegramChartWidgets.DrawStatusPill(
            canvas,
            card,
            status.IsExhausted ? "Лимит исчерпан" : "Лимит в норме",
            status.IsExhausted ? TelegramChartStyle.Danger : TelegramChartStyle.Success,
            status.IsExhausted ? TelegramChartStyle.DangerSoft : TelegramChartStyle.SuccessSoft);

        DrawSummary(
            canvas,
            status,
            remainingPercent,
            remainingRatio,
            statusColor,
            StatusSummaryTop);
        DrawStatusTiles(canvas, status, remainingPercent);
        TelegramChartWidgets.DrawForecastBlock(
            canvas,
            new RectangleF(
                TelegramChartWidgets.ContentLeft,
                StatusForecastTop,
                TelegramChartWidgets.ContentWidth,
                TelegramChartWidgets.ForecastBlockHeight),
            forecastLine,
            comparisonLine);

        var activeRect = new RectangleF(
            TelegramChartWidgets.ContentLeft,
            664,
            TelegramChartWidgets.ContentWidth,
            64);
        canvas.FillRoundedRect(
            activeRect,
            18,
            activeRequests.Count > 0
                ? TelegramChartStyle.AccentSoft
                : TelegramChartStyle.TileBackground);
        using var activeFont = TelegramChartStyle.CreateFont(25, FontStyle.Bold);
        canvas.DrawText(
            FormatActiveRequests(activeRequests),
            activeFont,
            activeRequests.Count > 0 ? TelegramChartStyle.Ink : TelegramChartStyle.Muted,
            new RectangleF(activeRect.X + 20, activeRect.Y, activeRect.Width - 40, activeRect.Height),
            StringAlignment.Near);
    }

    private static void DrawToday(
        TelegramChartCanvas canvas,
        float height,
        TimeGuardStatus status,
        IReadOnlyList<(string Name, long SpentMs)> applications,
        string? forecastLine,
        string? comparisonLine)
    {
        var card = CardFor(height);
        canvas.DrawCard(card, CardRadius);
        TelegramChartWidgets.DrawHeader(
            canvas,
            card,
            $"Сводка за {LogicalDay.FormatKey(status.LogicalDay)}");

        var remainingRatio = TelegramMessageFormatter.GetRemainingRatio(status);
        var remainingPercent = TelegramMessageFormatter.GetRemainingPercent(status);
        var statusColor = status.IsExhausted
            ? TelegramChartStyle.Danger
            : remainingRatio <= 0.2
                ? TelegramChartStyle.Warning
                : TelegramChartStyle.Accent;
        TelegramChartWidgets.DrawStatusPill(
            canvas,
            card,
            status.IsExhausted ? "Лимит исчерпан" : "Лимит в норме",
            status.IsExhausted ? TelegramChartStyle.Danger : TelegramChartStyle.Success,
            status.IsExhausted ? TelegramChartStyle.DangerSoft : TelegramChartStyle.SuccessSoft);

        DrawSummary(
            canvas,
            status,
            remainingPercent,
            remainingRatio,
            statusColor,
            StatusSummaryTop);
        DrawStatusTiles(canvas, status, remainingPercent);
        TelegramChartWidgets.DrawForecastBlock(
            canvas,
            new RectangleF(
                TelegramChartWidgets.ContentLeft,
                StatusForecastTop,
                TelegramChartWidgets.ContentWidth,
                TelegramChartWidgets.ForecastBlockHeight),
            forecastLine,
            comparisonLine);

        DrawSectionHeader(canvas, "Топ приложений", "Доля от расхода", TodaySectionTop);
        var visibleApplications = applications.Take(MaxTodayApplications).ToList();
        if (visibleApplications.Count == 0)
        {
            TelegramChartWidgets.DrawEmptyState(
                canvas,
                new RectangleF(
                    TelegramChartWidgets.ContentLeft,
                    TodayApplicationsTop,
                    TelegramChartWidgets.ContentWidth,
                    TelegramChartWidgets.EmptyStateHeight),
                "Расхода по приложениям пока нет",
                "Появятся после первого учтённого времени.");
            return;
        }

        var totalMs = status.Spent > TimeSpan.Zero
            ? (long)status.Spent.TotalMilliseconds
            : visibleApplications.Sum(item => Math.Max(0L, item.SpentMs));
        TelegramChartWidgets.DrawApplicationList(
            canvas,
            TodayApplicationsTop,
            visibleApplications,
            totalMs,
            MaxTodayApplications);
    }

    private static void DrawWeek(
        TelegramChartCanvas canvas,
        float height,
        IReadOnlyList<UsageDaySummary> days,
        IReadOnlyList<(string Name, long SpentMs)> applications,
        int visibleApplications,
        string? forecastLine,
        string? comparisonLine)
    {
        var card = CardFor(height);
        canvas.DrawCard(card, CardRadius);
        TelegramChartWidgets.DrawHeader(canvas, card, "Сводка за неделю");
        TelegramChartWidgets.DrawStatusPill(
            canvas,
            card,
            $"{days[0].LogicalDay:dd.MM} — {days[^1].LogicalDay:dd.MM}",
            TelegramChartStyle.Accent,
            TelegramChartStyle.AccentSoft);

        var totalSpentMs = days.Sum(day => Math.Max(0L, day.SpentMs));
        var totalLimitMs = days.Sum(day => Math.Max(0L, day.LimitMs));
        var averageMs = totalSpentMs / (double)days.Count;
        var averageLimitMs = totalLimitMs / (double)days.Count;
        var usedPercent = FormatUsagePercent(totalSpentMs, totalLimitMs);
        var averagePercent = FormatUsagePercent(
            (long)Math.Round(averageMs),
            (long)Math.Round(averageLimitMs));

        var tiles = new (string Label, string Value)[]
        {
            ("Израсходовано", FormatDurationMs(totalSpentMs)),
            ("Лимит за неделю", FormatDurationMs(totalLimitMs)),
            ("В среднем за день", FormatDurationMs((long)Math.Round(averageMs))),
            ("Средний % лимита", $"{averagePercent}%"),
        };
        TelegramChartWidgets.DrawTiles(canvas, tiles, WeekTilesTop);

        using var progressLabelFont = TelegramChartStyle.CreateFont(26, FontStyle.Bold);
        canvas.DrawText(
            $"Использовано {usedPercent}% лимита",
            progressLabelFont,
            TelegramChartStyle.Ink,
            new RectangleF(TelegramChartWidgets.ContentLeft, 348, 380, 30),
            StringAlignment.Near);
        using var progressValueFont = TelegramChartStyle.CreateFont(25);
        canvas.DrawText(
            $"{FormatDurationMs(totalSpentMs)} из {FormatDurationMs(totalLimitMs)}",
            progressValueFont,
            TelegramChartStyle.Muted,
            new RectangleF(
                TelegramChartWidgets.ContentLeft + 380,
                348,
                TelegramChartWidgets.ContentWidth - 380,
                30),
            StringAlignment.Far);
        TelegramChartWidgets.DrawProgressBar(
            canvas,
            new RectangleF(TelegramChartWidgets.ContentLeft, 382, TelegramChartWidgets.ContentWidth, 26),
            totalLimitMs > 0 ? totalSpentMs / (double)totalLimitMs : 0,
            usedPercent >= 90 ? TelegramChartStyle.Danger : TelegramChartStyle.Accent);

        using var chartTitleFont = TelegramChartStyle.CreateFont(31, FontStyle.Bold);
        canvas.DrawText(
            "По дням",
            chartTitleFont,
            TelegramChartStyle.Ink,
            new RectangleF(TelegramChartWidgets.ContentLeft, 426, TelegramChartWidgets.ContentWidth, 38),
            StringAlignment.Near);
        using var chartHintFont = TelegramChartStyle.CreateFont(25);
        canvas.DrawText(
            "Столбцы — % лимита дня, линия — 100%",
            chartHintFont,
            TelegramChartStyle.Muted,
            new RectangleF(TelegramChartWidgets.ContentLeft, 462, TelegramChartWidgets.ContentWidth, 28),
            StringAlignment.Near);

        const float plotTop = 540f;
        const float plotHeight = 240f;
        const float columnGap = 14f;
        var columnWidth =
            (TelegramChartWidgets.ContentWidth - columnGap * 6) / 7f;
        DrawDashedLine(
            canvas,
            TelegramChartWidgets.ContentLeft,
            plotTop,
            TelegramChartWidgets.ContentRight,
            plotTop,
            TelegramChartStyle.Danger);

        for (var index = 0; index < days.Count && index < 7; index++)
        {
            var day = days[index];
            var x = TelegramChartWidgets.ContentLeft + index * (columnWidth + columnGap);
            var trackRect = new RectangleF(x, plotTop, columnWidth, plotHeight);
            canvas.FillRoundedRect(trackRect, 14, TelegramChartStyle.Track);

            var spentMs = Math.Max(0L, day.SpentMs);
            var limitMs = Math.Max(0L, day.LimitMs);
            var ratio = limitMs > 0 ? Math.Clamp(spentMs / (double)limitMs, 0, 1) : 0;
            if (day.HasData && spentMs > 0 && ratio > 0)
            {
                var barHeight = Math.Max(10f, (float)(plotHeight * ratio));
                var barRect = new RectangleF(x, plotTop + plotHeight - barHeight, columnWidth, barHeight);
                canvas.FillRoundedRect(
                    barRect,
                    12,
                    day.IsExhausted || spentMs >= limitMs
                        ? TelegramChartStyle.Danger
                        : TelegramChartStyle.BarColor(index));
            }

            using var percentFont = TelegramChartStyle.CreateFont(24, FontStyle.Bold);
            var percentText = day.HasData ? $"{FormatUsagePercent(spentMs, limitMs)}%" : "—";
            canvas.DrawText(
                percentText,
                percentFont,
                day.IsToday ? TelegramChartStyle.Accent : TelegramChartStyle.Ink,
                new RectangleF(x, plotTop - 38, columnWidth, 30),
                StringAlignment.Center);

            using var dayFont = TelegramChartStyle.CreateFont(24, FontStyle.Bold);
            canvas.DrawText(
                day.LogicalDay.ToString("dd.MM"),
                dayFont,
                day.IsToday ? TelegramChartStyle.Accent : TelegramChartStyle.Ink,
                new RectangleF(x, plotTop + plotHeight + 8, columnWidth, 30),
                StringAlignment.Center);
        }

        TelegramChartWidgets.DrawForecastBlock(
            canvas,
            new RectangleF(
                TelegramChartWidgets.ContentLeft,
                WeekForecastTop,
                TelegramChartWidgets.ContentWidth,
                TelegramChartWidgets.ForecastBlockHeight),
            forecastLine,
            comparisonLine);

        DrawSectionHeader(
            canvas,
            "Топ приложений",
            "Доля от расхода",
            WeekSectionTop);
        if (visibleApplications == 0)
        {
            TelegramChartWidgets.DrawEmptyState(
                canvas,
                new RectangleF(
                    TelegramChartWidgets.ContentLeft,
                    WeekApplicationsTop,
                    TelegramChartWidgets.ContentWidth,
                    TelegramChartWidgets.EmptyStateHeight),
                "Расхода по приложениям за неделю нет",
                "Появятся после первого учтённого времени.");
            return;
        }

        var totalApplicationsMs = applications.Sum(item => Math.Max(0L, item.SpentMs));
        TelegramChartWidgets.DrawApplicationList(
            canvas,
            WeekApplicationsTop,
            applications,
            totalApplicationsMs,
            MaxWeekApplications);
    }

    private static void DrawApplications(
        TelegramChartCanvas canvas,
        float height,
        IReadOnlyList<(string Name, long SpentMs)> applications,
        string? forecastLine,
        string? comparisonLine)
    {
        var card = CardFor(height);
        canvas.DrawCard(card, CardRadius);
        TelegramChartWidgets.DrawHeader(canvas, card, "Приложения за 7 дней");
        var totalMs = applications.Sum(item => Math.Max(0L, item.SpentMs));
        TelegramChartWidgets.DrawStatusPill(
            canvas,
            card,
            $"Всего: {FormatDurationMs(totalMs)}",
            TelegramChartStyle.Accent,
            TelegramChartStyle.AccentSoft);

        using var totalLabelFont = TelegramChartStyle.CreateFont(26);
        canvas.DrawText(
            "Расход за 7 дней",
            totalLabelFont,
            TelegramChartStyle.Muted,
            new RectangleF(TelegramChartWidgets.ContentLeft, 138, TelegramChartWidgets.ContentWidth, 30),
            StringAlignment.Near);
        using var totalValueFont = TelegramChartStyle.CreateFont(58, FontStyle.Bold);
        canvas.DrawText(
            FormatDurationMs(totalMs),
            totalValueFont,
            TelegramChartStyle.Ink,
            new RectangleF(TelegramChartWidgets.ContentLeft, 168, TelegramChartWidgets.ContentWidth, 70),
            StringAlignment.Near);

        TelegramChartWidgets.DrawForecastBlock(
            canvas,
            new RectangleF(
                TelegramChartWidgets.ContentLeft,
                ApplicationsForecastTop,
                TelegramChartWidgets.ContentWidth,
                TelegramChartWidgets.ForecastBlockHeight),
            forecastLine,
            comparisonLine);

        DrawSectionHeader(
            canvas,
            "Приложения",
            "Доля от расхода",
            ApplicationsSectionTop);
        var visibleApplications = applications.Take(MaxChartApplications).ToList();
        if (visibleApplications.Count == 0)
        {
            TelegramChartWidgets.DrawEmptyState(
                canvas,
                new RectangleF(
                    TelegramChartWidgets.ContentLeft,
                    ApplicationsListTop,
                    TelegramChartWidgets.ContentWidth,
                    TelegramChartWidgets.EmptyStateHeight),
                "Расхода по приложениям за 7 дней нет",
                "Появятся после первого учтённого времени.");
            return;
        }

        TelegramChartWidgets.DrawApplicationList(
            canvas,
            ApplicationsListTop,
            visibleApplications,
            totalMs,
            MaxChartApplications);
    }

    private static void DrawEmptyWeek(
        TelegramChartCanvas canvas,
        string? forecastLine,
        string? comparisonLine)
    {
        var card = CardFor(EmptyWeekCanvasHeight);
        canvas.DrawCard(card, CardRadius);
        TelegramChartWidgets.DrawHeader(canvas, card, "Сводка за неделю");
        TelegramChartWidgets.DrawStatusPill(
            canvas,
            card,
            "Нет данных",
            TelegramChartStyle.Accent,
            TelegramChartStyle.AccentSoft);
        TelegramChartWidgets.DrawEmptyState(
            canvas,
            new RectangleF(
                TelegramChartWidgets.ContentLeft,
                156,
                TelegramChartWidgets.ContentWidth,
                TelegramChartWidgets.EmptyStateHeight),
            "Нет данных за неделю",
            "История появится после первых дней.");
        TelegramChartWidgets.DrawForecastBlock(
            canvas,
            new RectangleF(
                TelegramChartWidgets.ContentLeft,
                340,
                TelegramChartWidgets.ContentWidth,
                TelegramChartWidgets.ForecastBlockHeight),
            forecastLine,
            comparisonLine);
    }

    private static void DrawStatusTiles(
        TelegramChartCanvas canvas,
        TimeGuardStatus status,
        int remainingPercent)
    {
        var tiles = new (string Label, string Value)[]
        {
            ("Лимит", FormatDuration(status.Limit)),
            ("Израсходовано", FormatDuration(status.Spent)),
            ("Бонус", status.Bonus > TimeSpan.Zero
                ? "+" + FormatDuration(status.Bonus)
                : "0 мин"),
            ("Осталось", $"{remainingPercent}%"),
        };
        TelegramChartWidgets.DrawTiles(canvas, tiles, StatusTilesTop);
    }

    private static void DrawSummary(
        TelegramChartCanvas canvas,
        TimeGuardStatus status,
        int remainingPercent,
        double remainingRatio,
        Color statusColor,
        float top)
    {
        using var labelFont = TelegramChartStyle.CreateFont(26);
        canvas.DrawText(
            "Остаток на сегодня",
            labelFont,
            TelegramChartStyle.Muted,
            new RectangleF(TelegramChartWidgets.ContentLeft, top, TelegramChartWidgets.ContentWidth, 30),
            StringAlignment.Near);
        using var remainingFont = TelegramChartStyle.CreateFont(64, FontStyle.Bold);
        canvas.DrawText(
            FormatDuration(status.Remaining),
            remainingFont,
            statusColor,
            new RectangleF(TelegramChartWidgets.ContentLeft, top + 28, TelegramChartWidgets.ContentWidth, 72),
            StringAlignment.Near);
        using var subtitleFont = TelegramChartStyle.CreateFont(26);
        canvas.DrawText(
            $"Осталось {remainingPercent}% · {FormatDuration(status.Spent)} из {FormatDuration(status.Limit)}",
            subtitleFont,
            TelegramChartStyle.Muted,
            new RectangleF(TelegramChartWidgets.ContentLeft, top + 102, TelegramChartWidgets.ContentWidth, 32),
            StringAlignment.Near);
        TelegramChartWidgets.DrawProgressBar(
            canvas,
            new RectangleF(TelegramChartWidgets.ContentLeft, top + 140, TelegramChartWidgets.ContentWidth, 26),
            remainingRatio,
            statusColor);
    }

    private static void DrawSectionHeader(
        TelegramChartCanvas canvas,
        string title,
        string hint,
        float top)
    {
        using var titleFont = TelegramChartStyle.CreateFont(31, FontStyle.Bold);
        canvas.DrawText(
            title,
            titleFont,
            TelegramChartStyle.Ink,
            new RectangleF(TelegramChartWidgets.ContentLeft, top, 400, 38),
            StringAlignment.Near);
        using var hintFont = TelegramChartStyle.CreateFont(25);
        canvas.DrawText(
            hint,
            hintFont,
            TelegramChartStyle.Muted,
            new RectangleF(
                TelegramChartWidgets.ContentLeft + 400,
                top,
                TelegramChartWidgets.ContentWidth - 400,
                38),
            StringAlignment.Far);
    }

    private static void DrawDashedLine(
        TelegramChartCanvas canvas,
        float x1,
        float y1,
        float x2,
        float y2,
        Color color)
    {
        const float dash = 12f;
        const float gap = 10f;
        for (var x = x1; x < x2; x += dash + gap)
        {
            canvas.DrawLine(x, y1, Math.Min(x + dash, x2), y2, color, width: 3f);
        }
    }

    private static List<(string Name, long SpentMs)> AggregateWeekApplications(
        IReadOnlyList<UsageDaySummary> days)
    {
        var totals = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var day in days)
        {
            foreach (var pair in day.SpentByAppMs)
            {
                if (pair.Value <= 0)
                {
                    continue;
                }

                totals[pair.Key] = totals.TryGetValue(pair.Key, out var current)
                    ? current + pair.Value
                    : pair.Value;
            }
        }

        return totals
            .OrderByDescending(pair => pair.Value)
            .ThenBy(pair => GetApplicationName(pair.Key), StringComparer.OrdinalIgnoreCase)
            .Select(pair => (Name: GetApplicationName(pair.Key), SpentMs: pair.Value))
            .ToList();
    }

    private static string FormatActiveRequests(IReadOnlyList<string> activeRequests)
    {
        if (activeRequests.Count == 0)
        {
            return "Активная заявка: нет";
        }

        if (activeRequests.Count == 1)
        {
            return $"Активная заявка: {activeRequests[0]}";
        }

        var preview = string.Join("; ", activeRequests.Take(2));
        return activeRequests.Count > 2
            ? $"Активные заявки ({activeRequests.Count}): {preview}; …"
            : $"Активные заявки ({activeRequests.Count}): {preview}";
    }

    private static string FormatDuration(TimeSpan duration) =>
        TelegramMessageFormatter.FormatDuration(duration);

    private static string FormatDurationMs(long milliseconds) =>
        TelegramMessageFormatter.FormatDuration(TimeSpan.FromMilliseconds(Math.Max(0L, milliseconds)));

    private static int FormatUsagePercent(long valueMs, long totalMs)
    {
        if (totalMs <= 0)
        {
            return 0;
        }

        var percent = Math.Round(valueMs / (double)totalMs * 100, MidpointRounding.AwayFromZero);
        return (int)Math.Clamp(percent, 0, 999);
    }

    private static string GetApplicationName(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return "Неизвестное приложение";
        }

        var trimmed = path.Trim();
        var separatorIndex = trimmed.LastIndexOfAny(['\\', '/']);
        var name = separatorIndex >= 0 ? trimmed[(separatorIndex + 1)..] : trimmed;
        return string.IsNullOrWhiteSpace(name) ? "Неизвестное приложение" : name;
    }
}
