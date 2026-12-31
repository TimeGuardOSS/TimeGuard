using Microsoft.Extensions.Logging;

namespace TimeGuard.Service.Logging;

/// <summary>
/// Провайдер логирования Microsoft.Extensions.Logging, направляющий записи в файлы
/// каталога логов TimeGuard. Каталог создаётся при создании провайдера.
/// </summary>
public sealed class FileLoggerProvider : ILoggerProvider
{
    private readonly LogFileWriter _writer;
    private readonly LogLevel _minLevel;
    private bool _disposed;

    public FileLoggerProvider(
        string directory,
        string filePrefix = "timeguard",
        LogLevel minLevel = LogLevel.Information,
        TimeSpan? flushInterval = null,
        int retentionDays = LogFileWriter.DefaultRetentionDays,
        long maxTotalBytes = LogFileWriter.DefaultMaxTotalBytes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        _minLevel = minLevel;

        Directory.CreateDirectory(directory);
        _writer = new LogFileWriter(
            directory,
            filePrefix,
            flushInterval,
            retentionDays,
            maxTotalBytes);
    }

    public ILogger CreateLogger(string categoryName)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return new FileLogger(_writer, categoryName, _minLevel);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _writer.Dispose();
    }
}
