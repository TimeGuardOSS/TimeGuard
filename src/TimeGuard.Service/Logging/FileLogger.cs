using System.Diagnostics;
using Microsoft.Extensions.Logging;

namespace TimeGuard.Service.Logging;

/// <summary>Логгер провайдера <see cref="FileLoggerProvider"/> для одной категории.</summary>
internal sealed class FileLogger : ILogger
{
    private readonly LogFileWriter _writer;
    private readonly string _category;
    private readonly LogLevel _minLevel;

    public FileLogger(LogFileWriter writer, string category, LogLevel minLevel)
    {
        _writer = writer;
        _category = category;
        _minLevel = minLevel;
    }

    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) =>
        logLevel != LogLevel.None && logLevel >= _minLevel;

    public void Log<TState>(
        LogLevel logLevel,
        EventId eventId,
        TState state,
        Exception? exception,
        Func<TState, Exception?, string> formatter)
    {
        if (!IsEnabled(logLevel))
        {
            return;
        }

        ArgumentNullException.ThrowIfNull(formatter);

        var timestamp = DateTimeOffset.Now;
        var message = formatter(state, exception);
        var line = LogEntryFormatter.Format(timestamp, logLevel, _category, eventId, message, exception);

        try
        {
            _writer.Write(timestamp, line);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ObjectDisposedException)
        {
            // Сбой записи лога не должен ронять службу.
            Debug.WriteLine($"TimeGuard: не удалось записать лог: {ex}");
        }
    }
}
