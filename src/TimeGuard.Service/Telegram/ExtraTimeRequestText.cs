using System.Globalization;
using System.Text;
using TimeGuard.Core;

namespace TimeGuard.Service.Telegram;

/// <summary>
/// HTML-тексты сообщений Telegram о заявках на дополнительное время: карточка запроса
/// с остатком, лимитом, прогнозом после одобрения и сроком ожидания, а также итоговые
/// карточки с сохранением контекста (кто просил, кто и когда решил, новый остаток).
/// Тексты не содержат SID и секретов; имена экранируются.
/// </summary>
internal static class ExtraTimeRequestText
{
    public const string ApprovedLabel = "Одобрено";
    public const string DeniedLabel = "Отклонено";
    public const string ExpiredLabel = "Истёк срок";

    public static string BuildRequest(
        string? requesterName,
        int minutes,
        TimeGuardStatus status,
        int resetHour,
        DateTimeOffset nowUtc,
        TimeZoneInfo timeZone,
        DateTimeOffset expiresAtUtc,
        string? prompt = null)
    {
        ArgumentNullException.ThrowIfNull(status);
        ArgumentNullException.ThrowIfNull(timeZone);

        var name = NormalizeRequesterName(requesterName);
        var builder = new StringBuilder();
        builder.Append("🙋 <b>")
            .Append(TelegramMessageFormatter.Escape(name))
            .Append("</b> просит дополнительное время: <b>+")
            .Append(minutes.ToString(CultureInfo.InvariantCulture))
            .AppendLine(" мин</b>");
        builder.AppendLine();
        AppendRemainingLine(builder, "⏳ Остаток: ", status);
        AppendLimitLine(builder, status);
        var afterApproval = status.Remaining + TimeSpan.FromMinutes(minutes);
        builder.Append("➕ После одобрения останется: ")
            .AppendLine(TelegramMessageFormatter.Escape(
                TelegramMessageFormatter.FormatDuration(afterApproval)));
        builder.Append("⏰ До сброса: ")
            .Append(TelegramMessageFormatter.Escape(
                TelegramMessageFormatter.FormatUntilReset(resetHour, nowUtc, timeZone)))
            .Append(" (в ")
            .Append(resetHour.ToString("00", CultureInfo.InvariantCulture))
            .AppendLine(":00)");
        var ttl = expiresAtUtc - nowUtc;
        if (ttl < TimeSpan.Zero)
        {
            ttl = TimeSpan.Zero;
        }

        builder.Append("⌛ Заявка действует ещё: ")
            .Append(TelegramMessageFormatter.Escape(
                TelegramMessageFormatter.FormatDuration(ttl)))
            .Append(" (до ")
            .Append(TelegramMessageFormatter.Escape(FormatLocalTime(expiresAtUtc, timeZone)))
            .AppendLine(")");
        if (!string.IsNullOrWhiteSpace(prompt))
        {
            builder.AppendLine();
            builder.Append(prompt);
        }

        return TelegramMessageFormatter.TruncateHtml(
            builder.ToString().TrimEnd(),
            TelegramMessageFormatter.MaxTextLength);
    }

    public static string BuildApproved(
        string? requesterName,
        int requestedMinutes,
        int approvedMinutes,
        string? deciderName,
        TimeGuardStatus status,
        DateTimeOffset decidedAtUtc,
        TimeZoneInfo timeZone)
    {
        ArgumentNullException.ThrowIfNull(status);
        ArgumentNullException.ThrowIfNull(timeZone);

        var builder = new StringBuilder();
        builder.Append("✅ <b>")
            .Append(ApprovedLabel)
            .Append("</b>: +")
            .Append(approvedMinutes.ToString(CultureInfo.InvariantCulture))
            .AppendLine(" мин");
        builder.AppendLine();
        AppendDecisionContext(
            builder,
            requesterName,
            requestedMinutes,
            deciderName,
            decidedAtUtc,
            timeZone,
            "Время решения");
        AppendRemainingLine(builder, "⏳ Остаток после решения: ", status);
        AppendLimitLine(builder, status);
        return TelegramMessageFormatter.TruncateHtml(
            builder.ToString().TrimEnd(),
            TelegramMessageFormatter.MaxTextLength);
    }

    public static string BuildDenied(
        string? requesterName,
        int requestedMinutes,
        string? deciderName,
        TimeGuardStatus status,
        DateTimeOffset decidedAtUtc,
        TimeZoneInfo timeZone)
    {
        ArgumentNullException.ThrowIfNull(status);
        ArgumentNullException.ThrowIfNull(timeZone);

        var builder = new StringBuilder();
        builder.Append("❌ <b>")
            .Append(DeniedLabel)
            .AppendLine("</b>");
        builder.AppendLine();
        AppendDecisionContext(
            builder,
            requesterName,
            requestedMinutes,
            deciderName,
            decidedAtUtc,
            timeZone,
            "Время решения");
        AppendRemainingLine(builder, "⏳ Остаток не изменился: ", status);
        AppendLimitLine(builder, status);
        return TelegramMessageFormatter.TruncateHtml(
            builder.ToString().TrimEnd(),
            TelegramMessageFormatter.MaxTextLength);
    }

