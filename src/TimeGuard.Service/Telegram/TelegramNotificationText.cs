using System.Globalization;
using System.Text;
using TimeGuard.Core;

namespace TimeGuard.Service.Telegram;

/// <summary>
/// HTML-тексты проактивных уведомлений Telegram: порог остатка, исчерпание лимита,
/// вечерняя сводка и попытка запуска запрещённого приложения. Динамические значения
/// экранируются, длинные тексты обрезаются до лимита Telegram.
/// </summary>
internal static class TelegramNotificationText
{
    private const int SummaryTopApplicationsCount = 5;

    public static string BuildThreshold(
        TimeGuardStatus status,
        int thresholdMinutes,
        int resetHour,
        DateTimeOffset nowUtc,
        TimeZoneInfo timeZone)
    {
        ArgumentNullException.ThrowIfNull(status);
        ArgumentNullException.ThrowIfNull(timeZone);

        var builder = new StringBuilder();
        builder.AppendLine("⏳ <b>Остаток времени подходит к концу</b>");
        builder.AppendLine();
        builder.Append("Осталось <b>")
            .Append(TelegramMessageFormatter.Escape(
                TelegramMessageFormatter.FormatDuration(status.Remaining)))
            .Append("</b> из лимита <b>")
            .Append(TelegramMessageFormatter.Escape(
                TelegramMessageFormatter.FormatDuration(status.Limit)))
            .Append("</b> (порог ")
            .Append(thresholdMinutes.ToString(CultureInfo.InvariantCulture))
            .AppendLine(" мин).");
        AppendRemainingSummary(builder, status);
        builder.Append("📅 Логический день: ")
            .AppendLine(TelegramMessageFormatter.Escape(LogicalDay.FormatKey(status.LogicalDay)));
        AppendResetLine(builder, resetHour, nowUtc, timeZone);
        return Finish(builder);
    }

    public static string BuildLimitExhausted(
        TimeGuardStatus status,
        int resetHour,
        DateTimeOffset nowUtc,
        TimeZoneInfo timeZone)
    {
        ArgumentNullException.ThrowIfNull(status);
        ArgumentNullException.ThrowIfNull(timeZone);

        var builder = new StringBuilder();
        builder.AppendLine("🚫 <b>Лимит исчерпан</b>");
        builder.AppendLine();
        builder.AppendLine("Учитываемые приложения закрыты; их запуск запрещён до следующего сброса.");
        builder.Append("🎯 Лимит: ")
            .Append(TelegramMessageFormatter.Escape(
                TelegramMessageFormatter.FormatDuration(status.Limit)))
            .Append(" · Израсходовано: ")
            .AppendLine(TelegramMessageFormatter.Escape(
                TelegramMessageFormatter.FormatDuration(status.Spent)));
        builder.Append("📅 Логический день: ")
            .AppendLine(TelegramMessageFormatter.Escape(LogicalDay.FormatKey(status.LogicalDay)));
        AppendResetLine(builder, resetHour, nowUtc, timeZone);
        return Finish(builder);
    }

