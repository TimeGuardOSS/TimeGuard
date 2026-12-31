using System.Globalization;
using System.Text;
using TimeGuard.Core;

namespace TimeGuard.Service.Telegram;

/// <summary>
/// Единое форматирование текстов Telegram-бота: HTML-экранирование динамических
/// значений, эмодзи-статусы, прогресс-бар, проценты и относительное время.
/// Результат предназначен для отправки с parse_mode=HTML.
/// </summary>
internal static class TelegramMessageFormatter
{
    public const int ProgressBarWidth = 6;
    public const int MaxTextLength = 4096;
    public const int MaxCaptionLength = 1024;
    private const string TruncationEllipsis = "…";

    /// <summary>Экранирует текст для parse_mode=HTML Telegram Bot API.</summary>
    public static string Escape(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        return text
            .Replace("&", "&amp;", StringComparison.Ordinal)
            .Replace("<", "&lt;", StringComparison.Ordinal)
            .Replace(">", "&gt;", StringComparison.Ordinal);
    }

    /// <summary>
    /// Обрезает HTML-текст до лимита Telegram, не разрывая теги и сущности и закрывая
    /// оставшиеся открытыми теги; в конце добавляется многоточие.
    /// </summary>
    public static string TruncateHtml(string? html, int maxLength)
    {
        if (maxLength <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(maxLength), maxLength, "Лимит длины должен быть положительным.");
        }

        if (string.IsNullOrEmpty(html) || html.Length <= maxLength)
        {
            return html ?? string.Empty;
        }

        var tokens = TokenizeHtml(html);
        var output = new StringBuilder(Math.Min(html.Length, maxLength));
        var openTags = new List<string>();
        foreach (var token in tokens)
        {
            var candidateOpenTags = new List<string>(openTags);
            if (token.IsTag)
            {
                if (token.IsClosing)
                {
                    if (candidateOpenTags.Count > 0
                        && string.Equals(
                            candidateOpenTags[^1],
                            token.TagName,
                            StringComparison.OrdinalIgnoreCase))
                    {
                        candidateOpenTags.RemoveAt(candidateOpenTags.Count - 1);
                    }
                    else
                    {
                        continue;
                    }
                }
                else
                {
                    candidateOpenTags.Add(token.TagName);
                }
            }

            var closingLength = CalculateClosingLength(candidateOpenTags);
            if (output.Length + token.Text.Length + closingLength + TruncationEllipsis.Length > maxLength)
            {
                break;
            }

            output.Append(token.Text);
            openTags.Clear();
            openTags.AddRange(candidateOpenTags);
        }

        while (output.Length > 0 && char.IsWhiteSpace(output[^1]))
        {
            output.Length--;
        }

        output.Append(TruncationEllipsis);
        for (var index = openTags.Count - 1; index >= 0; index--)
        {
            output.Append("</").Append(openTags[index]).Append('>');
        }

