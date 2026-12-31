namespace TimeGuard.Service.Enforcement;

/// <summary>Результат попытки завершить процесс.</summary>
public enum ProcessTerminationOutcome
{
    /// <summary>Процесс завершён.</summary>
    Terminated = 0,

    /// <summary>Процесс уже завершился до вызова TerminateProcess.</summary>
    AlreadyExited = 1,

    /// <summary>Нет прав на завершение процесса (отказ доступа Windows).</summary>
    AccessDenied = 2,

    /// <summary>PID уже принадлежит другому процессу (не совпали время запуска/сессия/путь).</summary>
    IdentityMismatch = 3,

    /// <summary>Прочая ошибка Windows или исключение при завершении.</summary>
    Failed = 4,
}
