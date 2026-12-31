using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace TimeGuard.Service.Logging;

/// <summary>Регистрация файлового провайдера логирования службы в DI.</summary>
public static class FileLoggingExtensions
{
    public static ILoggingBuilder AddTimeGuardFileLogger(
        this ILoggingBuilder logging,
        string directory,
        string filePrefix = "timeguard",
        LogLevel minLevel = LogLevel.Information,
        TimeSpan? flushInterval = null,
        int retentionDays = LogFileWriter.DefaultRetentionDays,
        long maxTotalBytes = LogFileWriter.DefaultMaxTotalBytes)
    {
        ArgumentNullException.ThrowIfNull(logging);
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);

        logging.Services.AddSingleton<ILoggerProvider>(
            _ => new FileLoggerProvider(
                directory,
                filePrefix,
                minLevel,
                flushInterval,
                retentionDays,
                maxTotalBytes));

        return logging;
    }
}