    public static string BuildDailySummary(
        TimeGuardStatus status,
        int resetHour,
        DateTimeOffset nowUtc,
        TimeZoneInfo timeZone)
    {
        ArgumentNullException.ThrowIfNull(status);
        ArgumentNullException.ThrowIfNull(timeZone);

        var builder = new StringBuilder();
        builder.Append("🌙 <b>Итоги дня за ")
            .Append(TelegramMessageFormatter.Escape(LogicalDay.FormatKey(status.LogicalDay)))
            .AppendLine("</b>");
        builder.AppendLine();
        builder.Append("⏳ Остаток: ")
            .Append(TelegramMessageFormatter.Escape(
                TelegramMessageFormatter.FormatDuration(status.Remaining)))
            .Append(" — это ")
            .Append(TelegramMessageFormatter.GetRemainingPercent(status)
                .ToString(CultureInfo.InvariantCulture))
            .AppendLine("% лимита");
        builder.AppendLine(TelegramMessageFormatter.FormatProgressBar(
            TelegramMessageFormatter.GetRemainingRatio(status)));
        builder.Append("🎯 Лимит: ")
            .Append(TelegramMessageFormatter.Escape(
                TelegramMessageFormatter.FormatDuration(status.Limit)))
            .Append(" · Израсходовано: ")
            .AppendLine(TelegramMessageFormatter.Escape(
                TelegramMessageFormatter.FormatDuration(status.Spent)));
        if (status.Bonus > TimeSpan.Zero)
        {
            builder.Append("🎁 Бонус: +")
                .AppendLine(TelegramMessageFormatter.Escape(
                    TelegramMessageFormatter.FormatDuration(status.Bonus)));
        }

        builder.AppendLine();
        var topApplications = status.SpentByAppMs
            .Where(pair => pair.Value > 0)
            .OrderByDescending(pair => pair.Value)
            .ThenBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)
            .Take(SummaryTopApplicationsCount)
            .Select(pair => (Name: GetApplicationName(pair.Key), SpentMs: pair.Value))
            .ToList();
        if (topApplications.Count == 0)
        {
            builder.Append("📭 Расхода по приложениям за день нет.");
        }
        else
        {
            var totalMs = status.SpentByAppMs.Values
                .Where(value => value > 0)
                .Sum(value => Math.Max(0L, value));
            builder.AppendLine("🏆 <b>Топ приложений:</b>");
            for (var index = 0; index < topApplications.Count; index++)
            {
                var item = topApplications[index];
                builder.Append(index + 1)
                    .Append(". ")
                    .Append(TelegramMessageFormatter.Escape(item.Name))
                    .Append(" — ")
                    .Append(TelegramMessageFormatter.FormatDuration(
                        TimeSpan.FromMilliseconds(item.SpentMs)));
                if (totalMs > 0)
                {
                    builder.Append(" · ")
                        .Append(FormatPercent(item.SpentMs, totalMs))
                        .Append('%');
                }

                builder.AppendLine();
            }
        }

        AppendResetLine(builder, resetHour, nowUtc, timeZone);
        return Finish(builder);
    }

    public static string BuildForbiddenLaunch(string executablePath)
    {
        var path = string.IsNullOrWhiteSpace(executablePath)
            ? "Неизвестное приложение"
            : executablePath.Trim();
        var builder = new StringBuilder();
        builder.AppendLine("🚫 <b>Попытка запуска запрещённого приложения</b>");
        builder.AppendLine();
        builder.Append("Приложение: <code>")
            .Append(TelegramMessageFormatter.Escape(path))
            .AppendLine("</code>");
        builder.Append("Правила TimeGuard запрещают его запуск; приложение закрывается.");
        return Finish(builder);
    }

    private static void AppendRemainingSummary(StringBuilder builder, TimeGuardStatus status)
    {
        builder.Append("⏳ Остаток: ")
            .Append(TelegramMessageFormatter.Escape(
                TelegramMessageFormatter.FormatDuration(status.Remaining)))
            .Append(" — это ")
            .Append(TelegramMessageFormatter.GetRemainingPercent(status)
                .ToString(CultureInfo.InvariantCulture))
            .AppendLine("% лимита");
        builder.AppendLine(TelegramMessageFormatter.FormatProgressBar(
            TelegramMessageFormatter.GetRemainingRatio(status)));
    }

    private static void AppendResetLine(
        StringBuilder builder,
        int resetHour,
        DateTimeOffset nowUtc,
        TimeZoneInfo timeZone)
    {
        builder.Append("⏰ До сброса: ")
            .Append(TelegramMessageFormatter.Escape(
                TelegramMessageFormatter.FormatUntilReset(resetHour, nowUtc, timeZone)))
            .Append(" (в ")
            .Append(resetHour.ToString("00", CultureInfo.InvariantCulture))
            .AppendLine(":00)");
    }

    private static string Finish(StringBuilder builder) =>
        TelegramMessageFormatter.TruncateHtml(
            builder.ToString().TrimEnd(),
            TelegramMessageFormatter.MaxTextLength);

    private static int FormatPercent(long valueMs, long totalMs)
    {
        if (totalMs <= 0)
        {
            return 0;
        }

        var percent = Math.Round(valueMs / (double)totalMs * 100, MidpointRounding.AwayFromZero);
        return (int)Math.Clamp(percent, 0, 100);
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