        return output.ToString();
    }

    private static int CalculateClosingLength(IReadOnlyList<string> openTags)
    {
        var length = 0;
        foreach (var tag in openTags)
        {
            length += tag.Length + 3;
        }

        return length;
    }

    private static List<HtmlToken> TokenizeHtml(string html)
    {
        var tokens = new List<HtmlToken>(html.Length);
        var index = 0;
        while (index < html.Length)
        {
            var symbol = html[index];
            if (symbol == '<')
            {
                var end = html.IndexOf('>', index + 1);
                if (end > index)
                {
                    var raw = html[index..(end + 1)];
                    var inner = html[(index + 1)..end].Trim();
                    if (inner.StartsWith('/'))
                    {
                        var name = inner[1..].Trim();
                        tokens.Add(new HtmlToken(raw, true, true, name));
                    }
                    else
                    {
                        var nameEnd = inner.IndexOfAny([' ', '\t', '\r', '\n', '/']);
                        var name = nameEnd >= 0 ? inner[..nameEnd] : inner;
                        tokens.Add(new HtmlToken(raw, true, false, name));
                    }

                    index = end + 1;
                    continue;
                }
            }
            else if (symbol == '&')
            {
                var semicolon = html.IndexOf(';', index + 1);
                if (semicolon > index && semicolon - index <= 12)
                {
                    var entity = html[index..(semicolon + 1)];
                    tokens.Add(new HtmlToken(entity, false, false, string.Empty));
                    index = semicolon + 1;
                    continue;
                }
            }

            tokens.Add(new HtmlToken(symbol.ToString(), false, false, string.Empty));
            index++;
        }

        return tokens;
    }

    private readonly record struct HtmlToken(
        string Text,
        bool IsTag,
        bool IsClosing,
        string TagName);

    /// <summary>Доля оставшегося времени относительно лимита (0–1).</summary>
    public static double GetRemainingRatio(TimeGuardStatus status)
    {
        ArgumentNullException.ThrowIfNull(status);
        return GetRemainingRatio(
            (long)status.Limit.TotalMilliseconds,
            (long)status.Remaining.TotalMilliseconds);
    }

    /// <summary>Доля оставшегося времени относительно лимита в миллисекундах (0–1).</summary>
    public static double GetRemainingRatio(long limitMs, long remainingMs)
    {
        if (limitMs <= 0)
        {
            return 0;
        }

        return Math.Clamp(remainingMs / (double)limitMs, 0, 1);
    }

    /// <summary>Сколько процентов лимита осталось (целое число от 0 до 100).</summary>
    public static int GetRemainingPercent(TimeGuardStatus status)
    {
        ArgumentNullException.ThrowIfNull(status);
        return GetRemainingPercent(
            (long)status.Limit.TotalMilliseconds,
            (long)status.Remaining.TotalMilliseconds);
    }

    /// <summary>Сколько процентов лимита осталось в миллисекундах (0–100).</summary>
    public static int GetRemainingPercent(long limitMs, long remainingMs)
    {
        if (limitMs <= 0)
        {
            return 0;
        }

        var percent = Math.Round(remainingMs / (double)limitMs * 100, MidpointRounding.AwayFromZero);
        return (int)Math.Clamp(percent, 0, 100);
    }

    /// <summary>Прогресс-бар из заполненных и пустых блоков по доле 0–1.</summary>
    public static string FormatProgressBar(double ratio)
    {
        if (double.IsNaN(ratio) || ratio <= 0)
        {
            return new string('░', ProgressBarWidth);
        }

        if (ratio >= 1)
        {
            return new string('▓', ProgressBarWidth);
        }

        var filled = (int)Math.Round(ratio * ProgressBarWidth, MidpointRounding.AwayFromZero);
        filled = Math.Clamp(filled, 1, ProgressBarWidth - 1);
        return string.Concat(new string('▓', filled), new string('░', ProgressBarWidth - filled));
    }

    /// <summary>Время до следующего сброса лимита в локальном времени службы.</summary>
    public static TimeSpan GetTimeUntilReset(
        int resetHour,
        DateTimeOffset nowUtc,
        TimeZoneInfo timeZone)
    {
        ArgumentNullException.ThrowIfNull(timeZone);
        LogicalDay.ValidateResetHour(resetHour);
        var localNow = TimeZoneInfo.ConvertTime(nowUtc, timeZone).DateTime;
        var nextReset = localNow.Date.AddHours(resetHour);
        if (nextReset <= localNow)
        {
            nextReset = nextReset.AddDays(1);
        }

        return nextReset - localNow;
    }

    /// <summary>Длительность до следующего сброса, например «6 ч 20 мин».</summary>
    public static string FormatUntilReset(
        int resetHour,
        DateTimeOffset nowUtc,
        TimeZoneInfo timeZone) =>
        FormatDuration(GetTimeUntilReset(resetHour, nowUtc, timeZone));

    /// <summary>Относительное будущее время, например «через 9 мин».</summary>
    public static string FormatRelativeTime(DateTimeOffset targetUtc, DateTimeOffset nowUtc) =>
        targetUtc <= nowUtc
            ? "сейчас"
            : "через " + FormatDuration(targetUtc - nowUtc);

    /// <summary>Длительность в часах и минутах с округлением вверх до минуты.</summary>
    public static string FormatDuration(TimeSpan duration)
    {
        if (duration <= TimeSpan.Zero)
        {
            return "0 мин";
        }

        var totalMinutes = (long)Math.Ceiling(duration.TotalMinutes);
        var hours = totalMinutes / 60;
        var minutes = totalMinutes % 60;
        if (hours == 0)
        {
            return $"{minutes} мин";
        }

        return minutes == 0
            ? $"{hours} ч"
            : $"{hours} ч {minutes} мин";
    }

    /// <summary>
    /// Добавляет блок остатка: строку «Остаток: … — это N% лимита», прогресс-бар
    /// и время до следующего сброса. Динамические значения экранируются.
    /// </summary>
    public static void AppendRemainingSummary(
        StringBuilder builder,
        TimeGuardStatus status,
        int resetHour,
        DateTimeOffset nowUtc,
        TimeZoneInfo timeZone)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(status);
        ArgumentNullException.ThrowIfNull(timeZone);

        builder.Append("⏳ Остаток: ")
            .Append(Escape(FormatDuration(status.Remaining)))
            .Append(" — это ")
            .Append(GetRemainingPercent(status).ToString(CultureInfo.InvariantCulture))
            .AppendLine("% лимита");
        builder.AppendLine(FormatProgressBar(GetRemainingRatio(status)));
        builder.Append("⏰ До сброса: ")
            .Append(Escape(FormatUntilReset(resetHour, nowUtc, timeZone)))
            .Append(" (в ")
            .Append(resetHour.ToString("00", CultureInfo.InvariantCulture))
            .AppendLine(":00)");
    }
}
