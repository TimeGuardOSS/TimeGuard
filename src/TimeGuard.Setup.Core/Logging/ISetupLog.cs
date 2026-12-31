namespace TimeGuard.Setup.Core.Logging;

/// <summary>Уровни журнала установщика и деинсталлятора.</summary>
public enum SetupLogLevel
{
    Info,
    Warning,
    Error,
}

/// <summary>Журнал операций установки/удаления. Реализация обязана быть потокобезопасной.</summary>
public interface ISetupLog
{
    /// <summary>Путь к файлу журнала, если журнал файловый.</summary>
    string? FilePath { get; }

    void Write(SetupLogLevel level, string message);
}

/// <summary>Удобные методы записи в журнал.</summary>
public static class SetupLogExtensions
{
    public static void Info(this ISetupLog log, string message)
    {
        ArgumentNullException.ThrowIfNull(log);
        log.Write(SetupLogLevel.Info, message);
    }

    public static void Warn(this ISetupLog log, string message)
    {
        ArgumentNullException.ThrowIfNull(log);
        log.Write(SetupLogLevel.Warning, message);
    }

    public static void Error(this ISetupLog log, string message)
    {
        ArgumentNullException.ThrowIfNull(log);
        log.Write(SetupLogLevel.Error, message);
    }

    public static void Error(this ISetupLog log, string message, Exception exception)
    {
        ArgumentNullException.ThrowIfNull(log);
        ArgumentNullException.ThrowIfNull(exception);
        log.Write(SetupLogLevel.Error, $"{message}: {exception}");
    }
}
