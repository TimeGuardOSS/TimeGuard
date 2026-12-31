namespace TimeGuard.Core;

/// <summary>Статус приложения с точки зрения учёта времени.</summary>
public enum AppStatus
{
    /// <summary>Обычное приложение: расходует общий дневной лимит.</summary>
    Normal = 0,

    /// <summary>Безлимитное приложение: не расходует лимит и работает после его исчерпания.</summary>
    Unlimited = 1,

    /// <summary>Запрещённое приложение: не расходует лимит и не запускается никогда.</summary>
    Forbidden = 2,
}
