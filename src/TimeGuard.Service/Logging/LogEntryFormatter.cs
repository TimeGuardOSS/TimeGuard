using System.Globalization;
using System.Text;
using Microsoft.Extensions.Logging;

namespace TimeGuard.Service.Logging;

/// <summary>Форматирование одной записи лога в строку для файла.</summary>
public static class LogEntryFormatter
{
    private const string TimestampFormat = "yyyy-MM-dd HH:mm:ss.fff zzz";

    public static string Format(
        DateTimeOffset timestamp,
        LogLevel level,
        string? category,
        EventId eventId,
        string? message,
        Exception? exception)
    {
        var builder = new StringBuilder(160);
        builder.Append(timestamp.ToString(TimestampFormat, CultureInfo.InvariantCulture));
        builder.Append(" [").Append(level).Append("] ");
        builder.Append(string.IsNullOrWhiteSpace(category) ? "?" : category);

        if (eventId.Id != 0)
        {
            builder.Append(" (event ")
                .Append(eventId.Id.ToString(CultureInfo.InvariantCulture))
                .Append(')');
        }

        builder.Append(": ").Append(message ?? string.Empty);
        if (exception is not null)
        {
            builder.AppendLine().Append(exception);
        }

        return builder.ToString();
    }
}
