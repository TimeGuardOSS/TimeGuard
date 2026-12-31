namespace TimeGuard.Service.Enforcement;

/// <summary>
/// Изолированный доступ к окнам Windows для мягкого закрытия: перечисление
/// верхнеуровневых окон, определение PID окна и неблокирующая отправка WM_CLOSE.
/// Дополнительно даёт доступ к сессиям и запуску помощника в сессии пользователя:
/// служба работает в сессии 0 и не видит окна интерактивной сессии через EnumWindows.
/// Позволяет тестировать <see cref="WindowsWindowCloser"/> без Windows API.
/// </summary>
internal interface IWindowsWindowApi
{
    IReadOnlyList<IntPtr> EnumerateTopLevelWindows();

    int GetWindowProcessId(IntPtr window);

    bool TryPostCloseMessage(IntPtr window, out int errorCode);

    int? GetCurrentSessionId();

    int? GetProcessSessionId(int processId);

    bool TryLaunchCloseHelper(int sessionId, int processId, out int errorCode);
}
