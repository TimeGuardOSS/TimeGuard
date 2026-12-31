using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using TimeGuard.Service.Enforcement;
using TimeGuard.Service.Monitoring;

namespace TimeGuard.Service.Hosting;

/// <summary>
/// Выбор платформенных реализаций мониторинга и принуждения: тестовые подмены из
/// <see cref="ServiceHostOptions"/> имеют приоритет, на Windows используются реальные
/// провайдеры, на остальных платформах выбрасывается понятная ошибка.
/// </summary>
internal static class MonitoringComponentFactory
{
    public static bool HasFullOverrides(ServiceHostOptions options) =>
        options.UserSessionProvider is not null
        && options.ProcessSnapshotProvider is not null
        && options.WindowCloser is not null
        && options.ProcessTerminator is not null;

    public static IUserSessionProvider ResolveUserSessionProvider(ServiceHostOptions options)
    {
        if (options.UserSessionProvider is not null)
        {
            return options.UserSessionProvider;
        }

        if (OperatingSystem.IsWindows())
        {
            return new WindowsUserSessionProvider();
        }

        throw new PlatformNotSupportedException(
            "Мониторинг пользовательских сессий Windows недоступен на этой платформе.");
    }

    public static IProcessSnapshotProvider ResolveProcessSnapshotProvider(ServiceHostOptions options)
    {
        if (options.ProcessSnapshotProvider is not null)
        {
            return options.ProcessSnapshotProvider;
        }

        if (OperatingSystem.IsWindows())
        {
            return new WindowsProcessSnapshotProvider();
        }

        throw new PlatformNotSupportedException(
            "Снимок процессов Windows недоступен на этой платформе.");
    }

    public static IProcessPathProvider ResolveProcessPathProvider(
        IProcessSnapshotProvider processSnapshotProvider)
    {
        ArgumentNullException.ThrowIfNull(processSnapshotProvider);
        if (processSnapshotProvider is IProcessPathProvider pathProvider)
        {
            return pathProvider;
        }

        return new ProcessPathProviderAdapter(processSnapshotProvider);
    }

    public static IWindowCloser ResolveWindowCloser(
        IServiceProvider services,
        ServiceHostOptions options)
    {
        if (options.WindowCloser is not null)
        {
            return options.WindowCloser;
        }

        if (OperatingSystem.IsWindows())
        {
            return new WindowsWindowCloser(
                services.GetRequiredService<ILogger<WindowsWindowCloser>>());
        }

        throw new PlatformNotSupportedException(
            "Мягкое закрытие окон Windows недоступно на этой платформе.");
    }

    public static IProcessTerminator ResolveProcessTerminator(
        IServiceProvider services,
        ServiceHostOptions options)
    {
        if (options.ProcessTerminator is not null)
        {
            return options.ProcessTerminator;
        }

        if (OperatingSystem.IsWindows())
        {
            return new WindowsProcessTerminator(
                services.GetRequiredService<ILogger<WindowsProcessTerminator>>());
        }

        throw new PlatformNotSupportedException(
            "Завершение процессов Windows недоступно на этой платформе.");
    }
}
