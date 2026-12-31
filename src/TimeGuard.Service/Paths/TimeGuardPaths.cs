namespace TimeGuard.Service.Paths;

/// <summary>
/// Пути данных службы TimeGuard. Каталог данных — %ProgramData%\TimeGuard,
/// логи пишутся в подкаталог logs. Класс только вычисляет пути и не создаёт каталоги.
/// </summary>
public sealed class TimeGuardPaths
{
    public const string AppDirectoryName = "TimeGuard";
    public const string LogsDirectoryName = "logs";
    public const string SettingsFileName = "settings.json";
    public const string StateFileName = "state.json";
    public const string PinFileName = "pin.json";
    public const string TelegramSettingsFileName = "telegram.json";
    public const string TelegramNotificationStateFileName = "telegram-notifications.json";
    public const string ExtraTimeRequestsFileName = "extra-time-requests.json";
    public const string UpdateStateFileName = "update-state.json";

    public TimeGuardPaths(string dataDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataDirectory);
        DataDirectory = Path.GetFullPath(dataDirectory);
        LogsDirectory = Path.Combine(DataDirectory, LogsDirectoryName);
        SettingsFilePath = Path.Combine(DataDirectory, SettingsFileName);
        StateFilePath = Path.Combine(DataDirectory, StateFileName);
        PinFilePath = Path.Combine(DataDirectory, PinFileName);
        TelegramSettingsFilePath = Path.Combine(DataDirectory, TelegramSettingsFileName);
        TelegramNotificationStateFilePath = Path.Combine(DataDirectory, TelegramNotificationStateFileName);
        ExtraTimeRequestsFilePath = Path.Combine(DataDirectory, ExtraTimeRequestsFileName);
        UpdateStateFilePath = Path.Combine(DataDirectory, UpdateStateFileName);
    }

    public string DataDirectory { get; }

    public string LogsDirectory { get; }

    public string SettingsFilePath { get; }

    public string StateFilePath { get; }

    public string PinFilePath { get; }

    public string TelegramSettingsFilePath { get; }

    public string TelegramNotificationStateFilePath { get; }

    public string ExtraTimeRequestsFilePath { get; }

    public string UpdateStateFilePath { get; }

    /// <summary>Пути по умолчанию в каталоге общей конфигурации (ProgramData).</summary>
    public static TimeGuardPaths CreateDefault()
    {
        var programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        if (string.IsNullOrWhiteSpace(programData))
        {
            throw new InvalidOperationException("Не удалось определить каталог ProgramData для данных TimeGuard.");
        }

        return new TimeGuardPaths(Path.Combine(programData, AppDirectoryName));
    }
}
