namespace TimeGuard.Cli;

/// <summary>Коды возврата консольной утилиты TimeGuardCli.</summary>
public static class CliExitCodes
{
    /// <summary>Команда выполнена успешно.</summary>
    public const int Success = 0;

    /// <summary>Непредвиденная внутренняя ошибка.</summary>
    public const int InternalError = 1;

    /// <summary>Ошибка аргументов командной строки.</summary>
    public const int UsageError = 2;

    /// <summary>Служба отклонила команду (например, нет прав или неверный PIN).</summary>
    public const int ServiceError = 3;

    /// <summary>Служба недоступна или обмен по именованному каналу завершился ошибкой.</summary>
    public const int ServiceUnavailable = 4;
}