    public static string BuildExpired(
        string? requesterName,
        int requestedMinutes,
        TimeGuardStatus status,
        DateTimeOffset expiredAtUtc,
        TimeZoneInfo timeZone)
    {
        ArgumentNullException.ThrowIfNull(status);
        ArgumentNullException.ThrowIfNull(timeZone);

        var builder = new StringBuilder();
        builder.Append("⌛ <b>")
            .Append(ExpiredLabel)
            .AppendLine("</b>");
        builder.AppendLine();
        builder.Append("🙋 Заявитель: ")
            .AppendLine(TelegramMessageFormatter.Escape(NormalizeRequesterName(requesterName)));
        builder.Append("📝 Просил: +")
            .Append(requestedMinutes.ToString(CultureInfo.InvariantCulture))
            .AppendLine(" мин");
        builder.Append("🕒 Время: ")
            .AppendLine(TelegramMessageFormatter.Escape(FormatLocalTime(expiredAtUtc, timeZone)));
        AppendRemainingLine(builder, "⏳ Остаток не изменился: ", status);
        AppendLimitLine(builder, status);
        return TelegramMessageFormatter.TruncateHtml(
            builder.ToString().TrimEnd(),
            TelegramMessageFormatter.MaxTextLength);
    }

    public static string BuildCancelled(
        string? requesterName,
        int requestedMinutes,
        TimeGuardStatus status,
        DateTimeOffset cancelledAtUtc,
        TimeZoneInfo timeZone)
    {
        ArgumentNullException.ThrowIfNull(status);
        ArgumentNullException.ThrowIfNull(timeZone);

        var builder = new StringBuilder();
        builder.AppendLine("🚫 <b>Заявка отменена</b>");
        builder.AppendLine();
        builder.Append("🙋 Заявитель: ")
            .AppendLine(TelegramMessageFormatter.Escape(NormalizeRequesterName(requesterName)));
        builder.Append("📝 Просил: +")
            .Append(requestedMinutes.ToString(CultureInfo.InvariantCulture))
            .AppendLine(" мин");
        builder.Append("🕒 Время отмены: ")
            .AppendLine(TelegramMessageFormatter.Escape(FormatLocalTime(cancelledAtUtc, timeZone)));
        AppendRemainingLine(builder, "⏳ Остаток не изменился: ", status);
        AppendLimitLine(builder, status);
        return TelegramMessageFormatter.TruncateHtml(
            builder.ToString().TrimEnd(),
            TelegramMessageFormatter.MaxTextLength);
    }

    private static void AppendDecisionContext(
        StringBuilder builder,
        string? requesterName,
        int requestedMinutes,
        string? deciderName,
        DateTimeOffset decidedAtUtc,
        TimeZoneInfo timeZone,
        string timeLabel)
    {
        builder.Append("🙋 Заявитель: ")
            .AppendLine(TelegramMessageFormatter.Escape(NormalizeRequesterName(requesterName)));
        builder.Append("📝 Просил: +")
            .Append(requestedMinutes.ToString(CultureInfo.InvariantCulture))
            .AppendLine(" мин");
        builder.Append("👤 Решил: ")
            .AppendLine(TelegramMessageFormatter.Escape(NormalizeDeciderName(deciderName)));
        builder.Append("🕒 ")
            .Append(timeLabel)
            .Append(": ")
            .AppendLine(TelegramMessageFormatter.Escape(FormatLocalTime(decidedAtUtc, timeZone)));
    }

    private static void AppendRemainingLine(
        StringBuilder builder,
        string label,
        TimeGuardStatus status)
    {
        var percent = TelegramMessageFormatter.GetRemainingPercent(status);
        var ratio = TelegramMessageFormatter.GetRemainingRatio(status);
        builder.Append(label)
            .Append(TelegramMessageFormatter.Escape(
                TelegramMessageFormatter.FormatDuration(status.Remaining)))
            .Append(" — это ")
            .Append(percent.ToString(CultureInfo.InvariantCulture))
            .AppendLine("% лимита");
        builder.AppendLine(TelegramMessageFormatter.FormatProgressBar(ratio));
    }

    private static void AppendLimitLine(StringBuilder builder, TimeGuardStatus status)
    {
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
    }

    private static string NormalizeRequesterName(string? requesterName) =>
        string.IsNullOrWhiteSpace(requesterName) ? "Ребёнок" : requesterName.Trim();

    private static string NormalizeDeciderName(string? deciderName) =>
        string.IsNullOrWhiteSpace(deciderName) ? "Родитель" : deciderName.Trim();

    private static string FormatLocalTime(DateTimeOffset utc, TimeZoneInfo timeZone) =>
        TimeZoneInfo.ConvertTime(utc, timeZone)
            .ToString("HH:mm", CultureInfo.InvariantCulture);
}
