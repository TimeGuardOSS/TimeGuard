using TimeGuard.Core;

namespace TimeGuard.Service.Storage;

/// <summary>Значения по умолчанию для первого запуска хранилища.</summary>
public static class StorageDefaults
{
    /// <summary>Настройки по умолчанию: 3 часа в день, сброс в 04:00, системные безлимиты.</summary>
    public static TimeGuardSettings CreateSettings()
    {
        return TimeGuardSettings.CreateDefault(ResolveSystemRoot());
    }

    /// <summary>Пустое состояние: логический день ещё не инициализирован, расход нулевой.</summary>
    public static TimeGuardState CreateState()
    {
        return new TimeGuardState();
    }

    private static string ResolveSystemRoot()
    {
        if (OperatingSystem.IsWindows())
        {
            var windowsFolder = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            if (!string.IsNullOrWhiteSpace(windowsFolder))
            {
                return windowsFolder;
            }

            var systemRoot = Environment.GetEnvironmentVariable("SystemRoot");
            if (!string.IsNullOrWhiteSpace(systemRoot))
            {
                return systemRoot;
            }
        }

        return TimeGuardSettings.DefaultSystemRoot;
    }
}
