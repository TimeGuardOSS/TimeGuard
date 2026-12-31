namespace TimeGuard.Service.Monitoring;

/// <summary>
/// Доступ к дорогостоящим сведениям о процессе Windows: путь к .exe, время запуска
/// и владелец. Вынесен за интерфейс, чтобы кеширование проверялось без Windows API.
/// </summary>
internal interface IWindowsProcessDetailsSource
{
    /// <summary>Получает путь, время запуска и владельца процесса.</summary>
    WindowsProcessDetails ResolveProcessDetails(int processId);

    /// <summary>
    /// Быстро получает время запуска процесса для проверки актуальности кеша.
    /// </summary>
    DateTimeOffset? TryGetStartTime(int processId);
}
