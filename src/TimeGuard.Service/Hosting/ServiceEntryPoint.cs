using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TimeGuard.Service.Logging;
using TimeGuard.Service.Paths;

namespace TimeGuard.Service.Hosting;

/// <summary>
/// Запуск хоста службы с обработкой аварийных ситуаций и кодом возврата процесса.
/// </summary>
public static class ServiceEntryPoint
{
    public static int Run(
        string[] args,
        TimeGuardPaths? paths = null,
        IHostLifetime? hostLifetime = null)
    {
        ArgumentNullException.ThrowIfNull(args);

        IHost? host = null;
        try
        {
            host = ServiceHostFactory.CreateHost(
                args,
                paths,
                new ServiceHostOptions(),
                hostLifetime);
            if (hostLifetime is NativeServiceLifetime nativeLifetime)
            {
                nativeLifetime.AttachHost(
                    host.Services.GetRequiredService<IHostApplicationLifetime>(),
                    host.Services.GetRequiredService<IOptions<HostOptions>>().Value);
            }

            host.Run();
            return 0;
        }
        catch (Exception ex)
        {
            ReportFailure(host, paths, ex);
            return 1;
        }
        finally
        {
            host?.Dispose();
        }
    }

    private static void ReportFailure(IHost? host, TimeGuardPaths? paths, Exception exception)
    {
        var logger = TryGetLogger(host);
        if (logger is not null)
        {
            try
            {
                // Требует проверки на Windows VM: при сбое запуска под SCM запись должна
                // попасть в %ProgramData%\TimeGuard\logs до завершения процесса.
                logger.LogCritical(
                    exception,
                    "Служба {ServiceName} аварийно завершилась.",
                    ServiceMetadata.ServiceName);
                return;
            }
            catch (Exception logError) when (logError is ObjectDisposedException or IOException or InvalidOperationException)
            {
                Debug.WriteLine($"TimeGuardSvc: не удалось записать аварийный лог через хост: {logError}");
            }
        }

        WriteEmergencyLog(paths, exception);

        try
        {
            Console.Error.WriteLine($"TimeGuardSvc: {exception}");
        }
        catch (Exception consoleError) when (consoleError is IOException or ObjectDisposedException)
        {
            // У службы может не быть консоли — запись в stderr не критична.
        }
    }

    private static ILogger? TryGetLogger(IHost? host)
    {
        if (host is null)
        {
            return null;
        }

        try
        {
            return host.Services
                .GetService<ILoggerFactory>()
                ?.CreateLogger(typeof(ServiceEntryPoint).FullName!);
        }
        catch (ObjectDisposedException)
        {
            // При неудачном старте Generic Host уже освобождает контейнер.
            return null;
        }
    }

    private static void WriteEmergencyLog(TimeGuardPaths? paths, Exception exception)
    {
        try
        {
            paths ??= TimeGuardPaths.CreateDefault();
            var timestamp = DateTimeOffset.Now;
            var line = LogEntryFormatter.Format(
                timestamp,
                LogLevel.Critical,
                typeof(ServiceEntryPoint).FullName,
                default,
                $"Служба {ServiceMetadata.ServiceName} аварийно завершилась.",
                exception);

            using var writer = new LogFileWriter(paths.LogsDirectory);
            writer.Write(timestamp, line);
        }
        catch (Exception logError)
        {
            Debug.WriteLine($"TimeGuardSvc: не удалось записать аварийный лог: {logError}");
        }
    }
}
